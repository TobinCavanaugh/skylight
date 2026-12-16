using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using Skylight.App.Services;
using Skylight.Core.Models;
using Skylight.Core.Services;
using Wpf.Ui.Controls;
using MessageBox = System.Windows.MessageBox;
using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxImage = System.Windows.MessageBoxImage;

namespace Skylight.App.Views;

public partial class NexusMiniBrowserWindow : FluentWindow
{
    private readonly AppController _controller;
    private readonly string? _initialUrl;
    private QueuedNexusDownload? _activeQueueItem;
    private bool _isProcessingDownload;

    public NexusMiniBrowserWindow(AppController controller, string? initialUrl = null)
    {
        _controller = controller;
        _initialUrl = initialUrl;
        InitializeComponent();
        Loaded += OnLoaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            var webViewDataDir = Path.Combine(PathDetector.DefaultWorkspaceRoot, "webview");
            Directory.CreateDirectory(webViewDataDir);

            var env = await CoreWebView2Environment.CreateAsync(userDataFolder: webViewDataDir);
            await WebView.EnsureCoreWebView2Async(env);

            WebView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = true;
            WebView.CoreWebView2.Settings.IsStatusBarEnabled = true;

            WebView.CoreWebView2.NavigationStarting += OnNavigationStarting;
            WebView.CoreWebView2.NewWindowRequested += OnNewWindowRequested;
            WebView.CoreWebView2.DownloadStarting += OnDownloadStarting;

            if (!string.IsNullOrWhiteSpace(_initialUrl))
            {
                TxtQueueTitle.Text = "Nexus Mods Browser";
                BtnSkip.Visibility = Visibility.Collapsed;
                WebView.CoreWebView2.Navigate(_initialUrl);
            }
            else
            {
                NavigateToNextPending();
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Could not initialize embedded WebView2 browser:\n{ex.Message}", "Mini-Browser Error", MessageBoxButton.OK, MessageBoxImage.Error);
            Close();
        }
    }

    private void NavigateToNextPending()
    {
        var pendingList = _controller.State.DownloadQueue.Where(q => q.Status == "Pending").ToList();
        var total = _controller.State.DownloadQueue.Count;
        int completed = _controller.State.DownloadQueue.Count(q => q.Status == "Completed");

        if (pendingList.Count == 0)
        {
            _activeQueueItem = null;
            TxtQueueTitle.Text = $"Queue Complete ({completed}/{total} installed)";
            TxtInstallStatus.Text = "All queued mods processed! You can close this window.";
            BtnSkip.IsEnabled = false;
            return;
        }

        _activeQueueItem = pendingList[0];
        BtnSkip.IsEnabled = true;
        TxtQueueTitle.Text = $"Queued ({completed + 1} of {total}): {_activeQueueItem.ModName}";
        TxtInstallStatus.Text = $"Waiting for download click on Mod #{_activeQueueItem.ModId}...";
        PrgInstall.Value = 0;

        WebView.CoreWebView2.Navigate(_activeQueueItem.FilesPageUrl);
    }

    private void OnNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        if (e.Uri.StartsWith("nxm://", StringComparison.OrdinalIgnoreCase))
        {
            e.Cancel = true;
            _ = HandleCapturedNxmAsync(e.Uri);
        }
    }

    private void OnNewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        e.Handled = true;
        if (e.Uri.StartsWith("nxm://", StringComparison.OrdinalIgnoreCase))
        {
            _ = HandleCapturedNxmAsync(e.Uri);
        }
        else if (!string.IsNullOrWhiteSpace(e.Uri))
        {
            WebView.CoreWebView2.Navigate(e.Uri);
        }
    }

    private void OnDownloadStarting(object? sender, CoreWebView2DownloadStartingEventArgs e)
    {
        // Redirect direct browser Slow/Manual archive downloads straight into Skylight Downloads & auto-install
        var fileName = Path.GetFileName(e.ResultFilePath);
        if (string.IsNullOrWhiteSpace(fileName))
            fileName = $"nexus_mod_{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}.zip";

        Directory.CreateDirectory(_controller.State.Settings.DownloadsPath);
        var destPath = Path.Combine(_controller.State.Settings.DownloadsPath, fileName);
        e.ResultFilePath = destPath;
        e.Handled = true; // Suppress Edge default download shelf

        var op = e.DownloadOperation;
        var targetQueueItem = _activeQueueItem;
        if (targetQueueItem != null)
            targetQueueItem.Status = "Downloading";

        TxtInstallStatus.Text = $"Downloading '{fileName}' via Mini-Browser...";
        _controller.ReportActivity(ActivityKind.Downloading, 5, $"Downloading '{fileName}'...");
        op.BytesReceivedChanged += (_, _) =>
        {
            Dispatcher.Invoke(() =>
            {
                if (op.TotalBytesToReceive is > 0)
                {
                    double pct = (double)op.BytesReceived / op.TotalBytesToReceive.Value * 100.0;
                    PrgInstall.Value = pct;
                    _controller.ReportActivity(ActivityKind.Downloading, pct * 0.9, $"Downloading '{fileName}'... {pct:N0}%");
                }
            });
        };

        op.StateChanged += async (_, _) =>
        {
            if (op.State == CoreWebView2DownloadState.Completed)
            {
                await Dispatcher.InvokeAsync(async () =>
                {
                    await InstallArchiveFromBrowserDownloadAsync(destPath, targetQueueItem);
                });
            }
            else if (op.State == CoreWebView2DownloadState.Interrupted)
            {
                await Dispatcher.InvokeAsync(async () =>
                {
                    if (targetQueueItem != null)
                    {
                        targetQueueItem.Status = "Failed";
                        targetQueueItem.ErrorMessage = $"Download interrupted ({op.InterruptReason}).";
                        await _controller.SaveOnlyAsync();
                    }
                    TxtInstallStatus.Text = $"Download interrupted: {op.InterruptReason}";
                });
            }
        };
    }

    private async Task InstallArchiveFromBrowserDownloadAsync(string archivePath, QueuedNexusDownload? queueItem)
    {
        if (_isProcessingDownload)
            return;
        _isProcessingDownload = true;

        try
        {
            PrgInstall.Value = 100;
            _controller.ReportActivity(ActivityKind.Downloading, 94, $"Installing '{Path.GetFileName(archivePath)}'...");
            TxtInstallStatus.Text = $"Installing '{Path.GetFileName(archivePath)}'...";
            if (queueItem != null)
            {
                queueItem.Status = "Installing";
                await _controller.SaveOnlyAsync();
            }

            var mod = await _controller.InstallDownloadedArchiveWithQueueMetaAsync(
                archivePath,
                queueItem,
                (pkg, env) =>
                {
                    var wizard = new FomodWizardWindow(pkg, env) { Owner = this };
                    return wizard.ShowDialog() == true ? wizard.SelectedPluginIds : null;
                });

            if (queueItem != null)
            {
                queueItem.Status = mod != null ? "Completed" : "Skipped";
                queueItem.ErrorMessage = null;
                await _controller.SaveOnlyAsync();
            }

            _controller.CompleteActivity(ActivityKind.Downloading, mod != null ? $"Installed '{mod.Name}'." : "Cancelled.");
            TxtInstallStatus.Text = mod != null
                ? $"Installed '{mod.Name}' ({mod.FileCount} files)!"
                : "FOMOD installation cancelled.";

            if (string.IsNullOrWhiteSpace(_initialUrl))
                NavigateToNextPending();
        }
        catch (Exception ex)
        {
            if (queueItem != null)
            {
                queueItem.Status = "Failed";
                queueItem.ErrorMessage = ex.Message;
                await _controller.SaveOnlyAsync();
            }
            TxtInstallStatus.Text = $"Install error: {ex.Message}";
        }
        finally
        {
            _isProcessingDownload = false;
        }
    }

    private async Task HandleCapturedNxmAsync(string nxmUri)
    {
        if (_isProcessingDownload)
            return;
        _isProcessingDownload = true;

        try
        {
            PrgInstall.Value = 0;
            var progress = new Progress<double>(p => PrgInstall.Value = p);
            var installed = await _controller.DownloadAndInstallNxmAsync(
                nxmUri,
                _activeQueueItem,
                (pkg, env) =>
                {
                    var wizard = new FomodWizardWindow(pkg, env) { Owner = this };
                    return wizard.ShowDialog() == true ? wizard.SelectedPluginIds : null;
                },
                progress,
                msg => TxtInstallStatus.Text = msg);

            TxtInstallStatus.Text = installed != null
                ? $"Installed '{installed.Name}' ({installed.FileCount} files)!"
                : "Installation skipped.";

            if (string.IsNullOrWhiteSpace(_initialUrl))
                NavigateToNextPending();
        }
        catch (Exception ex)
        {
            TxtInstallStatus.Text = $"NXM error: {ex.Message}";
            MessageBox.Show($"Could not download via NXM:\n{ex.Message}", "Nexus Download Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _isProcessingDownload = false;
        }
    }

    private void OnBackClick(object sender, RoutedEventArgs e)
    {
        if (WebView.CoreWebView2?.CanGoBack == true)
            WebView.CoreWebView2.GoBack();
    }

    private void OnReloadClick(object sender, RoutedEventArgs e)
    {
        WebView.CoreWebView2?.Reload();
    }

    private async void OnSkipClick(object sender, RoutedEventArgs e)
    {
        if (_activeQueueItem != null)
        {
            _activeQueueItem.Status = "Skipped";
            await _controller.SaveOnlyAsync();
        }
        NavigateToNextPending();
    }
}
