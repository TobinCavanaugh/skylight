using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Skylight.Core.Models;

namespace Skylight.Core.Services;

public sealed class StartupDialogRecord
{
    public DateTimeOffset CapturedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public string ProcessName { get; set; } = string.Empty;
    public int ProcessId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
}

public sealed class SksePluginFailure
{
    public string PluginDll { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
}

public sealed class SkseStartupReport
{
    public string? SkseLogPath { get; set; }
    public string? RuntimeLine { get; set; }
    public List<string> LoadedPlugins { get; set; } = new();
    public List<SksePluginFailure> FailedPlugins { get; set; } = new();
}

public static class StartupDiagnosticsService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private static readonly Regex CheckingPluginRegex = new(
        @"^checking plugin\s+(.+\.dll)\s*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex LoadedCorrectlyRegex = new(
        @"^plugin\s+(.+\.dll)\s*\(.*?\)\s+loaded correctly",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex FailedPluginLineRegex = new(
        @"^plugin\s+([^\s]+\.dll)\s*(?:\(.*?\))?\s*(.+)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLengthW(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    public static string GetDialogsFilePath(AppSettings settings)
    {
        var dir = !string.IsNullOrWhiteSpace(settings.SkylightLogsPath)
            ? settings.SkylightLogsPath
            : Path.Combine(PathDetector.DefaultWorkspaceRoot, "logs");
        return Path.Combine(dir, "startup_dialogs.json");
    }

    public static List<StartupDialogRecord> ReadStartupDialogs(AppSettings settings)
    {
        var path = GetDialogsFilePath(settings);
        if (!File.Exists(path))
            return new List<StartupDialogRecord>();

        try
        {
            var json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<List<StartupDialogRecord>>(json, JsonOptions) ?? new List<StartupDialogRecord>();
        }
        catch
        {
            return new List<StartupDialogRecord>();
        }
    }

    public static async Task RecordDialogAsync(AppSettings settings, StartupDialogRecord record, CancellationToken ct = default)
    {
        var path = GetDialogsFilePath(settings);
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        var existing = ReadStartupDialogs(settings);
        existing.Add(record);
        if (existing.Count > 100)
            existing = existing.Skip(existing.Count - 100).ToList();

        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(existing, JsonOptions), ct).ConfigureAwait(false);
        await LogService.AppendAppLogAsync(
            settings,
            "StartupDialog",
            $"[{record.ProcessName}] {record.Title}: {record.Message.Replace('\r', ' ').Replace('\n', ' ')}",
            "WARN",
            ct).ConfigureAwait(false);
    }

    public static async Task WatchLaunchDialogsAsync(
        AppSettings settings,
        int? launchedPid,
        TimeSpan duration,
        CancellationToken ct = default)
    {
        if (!OperatingSystem.IsWindows())
            return;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var deadline = DateTimeOffset.UtcNow + duration;

        while (DateTimeOffset.UtcNow < deadline && !ct.IsCancellationRequested)
        {
            try
            {
                var found = ScanActiveStartupDialogs(launchedPid);
                foreach (var dlg in found)
                {
                    var key = $"{dlg.ProcessId}|{dlg.Title}|{dlg.Message}";
                    if (seen.Add(key))
                        await RecordDialogAsync(settings, dlg, ct).ConfigureAwait(false);
                }
            }
            catch
            {
                // Non-fatal background inspection
            }

            await Task.Delay(350, ct).ConfigureAwait(false);
        }
    }

    public static List<StartupDialogRecord> ScanActiveStartupDialogs(int? targetPid = null)
    {
        var results = new List<StartupDialogRecord>();
        if (!OperatingSystem.IsWindows())
            return results;

        var targetNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "skse64_loader",
            "SkyrimSE",
            "SkyrimSELauncher",
            "Pandora Behaviour Engine+"
        };

        EnumWindows((hWnd, _) =>
        {
            if (!IsWindowVisible(hWnd))
                return true;

            var cls = ReadClassName(hWnd);
            if (!cls.Equals("#32770", StringComparison.Ordinal))
                return true;

            GetWindowThreadProcessId(hWnd, out uint pid);
            string procName = string.Empty;
            try
            {
                using var proc = Process.GetProcessById((int)pid);
                procName = proc.ProcessName;
            }
            catch
            {
                return true;
            }

            bool matchesTarget = (targetPid.HasValue && pid == targetPid.Value) || targetNames.Contains(procName);
            if (!matchesTarget)
                return true;

            var title = ReadWindowText(hWnd);
            var bodyParts = new List<string>();
            EnumChildWindows(hWnd, (child, _) =>
            {
                var childCls = ReadClassName(child);
                if (childCls.Equals("Static", StringComparison.OrdinalIgnoreCase) ||
                    childCls.Equals("Edit", StringComparison.OrdinalIgnoreCase))
                {
                    var txt = ReadWindowText(child);
                    if (!string.IsNullOrWhiteSpace(txt))
                        bodyParts.Add(txt.Trim());
                }
                return true;
            }, IntPtr.Zero);

            var body = string.Join(Environment.NewLine, bodyParts.Distinct(StringComparer.Ordinal));
            if (!string.IsNullOrWhiteSpace(title) || !string.IsNullOrWhiteSpace(body))
            {
                results.Add(new StartupDialogRecord
                {
                    CapturedAtUtc = DateTimeOffset.UtcNow,
                    ProcessName = procName,
                    ProcessId = (int)pid,
                    Title = title,
                    Message = body
                });
            }

            return true;
        }, IntPtr.Zero);

        return results;
    }

    public static SkseStartupReport AnalyzeSksePluginStatus(AppSettings settings)
    {
        var report = new SkseStartupReport();
        if (string.IsNullOrWhiteSpace(settings.MyGamesPath))
            return report;

        var skseLog = Path.Combine(settings.MyGamesPath, "SKSE", "skse64.log");
        if (!File.Exists(skseLog))
            return report;

        report.SkseLogPath = skseLog;
        var checkedPlugins = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var loadedPlugins = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var recordedFailures = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        using var fs = new FileStream(skseLog, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(fs);
        string? lastCheckedPlugin = null;

        while (reader.ReadLine() is { } raw)
        {
            var line = raw.Trim();
            if (line.StartsWith("SKSE64 runtime:", StringComparison.OrdinalIgnoreCase))
            {
                report.RuntimeLine = line;
                continue;
            }

            var chk = CheckingPluginRegex.Match(line);
            if (chk.Success)
            {
                lastCheckedPlugin = chk.Groups[1].Value.Trim();
                checkedPlugins.Add(lastCheckedPlugin);
                continue;
            }

            var loaded = LoadedCorrectlyRegex.Match(line);
            if (loaded.Success)
            {
                var dll = loaded.Groups[1].Value.Trim();
                loadedPlugins.Add(dll);
                continue;
            }

            var fail = FailedPluginLineRegex.Match(line);
            if (fail.Success && !line.Contains("loaded correctly", StringComparison.OrdinalIgnoreCase))
            {
                var dll = fail.Groups[1].Value.Trim();
                var reason = fail.Groups[2].Value.Trim();
                if (recordedFailures.Add(dll))
                {
                    report.FailedPlugins.Add(new SksePluginFailure { PluginDll = dll, Reason = reason });
                }
                continue;
            }

            if (lastCheckedPlugin != null &&
                (line.Contains("couldn't load plugin", StringComparison.OrdinalIgnoreCase) ||
                 line.Contains("not a valid dll", StringComparison.OrdinalIgnoreCase) ||
                 line.Contains("disabled", StringComparison.OrdinalIgnoreCase) ||
                 line.Contains("incompatible", StringComparison.OrdinalIgnoreCase)))
            {
                if (recordedFailures.Add(lastCheckedPlugin))
                {
                    report.FailedPlugins.Add(new SksePluginFailure
                    {
                        PluginDll = lastCheckedPlugin,
                        Reason = line
                    });
                }
            }
        }

        foreach (var checkedDll in checkedPlugins)
        {
            if (!loadedPlugins.Contains(checkedDll) && !recordedFailures.Contains(checkedDll))
            {
                report.FailedPlugins.Add(new SksePluginFailure
                {
                    PluginDll = checkedDll,
                    Reason = "Checked by SKSE64 but did not finish loading."
                });
            }
        }

        report.LoadedPlugins = loadedPlugins.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToList();
        return report;
    }

    private static string ReadClassName(IntPtr hWnd)
    {
        var sb = new StringBuilder(256);
        int len = GetClassNameW(hWnd, sb, sb.Capacity);
        return len > 0 ? sb.ToString(0, len) : string.Empty;
    }

    private static string ReadWindowText(IntPtr hWnd)
    {
        int len = GetWindowTextLengthW(hWnd);
        if (len <= 0)
            return string.Empty;
        var sb = new StringBuilder(len + 2);
        int read = GetWindowTextW(hWnd, sb, sb.Capacity);
        return read > 0 ? sb.ToString(0, read) : string.Empty;
    }
}
