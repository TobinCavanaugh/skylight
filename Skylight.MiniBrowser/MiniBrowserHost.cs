using System.Drawing;
using Goo;
using Goo.Embedding;
using Goo.Widgets;
using Microsoft.Web.WebView2.Core;
using Skylight.App.Services;
using Skylight.Core.Models;
using Skylight.Core.Services;

namespace Skylight.App.Views;

/// <summary>
/// Hosts WebView2 as a native child of the Goo window, walks the download queue, and installs whatever
/// the user downloads. Everything except the install itself runs on the window's UI thread.
/// </summary>
public sealed class MiniBrowserHost(GooUiContext ui, string? initialUrl) : IDisposable
{
    private readonly AppController _controller = ui.Controller;
    private CoreWebView2Controller? _host;
    private CoreWebView2? _web;
    private QueuedNexusDownload? _activeItem;
    private bool _isInstalling;
    private Goo.Point _lastPosition;

    public event Action? Changed;

    /// <summary>The element whose on-screen rectangle the native browser covers.</summary>
    public ElementHandle Viewport { get; } = new();
    public string Title { get; private set; } = "Starting browser…";
    public string Status { get; private set; } = "Ready.";
    public string PlaceholderText { get; private set; } = "Loading…";
    public double Progress { get; private set; }
    public bool IsQueueMode { get; } = string.IsNullOrWhiteSpace(initialUrl);
    public bool CanSkip => _activeItem != null && !_isInstalling;

    public async Task StartAsync()
    {
        try
        {
            await _controller.InitializeAsync();

            await OnUiAsync(async () =>
            {
                var dataDir = Path.Combine(PathDetector.DefaultWorkspaceRoot, "webview");
                Directory.CreateDirectory(dataDir);

                var env = await CoreWebView2Environment.CreateAsync(userDataFolder: dataDir);
                _host = await env.CreateCoreWebView2ControllerAsync(GetWindowHandle());
                _web = _host.CoreWebView2;

                _host.DefaultBackgroundColor = ColorTranslator.FromHtml(GooThemeService.Current.IsLight ? "#FFFFFF" : "#0E131B");
                _web.Settings.AreDefaultContextMenusEnabled = true;
                _web.Settings.IsStatusBarEnabled = true;
                _web.NavigationStarting += OnNavigationStarting;
                _web.NewWindowRequested += OnNewWindowRequested;
                _web.DownloadStarting += OnDownloadStarting;

                ui.MainWindow.MetricsChanged += _ => ui.MainWindow.Post(SyncLayout);
                ui.RootChanged += SyncLayout;
                ui.MainWindow.Every(500, SyncPosition);
                SyncLayout();

                if (IsQueueMode)
                {
                    NavigateToNextPending();
                }
                else
                {
                    Title = "Nexus Mods Browser";
                    _web.Navigate(initialUrl!);
                }
                Changed?.Invoke();
            });
        }
        catch (Exception ex)
        {
            ui.MainWindow.Post(() =>
            {
                Title = "Browser unavailable";
                PlaceholderText = "The embedded browser could not start. Check that the Microsoft Edge WebView2 Runtime is installed.";
                Status = ex.Message;
                Changed?.Invoke();
            });
            await ui.ShowInfoAsync("Mini-Browser Error", $"Could not start the embedded WebView2 browser:\n{ex.Message}", Tone.Danger);
        }
    }

    public void GoBack()
    {
        if (_web?.CanGoBack == true)
            _web.GoBack();
    }

    public void Reload() => _web?.Reload();

    public async Task SkipAsync()
    {
        if (!CanSkip)
            return;
        _activeItem!.Status = "Skipped";
        await _controller.SaveOnlyAsync();
        ui.MainWindow.Post(NavigateToNextPending);
    }

    public void Dispose()
    {
        try { _host?.Close(); }
        catch (Exception) { /* the window may already have destroyed the native browser */ }
    }

    private void NavigateToNextPending()
    {
        var queue = _controller.State.DownloadQueue;
        int completed = queue.Count(q => q.Status == "Completed");

        _activeItem = queue.FirstOrDefault(q => q.Status == "Pending");
        Progress = 0;
        if (_activeItem == null)
        {
            Title = $"Queue complete ({completed} of {queue.Count} installed)";
            Status = "Nothing left in the queue. You can close this window.";
        }
        else
        {
            Title = $"Queued ({completed + 1} of {queue.Count}): {_activeItem.ModName}";
            Status = $"Waiting for you to click download on mod #{_activeItem.ModId}…";
            _web?.Navigate(_activeItem.FilesPageUrl);
        }
        Changed?.Invoke();
    }

    private void OnNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        if (!IsNxm(e.Uri))
            return;
        e.Cancel = true;
        _ = InstallNxmAsync(e.Uri);
    }

    private void OnNewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        e.Handled = true;
        if (IsNxm(e.Uri))
            _ = InstallNxmAsync(e.Uri);
        else if (!string.IsNullOrWhiteSpace(e.Uri))
            _web?.Navigate(e.Uri);
    }

    private void OnDownloadStarting(object? sender, CoreWebView2DownloadStartingEventArgs e)
    {
        // Send browser downloads straight to Skylight's Downloads folder, then install them.
        var fileName = Path.GetFileName(e.ResultFilePath);
        if (string.IsNullOrWhiteSpace(fileName))
            fileName = $"nexus_mod_{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}.zip";

        Directory.CreateDirectory(_controller.State.Settings.DownloadsPath);
        var destination = Path.GetFullPath(Path.Combine(_controller.State.Settings.DownloadsPath, fileName));
        e.ResultFilePath = destination;
        e.Handled = true; // hide Edge's own download shelf

        var operation = e.DownloadOperation;
        var item = _activeItem;
        if (item != null)
            item.Status = "Downloading";
        Report($"Downloading '{fileName}'…", 0);

        operation.BytesReceivedChanged += (_, _) =>
        {
            if (operation.TotalBytesToReceive is > 0)
            {
                double percent = (double)operation.BytesReceived / operation.TotalBytesToReceive.Value * 100.0;
                Report($"Downloading '{fileName}'… {percent:N0}%", percent);
            }
        };

        operation.StateChanged += (_, _) =>
        {
            if (operation.State == CoreWebView2DownloadState.Completed)
            {
                _ = InstallArchiveAsync(destination, item);
            }
            else if (operation.State == CoreWebView2DownloadState.Interrupted)
            {
                Report($"Download interrupted: {operation.InterruptReason}", 0);
                if (item != null)
                    _ = SetItemStatusAsync(item, "Failed", $"Download interrupted ({operation.InterruptReason}).");
            }
        };
    }

    private Task InstallArchiveAsync(string archivePath, QueuedNexusDownload? item) => RunInstallAsync(async () =>
    {
        Report($"Installing '{Path.GetFileName(archivePath)}'…", 100);
        try
        {
            if (item != null)
                await SetItemStatusAsync(item, "Installing", null);
            var mod = await _controller.InstallDownloadedArchiveWithQueueMetaAsync(archivePath, item, ui.PromptFomodAsync);
            if (item != null)
                await SetItemStatusAsync(item, mod != null ? "Completed" : "Skipped", null);
            return mod;
        }
        catch (Exception ex) when (item != null)
        {
            await SetItemStatusAsync(item, "Failed", ex.Message);
            throw;
        }
    });

    private Task InstallNxmAsync(string nxmUri)
    {
        var item = _activeItem;
        return RunInstallAsync(() => _controller.DownloadAndInstallNxmAsync(
            nxmUri,
            item,
            ui.PromptFomodAsync,
            new Progress<double>(percent => Report(null, percent)),
            message => Report(message, null)));
    }

    /// <summary>Runs one install at a time, off the UI thread so large archives do not stall the browser.</summary>
    private async Task RunInstallAsync(Func<Task<ModEntry?>> install)
    {
        if (_isInstalling)
            return;
        _isInstalling = true;

        string result;
        bool succeeded = false;
        try
        {
            var mod = await Task.Run(install);
            result = mod != null ? $"Installed '{mod.Name}' ({SkylightUi.Count(mod.FileCount, "file")})." : "Installation skipped.";
            succeeded = true;
        }
        catch (Exception ex)
        {
            result = $"Install failed: {ex.Message}";
            _ = ui.ShowInfoAsync("Install failed", ex.Message, Tone.Danger);
        }

        ui.MainWindow.Post(() =>
        {
            _isInstalling = false;
            if (succeeded && IsQueueMode)
                NavigateToNextPending();
            Report(_activeItem == null || !succeeded || !IsQueueMode ? result : $"{result} {Status}", null);
        });
    }

    private async Task SetItemStatusAsync(QueuedNexusDownload item, string status, string? error)
    {
        item.Status = status;
        item.ErrorMessage = error;
        await _controller.SaveOnlyAsync();
    }

    private void Report(string? status, double? progress) => ui.MainWindow.Post(() =>
    {
        Status = status ?? Status;
        Progress = progress ?? Progress;
        Changed?.Invoke();
    });

    private static bool IsNxm(string uri) => uri.StartsWith("nxm://", StringComparison.OrdinalIgnoreCase);

    /// <summary>Keeps the native browser over <see cref="Viewport"/>, and out of the way of in-window dialogs it would cover.</summary>
    private void SyncLayout()
    {
        if (_host == null || !Viewport.IsMounted)
            return;

        _host.IsVisible = !ui.FomodModalOpen && !ui.ConfirmOpen;

        var box = Viewport.BorderBox;
        double scale = ui.MainWindow.PixelScale;
        _host.Bounds = new Rectangle(
            (int)Math.Round(box.X * scale),
            (int)Math.Round(box.Y * scale),
            (int)Math.Round(box.Width * scale),
            (int)Math.Round(box.Height * scale));
    }

    /// <summary>WebView2 places its dropdowns from the last position it was told about.</summary>
    private void SyncPosition()
    {
        var position = new Goo.Point(ui.MainWindow.X, ui.MainWindow.Y);
        if (_host == null || position.Equals(_lastPosition))
            return;
        _lastPosition = position;
        _host.NotifyParentWindowPositionChanged();
    }

    private async Task OnUiAsync(Func<Task> action) => await ui.MainWindow.InvokeAsync(action);

    private IntPtr GetWindowHandle()
    {
        var native = ui.MainWindow.NativeHandle;
        return native.Kind == NativeWindowKind.Win32
            ? native.Handle
            : throw new InvalidOperationException("The browser window is not ready.");
    }
}
