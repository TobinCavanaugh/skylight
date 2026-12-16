using System;
using System.Linq;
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
        Application.Configure("Skylight", "2.0.0", "com.skylight.modmanager");

        var single = Application.AcquireSingleInstance(args);
        if (single.Status == SingleInstanceStatus.Forwarded)
            return;

        using var singleInstanceLease = single.Lease;

        var nxmArg = args.FirstOrDefault(a => a.StartsWith("nxm://", StringComparison.OrdinalIgnoreCase));
        var controller = new AppController { PendingNxmUri = nxmArg };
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
        GooThemeService.ApplyToWindow(window, "Midnight");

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

        window.Open();

        _ = Task.Run(async () =>
        {
            try
            {
                await controller.InitializeAsync();
                window.Post(() =>
                {
                    GooThemeService.ApplyToWindow(window, controller.State.Settings.Theme);
                    if (!string.IsNullOrWhiteSpace(controller.PendingNxmUri))
                    {
                        ui.NavigateTo("nexus");
                        _ = HandleExternalNxmAsync(ui, controller.PendingNxmUri);
                    }
                    else
                    {
                        ui.NotifyChanged();
                    }
                });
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
                (pkg, env) => ui.PromptFomodAsync(pkg, env).GetAwaiter().GetResult());
            if (mod != null)
                ui.ShowToast("Mod installed", mod.Name, Goo.Widgets.Tone.Success);
        }
        catch (Exception ex)
        {
            await ui.ShowInfoAsync("NXM Error", ex.Message, Goo.Widgets.Tone.Danger);
        }
    }
}
