using System;
using System.Windows;
using Skylight.App.Services;
using Skylight.App.Views;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace Skylight.App;

public partial class MiniBrowserApp : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ApplicationThemeManager.Apply(ApplicationTheme.Dark, WindowBackdropType.Mica);

        string? initialUrl = null;
        for (int i = 0; i < e.Args.Length - 1; i++)
        {
            if (e.Args[i].Equals("--url", StringComparison.OrdinalIgnoreCase))
                initialUrl = e.Args[i + 1];
        }

        var controller = new AppController();
        await controller.InitializeAsync();

        var win = new NexusMiniBrowserWindow(controller, initialUrl);
        MainWindow = win;
        win.Show();
    }
}
