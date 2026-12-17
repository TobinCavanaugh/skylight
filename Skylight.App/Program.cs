using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime;
using System.Threading.Tasks;
using Goo;
using Skylight.App.Services;
using Skylight.App.Views;
using Skylight.Core.Services;

namespace Skylight.App;

public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        var startupSw = Stopwatch.StartNew();
        try
        {
            var jitProfileDir = Path.Combine(PathDetector.DefaultWorkspaceRoot, "cache");
            Directory.CreateDirectory(jitProfileDir);
            ProfileOptimization.SetProfileRoot(jitProfileDir);
            ProfileOptimization.StartProfile("skylight-startup.jitprofile");
        }
        catch
        {
            // JIT profile cache is optional
        }

        // Pre-load state.json concurrently while Goo single-instance & window initialize.
        var preloadWorkspaceTask = JsonProfileService.LoadWorkspaceAsync();

        Application.Configure("Skylight", "2.0.0", "com.skylight.modmanager");
        long tCfg = startupSw.ElapsedMilliseconds;

        var single = Application.AcquireSingleInstance(args);
        if (single.Status == SingleInstanceStatus.Forwarded)
            return;
        long tSingle = startupSw.ElapsedMilliseconds;

        using var singleInstanceLease = single.Lease;

        var nxmArg = args.FirstOrDefault(a => a.StartsWith("nxm://", StringComparison.OrdinalIgnoreCase));
        var controller = new AppController { PendingNxmUri = nxmArg };
        if (preloadWorkspaceTask.IsCompletedSuccessfully)
            controller.ApplyPreloadedWorkspace(preloadWorkspaceTask.Result);

        var ui = new GooUiContext(controller);

        var window = new Window
        {
            Title = "Skylight — Skyrim Mod Manager",
            Size = new LayoutSize(1280, 800),
            MinSize = new LayoutSize(680, 480),
            Backdrop = WindowBackdrop.Blur,
            WindowsBackdrop = new WindowsBackdropOptions { Material = WindowsBackdropMaterial.Mica },
            BackdropFallbackColor = GooThemeService.Current.Surface,
            Root = new SkylightRootCell(ui)
        };

        ui.AttachWindow(window);
        GooThemeService.ApplyToWindow(
            window,
            string.IsNullOrWhiteSpace(controller.State.Settings.Theme) ? GooThemeService.DefaultThemeId : controller.State.Settings.Theme,
            controller.State.Settings.DisableRounding);
        long tPreOpen = startupSw.ElapsedMilliseconds;

        Application.Activated += activation =>
        {
            var incoming = activation.Arguments?.FirstOrDefault(a => a.StartsWith("nxm://", StringComparison.OrdinalIgnoreCase))
                           ?? activation.Target?.AbsoluteUri;
            if (!string.IsNullOrWhiteSpace(incoming) && incoming.StartsWith("nxm://", StringComparison.OrdinalIgnoreCase))
            {
                window.Post(() =>
                {
                    ui.NavigateTo("nexus");
                    _ = HandleExternalNxmAsync(ui, incoming);
                });
            }
        };

        controller.WorkspaceLoaded += () => window.Post(() =>
        {
            GooThemeService.ApplyToWindow(window, controller.State.Settings.Theme, controller.State.Settings.DisableRounding);
            if (!string.IsNullOrWhiteSpace(controller.PendingNxmUri))
            {
                var uri = controller.PendingNxmUri;
                controller.PendingNxmUri = null;
                ui.NavigateTo("nexus");
                _ = HandleExternalNxmAsync(ui, uri);
            }
            else
            {
                ui.NotifyChanged();
            }
        });

        window.Open();
        long tOpen = startupSw.ElapsedMilliseconds;
        var winTimings = $"cfg={tCfg}ms, single={tSingle}ms, preOpen={tPreOpen}ms, open={tOpen}ms";

        if (!string.IsNullOrWhiteSpace(controller.PendingNxmUri) && preloadWorkspaceTask.IsCompletedSuccessfully)
        {
            var uri = controller.PendingNxmUri;
            controller.PendingNxmUri = null;
            window.Post(() =>
            {
                ui.NavigateTo("nexus");
                _ = HandleExternalNxmAsync(ui, uri);
            });
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await controller.InitializeAsync(preloadWorkspaceTask, startupSw, winTimings);
            }
            catch (Exception ex)
            {
                window.Post(() => _ = ui.ShowInfoAsync("Initialization Error", ex.Message, Goo.Widgets.Tone.Danger));
            }
        });

        Application.Run(window);
    }

    private static async Task HandleExternalNxmAsync(GooUiContext ui, string nxmUri)
    {
        try
        {
            var mod = await ui.Controller.DownloadAndInstallNxmAsync(
                nxmUri,
                null,
                ui.PromptFomodAsync);
            if (mod != null)
                ui.ShowToast("Mod installed", mod.Name, Goo.Widgets.Tone.Success);
        }
        catch (Exception ex)
        {
            await ui.ShowInfoAsync("NXM Error", ex.Message, Goo.Widgets.Tone.Danger);
        }
    }
}
