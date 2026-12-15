using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Skylight.Mcp;

Console.InputEncoding = Encoding.UTF8;
Console.OutputEncoding = Encoding.UTF8;

string? statePath = Environment.GetEnvironmentVariable("SKYLIGHT_STATE_PATH");
for (int i = 0; i < args.Length - 1; i++)
{
    if (args[i].Equals("--state", StringComparison.OrdinalIgnoreCase))
        statePath = args[i + 1];
}

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};

var server = new McpServer(statePath);
await server.RunAsync(Console.In, Console.Out, cts.Token);
