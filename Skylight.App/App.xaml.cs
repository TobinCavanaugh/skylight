using System;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Skylight.App.Services;

namespace Skylight.App;

public partial class App : Application
{
    private const string MutexName = "SkylightModManager_SingleInstance_Mutex";
    private const string PipeName = "SkylightModManager_NxmPipe";
    private Mutex? _instanceMutex;
    private CancellationTokenSource? _pipeCts;

    protected override void OnStartup(StartupEventArgs e)
    {
        string? nxmArg = e.Args.FirstOrDefault(a => a.StartsWith("nxm://", StringComparison.OrdinalIgnoreCase));

        _instanceMutex = new Mutex(initiallyOwned: true, MutexName, out bool isFirstInstance);
        if (!isFirstInstance)
        {
            if (!string.IsNullOrWhiteSpace(nxmArg))
                SendNxmToRunningInstance(nxmArg);
            Shutdown();
            return;
        }

        DispatcherUnhandledException += (_, args) =>
        {
            MessageBox.Show($"Unexpected error:\n{args.Exception.Message}", "Skylight Error", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };

        base.OnStartup(e);
        ThemeManager.ApplyTheme("Midnight");

        var window = new MainWindow(nxmArg);
        _pipeCts = new CancellationTokenSource();
        _ = ListenForExternalNxmAsync(window, _pipeCts.Token);
        window.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _pipeCts?.Cancel();
        _instanceMutex?.Dispose();
        base.OnExit(e);
    }

    private static void SendNxmToRunningInstance(string nxmUri)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(2000);
            using var writer = new StreamWriter(client);
            writer.WriteLine(nxmUri);
            writer.Flush();
        }
        catch
        {
            // Best-effort handoff
        }
    }

    private static async Task ListenForExternalNxmAsync(MainWindow window, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var server = new NamedPipeServerStream(PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                await server.WaitForConnectionAsync(ct);
                using var reader = new StreamReader(server);
                var uri = await reader.ReadLineAsync(ct);
                if (!string.IsNullOrWhiteSpace(uri))
                {
                    await window.Dispatcher.InvokeAsync(async () =>
                    {
                        if (window.WindowState == WindowState.Minimized)
                            window.WindowState = WindowState.Normal;
                        window.Activate();
                        await window.HandleExternalNxmAsync(uri);
                    });
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                await Task.Delay(250, ct);
            }
        }
    }
}
