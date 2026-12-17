using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Goo;
using Goo.Widgets;
using Skylight.Core.Models;
using Skylight.Core.Services;

namespace Skylight.App.Services;

public sealed class GooUiContext
{
    private int _toastSeq;
    private Window? _mainWindow;

    public Window MainWindow => _mainWindow ?? throw new InvalidOperationException("MainWindow has not been attached yet.");
    public AppController Controller { get; }

    public string ActiveNavId { get; set; } = "mods";
    public string? GraphFocusModName { get; set; }

    // Global bottom activity state
    public ActivityKind CurrentActivityKind { get; private set; } = ActivityKind.Idle;
    public double CurrentActivityPercent { get; private set; } = 100;
    public string CurrentActivityMessage { get; private set; } = "Ready.";

    // Shared reactive notifications
    public List<ToastItem> Toasts { get; } = new();

    // Shared active modal request
    public bool ConfirmOpen { get; private set; }
    public string ConfirmTitle { get; private set; } = string.Empty;
    public string ConfirmMessage { get; private set; } = string.Empty;
    public string ConfirmButtonText { get; private set; } = "Confirm";
    public Tone ConfirmTone { get; private set; } = Tone.Neutral;
    public bool ConfirmShowCancel { get; private set; } = true;
    private TaskCompletionSource<bool>? _confirmTcs;

    // Active custom modals
    public bool LaunchConfigOpen { get; set; }
    public bool InstallLinkModalOpen { get; set; }
    public bool MiniBrowserModalOpen { get; set; }
    public MiniBrowserTarget? MiniBrowserTarget { get; set; }
    public List<MiniBrowserFile> MiniBrowserFiles { get; set; } = new();
    public bool MiniBrowserQueued { get; set; }
    public bool CategoryEditorOpen { get; set; }
    public bool ProfileManagerOpen { get; set; }
    public bool ColumnManagerOpen { get; set; }
    public ModEntry? EditingModDetails { get; set; }
    public bool FomodModalOpen { get; private set; }
    public bool IsBusyDeployingOrLaunching { get; set; }
    public FomodPackage? ActiveFomodPackage { get; private set; }
    public FomodEnvironmentContext? ActiveFomodEnv { get; private set; }
    private TaskCompletionSource<IReadOnlySet<string>?>? _fomodTcs;

    public event Action? RootChanged;
    public event Func<Key, KeyModifiers, bool, bool>? ViewShortcutPressed;

    public GooUiContext(AppController controller)
    {
        Controller = controller;

        Controller.StateChanged += () => PostRebuild();
        Controller.ActivityChanged += (kind, pct, msg) =>
        {
            _mainWindow?.Post(() =>
            {
                CurrentActivityKind = kind;
                CurrentActivityPercent = kind == ActivityKind.Idle ? 100 : pct;
                CurrentActivityMessage = msg;
                RootChanged?.Invoke();
            });
        };
    }

    public void AttachWindow(Window mainWindow)
    {
        _mainWindow = mainWindow;
        mainWindow.PreviewKeyPressed += OnWindowPreviewKeyPressed;
    }

    private bool OnWindowPreviewKeyPressed(Key key, KeyModifiers modifiers)
    {
        if (key == Key.Escape)
        {
            if (ConfirmOpen)
            {
                ResolveConfirm(false);
                return true;
            }
            if (FomodModalOpen)
            {
                ResolveFomod(null);
                return true;
            }
            if (ProfileManagerOpen)
            {
                ProfileManagerOpen = false;
                RootChanged?.Invoke();
                return true;
            }
            if (MiniBrowserModalOpen)
            {
                _ = CloseMiniBrowserModalAsync(queueDownload: true);
                return true;
            }
            if (InstallLinkModalOpen)
            {
                InstallLinkModalOpen = false;
                RootChanged?.Invoke();
                return true;
            }
            if (LaunchConfigOpen)
            {
                LaunchConfigOpen = false;
                RootChanged?.Invoke();
                return true;
            }
            if (CategoryEditorOpen)
            {
                CategoryEditorOpen = false;
                RootChanged?.Invoke();
                return true;
            }
            if (ColumnManagerOpen)
            {
                ColumnManagerOpen = false;
                RootChanged?.Invoke();
                return true;
            }
            if (EditingModDetails != null)
            {
                EditingModDetails = null;
                RootChanged?.Invoke();
                return true;
            }
        }

        if (ConfirmOpen || FomodModalOpen || ProfileManagerOpen || LaunchConfigOpen || CategoryEditorOpen || ColumnManagerOpen || EditingModDetails != null || InstallLinkModalOpen || MiniBrowserModalOpen)
            return false;

        bool editingText = _mainWindow?.Focus.EditsText ?? false;

        if (ViewShortcutPressed != null)
        {
            foreach (var handler in ViewShortcutPressed.GetInvocationList().Cast<Func<Key, KeyModifiers, bool, bool>>())
            {
                if (handler(key, modifiers, editingText))
                    return true;
            }
        }

        return false;
    }

    public void PostRebuild()
    {
        _mainWindow?.Post(() =>
        {
            if (_mainWindow != null &&
                (!string.Equals(Controller.State.Settings.Theme, GooThemeService.Current.Id, StringComparison.OrdinalIgnoreCase) ||
                 Controller.State.Settings.DisableRounding != GooThemeService.Current.DisableRounding))
            {
                GooThemeService.ApplyToWindow(_mainWindow, Controller.State.Settings.Theme, Controller.State.Settings.DisableRounding);
            }
            RootChanged?.Invoke();
        });
    }

    public void NotifyChanged() => RootChanged?.Invoke();

    public void NavigateTo(string navId)
    {
        ActiveNavId = navId;
        RootChanged?.Invoke();
    }

    public void InspectModInGraph(string modName)
    {
        GraphFocusModName = modName;
        ActiveNavId = "graph";
        RootChanged?.Invoke();
    }

    public void ShowToast(string title, string description = "", Tone tone = Tone.Info, int durationMs = 3600)
    {
        MainWindow.Post(() =>
        {
            var id = $"toast-{++_toastSeq}";
            Toasts.Add(new ToastItem
            {
                Id = id,
                Title = title,
                Description = description,
                Tone = tone,
                DurationMs = durationMs
            });
            if (Toasts.Count > 4)
                Toasts.RemoveAt(0);
            RootChanged?.Invoke();
        });
    }

    public void DismissToast(string id)
    {
        Toasts.RemoveAll(t => t.Id == id);
        RootChanged?.Invoke();
    }

    public Task<bool> ShowConfirmAsync(string title, string message, string confirmText = "Confirm", Tone tone = Tone.Neutral, bool showCancel = true)
    {
        var tcs = new TaskCompletionSource<bool>();
        MainWindow.Post(() =>
        {
            _confirmTcs?.TrySetResult(false);
            _confirmTcs = tcs;
            ConfirmTitle = title;
            ConfirmMessage = message;
            ConfirmButtonText = confirmText;
            ConfirmTone = tone;
            ConfirmShowCancel = showCancel;
            ConfirmOpen = true;
            RootChanged?.Invoke();
        });
        return tcs.Task;
    }

    public Task ShowInfoAsync(string title, string message, Tone tone = Tone.Info) =>
        ShowConfirmAsync(title, message, "OK", tone, showCancel: false);

    public void ResolveConfirm(bool accepted)
    {
        ConfirmOpen = false;
        var tcs = _confirmTcs;
        _confirmTcs = null;
        RootChanged?.Invoke();
        tcs?.TrySetResult(accepted);
    }

    public Task<IReadOnlySet<string>?> PromptFomodAsync(FomodPackage package, FomodEnvironmentContext env)
    {
        var tcs = new TaskCompletionSource<IReadOnlySet<string>?>();
        MainWindow.Post(() =>
        {
            _fomodTcs?.TrySetResult(null);
            _fomodTcs = tcs;
            ActiveFomodPackage = package;
            ActiveFomodEnv = env;
            FomodModalOpen = true;
            RootChanged?.Invoke();
        });
        return tcs.Task;
    }

    public void ResolveFomod(IReadOnlySet<string>? selections)
    {
        FomodModalOpen = false;
        ActiveFomodPackage = null;
        ActiveFomodEnv = null;
        var tcs = _fomodTcs;
        _fomodTcs = null;
        RootChanged?.Invoke();
        tcs?.TrySetResult(selections);
    }

    public async Task<string?> PickOpenFileAsync(string title, string initialPath, params FileDialogFilter[] filters)
    {
        var res = await MainWindow.ShowFileDialogAsync(FileDialogKind.OpenFile, new FileDialogOptions
        {
            Title = title,
            InitialPath = Directory.Exists(initialPath) ? initialPath : string.Empty,
            Filters = filters
        });
        return res.IsSuccess && res.Paths.Count > 0 ? res.Paths[0] : null;
    }

    public async Task<string?> PickSaveFileAsync(string title, string initialPath, params FileDialogFilter[] filters)
    {
        var res = await MainWindow.ShowFileDialogAsync(FileDialogKind.SaveFile, new FileDialogOptions
        {
            Title = title,
            InitialPath = initialPath,
            Filters = filters
        });
        return res.IsSuccess && res.Paths.Count > 0 ? res.Paths[0] : null;
    }

    public async Task<string?> PickFolderAsync(string title, string? initialPath = null)
    {
        var res = await MainWindow.ShowFileDialogAsync(FileDialogKind.Folder, new FileDialogOptions
        {
            Title = title,
            InitialPath = !string.IsNullOrWhiteSpace(initialPath) && Directory.Exists(initialPath) ? initialPath : string.Empty
        });
        return res.IsSuccess && res.Paths.Count > 0 ? res.Paths[0] : null;
    }

    public void OpenInstallLinkModal()
    {
        InstallLinkModalOpen = true;
        RootChanged?.Invoke();
    }

    public void CloseInstallLinkModal()
    {
        InstallLinkModalOpen = false;
        RootChanged?.Invoke();
    }

    public void OpenMiniBrowserModal(MiniBrowserTarget target)
    {
        MiniBrowserTarget = target;
        MiniBrowserFiles = new List<MiniBrowserFile>();
        MiniBrowserQueued = false;
        InstallLinkModalOpen = false;
        MiniBrowserModalOpen = true;
        RootChanged?.Invoke();
    }

    /// <summary>Closes the in-app Mini-Browser preview and adds the selected file to the download queue.</summary>
    public async Task CloseMiniBrowserModalAsync(bool queueDownload = true)
    {
        var target = MiniBrowserTarget;
        bool alreadyQueued = MiniBrowserQueued;
        MiniBrowserModalOpen = false;
        MiniBrowserTarget = null;
        MiniBrowserFiles = new List<MiniBrowserFile>();
        MiniBrowserQueued = false;

        if (queueDownload && target != null && !alreadyQueued)
        {
            await Controller.AddToDownloadQueueAsync(new QueuedNexusDownload
            {
                GameDomain = target.GameDomain,
                ModId = target.ModId,
                FileId = target.FileId,
                ModName = target.ModName,
                FileName = target.FileName,
                Status = "Pending",
                Notes = "Added from Install Mod link (" + target.NormalizedUrl + ")"
            });
            ShowToast("Added to download queue", $"{target.ModName} — {target.FileName}. Install it from Nexus Mods when ready.", Tone.Success);
        }

        RootChanged?.Invoke();
    }

    public void LaunchMiniBrowser(string? initialUrl = null)
    {
        var exe = ResolveMiniBrowserExe();
        if (exe == null)
        {
            ShowToast("Mini-Browser helper not built", "Build Skylight.sln to enable the WebView2 Mini-Browser.", Tone.Warning);
            return;
        }

        var args = string.IsNullOrWhiteSpace(initialUrl) ? string.Empty : $"--url \"{initialUrl}\"";
        Process.Start(new ProcessStartInfo
        {
            FileName = exe,
            Arguments = args,
            UseShellExecute = true
        });
    }

    private static string? ResolveMiniBrowserExe()
    {
        var baseDir = AppContext.BaseDirectory;
        string[] candidates =
        {
            Path.Combine(baseDir, "Skylight.MiniBrowser.exe"),
            Path.GetFullPath(Path.Combine(baseDir, @"..\..\..\..\Skylight.MiniBrowser\bin\Release\net10.0-windows\Skylight.MiniBrowser.exe")),
            Path.GetFullPath(Path.Combine(baseDir, @"..\..\..\..\Skylight.MiniBrowser\bin\Debug\net10.0-windows\Skylight.MiniBrowser.exe"))
        };
        return candidates.FirstOrDefault(File.Exists);
    }

    public void CopyToClipboard(string text)
    {
        var res = MainWindow.Clipboard.WriteText(text);
        if (res.Status != DataTransferStatus.Success)
            ShowToast("Clipboard error", res.Error ?? res.Status.ToString(), Tone.Warning);
    }
}
