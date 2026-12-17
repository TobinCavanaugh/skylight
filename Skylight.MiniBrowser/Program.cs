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
        string? initialUrl = null;
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i].Equals("--url", StringComparison.OrdinalIgnoreCase))
                initialUrl = args[i + 1];
        }

        Application.Configure("Skylight Mini-Browser", "2.0.0", "com.skylight.minibrowser");

        var controller = new AppController();
        controller.ApplyPreloadedWorkspace(JsonProfileService.LoadWorkspaceAsync().GetAwaiter().GetResult());
        var settings = controller.State.Settings;

        var ui = new GooUiContext(controller);
        var browser = new MiniBrowserHost(ui, initialUrl);
        var window = new Window
        {
            Title = "Skylight Nexus Mini-Browser",
            Size = new LayoutSize(1020, 720),
            MinSize = new LayoutSize(680, 480),
            Root = new MiniBrowserCell(ui, browser)
        };

        ui.AttachWindow(window);
        GooThemeService.ApplyToWindow(
            window,
            string.IsNullOrWhiteSpace(settings.Theme) ? GooThemeService.DefaultThemeId : settings.Theme,
            settings.DisableRounding);

        window.Open();
        window.Post(() => _ = browser.StartAsync());
        Application.Run(window);
        browser.Dispose();
    }
}
