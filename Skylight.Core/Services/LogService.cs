using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Skylight.Core.Models;

namespace Skylight.Core.Services;

public sealed class LogSourceInfo
{
    public string Name { get; set; } = string.Empty;
    public string Category { get; set; } = "General";
    public string FullPath { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public DateTimeOffset ModifiedAtUtc { get; set; }
    public int ErrorCount { get; set; }
    public int WarningCount { get; set; }
}

public sealed class LogLineEntry
{
    public int LineNumber { get; set; }
    public string Severity { get; set; } = "Info";
    public string Text { get; set; } = string.Empty;
}

public sealed class LogService
{
    private static readonly Regex ErrorPattern = new(
        @"\b(error|exception|fatal|crash|unhandled|stack\s*trace|access\s*violation|ctd)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex WarningPattern = new(
        @"\b(warn|warning|missing|failed|cannot\s+open|not\s+found)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public Task<List<LogSourceInfo>> DiscoverLogsAsync(AppSettings settings, CancellationToken cancellationToken = default) =>
        Task.Run(() => DiscoverLogs(settings), cancellationToken);

    public async Task<List<LogLineEntry>> ReadLogAsync(
        string filePath,
        int tailLines = 500,
        string? searchFilter = null,
        string? severityFilter = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return new List<LogLineEntry>();

        var allLines = new List<string>();
        await using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, useAsync: true))
        using (var reader = new StreamReader(fs))
        {
            while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
                allLines.Add(line);
        }

        return FilterLines(allLines, tailLines, searchFilter, severityFilter);
    }

    public List<LogSourceInfo> DiscoverLogs(AppSettings settings)
    {
        var results = new List<LogSourceInfo>();

        void ScanFolder(string? folder, string category, string pattern)
        {
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
                return;

            foreach (var file in Directory.EnumerateFiles(folder, pattern, SearchOption.TopDirectoryOnly))
            {
                try
                {
                    var fi = new FileInfo(file);
                    var (errs, warns) = QuickCountSeverities(file);
                    var resolvedCat = category == "SKSE" && fi.Name.Contains("crash", StringComparison.OrdinalIgnoreCase)
                        ? "Crash"
                        : category;

                    results.Add(new LogSourceInfo
                    {
                        Name = fi.Name,
                        Category = resolvedCat,
                        FullPath = fi.FullName,
                        SizeBytes = fi.Length,
                        ModifiedAtUtc = fi.LastWriteTimeUtc,
                        ErrorCount = errs,
                        WarningCount = warns
                    });
                }
                catch
                {
                    // Skip locked or unreadable files
                }
            }
        }

        ScanFolder(settings.SkylightLogsPath, "Skylight", "*.log");
        if (!string.IsNullOrWhiteSpace(settings.MyGamesPath))
        {
            ScanFolder(Path.Combine(settings.MyGamesPath, "SKSE"), "SKSE", "*.log");
            ScanFolder(Path.Combine(settings.MyGamesPath, "SKSE"), "Crash", "crash-*.txt");
            ScanFolder(Path.Combine(settings.MyGamesPath, "Logs", "Script"), "Papyrus", "*.log");
        }

        if (!string.IsNullOrWhiteSpace(settings.GameDataPath))
        {
            ScanFolder(Path.Combine(settings.GameDataPath, "NetScriptFramework", "Crash"), "Crash", "*.txt");
        }

        return results
            .OrderByDescending(l => l.ModifiedAtUtc)
            .ToList();
    }

    public List<LogLineEntry> ReadLog(string filePath, int tailLines = 500, string? searchFilter = null, string? severityFilter = null)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return new List<LogLineEntry>();

        var allLines = ReadAllLinesShared(filePath);
        return FilterLines(allLines, tailLines, searchFilter, severityFilter);
    }

    private static List<LogLineEntry> FilterLines(List<string> allLines, int tailLines, string? searchFilter, string? severityFilter)
    {
        int startIndex = tailLines > 0 && allLines.Count > tailLines ? allLines.Count - tailLines : 0;

        var entries = new List<LogLineEntry>();
        for (int i = startIndex; i < allLines.Count; i++)
        {
            var line = allLines[i];
            var sev = ClassifyLine(line);

            if (!string.IsNullOrWhiteSpace(severityFilter) &&
                !severityFilter.Equals("All", StringComparison.OrdinalIgnoreCase) &&
                !sev.Equals(severityFilter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(searchFilter) &&
                !line.Contains(searchFilter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            entries.Add(new LogLineEntry
            {
                LineNumber = i + 1,
                Severity = sev,
                Text = line
            });
        }

        return entries;
    }

    public static async Task AppendAppLogAsync(AppSettings settings, string component, string message, string level = "INFO", CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(settings.SkylightLogsPath))
            return;

        Directory.CreateDirectory(settings.SkylightLogsPath);
        var logFile = Path.Combine(settings.SkylightLogsPath, "skylight.log");
        var line = $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss}] [{level.ToUpperInvariant()}] [{component}] {message}{Environment.NewLine}";
        await File.AppendAllTextAsync(logFile, line, cancellationToken);
    }

    public static string ClassifyLine(string line)
    {
        if (ErrorPattern.IsMatch(line))
            return "Error";
        if (WarningPattern.IsMatch(line))
            return "Warning";
        return "Info";
    }

    private static (int Errors, int Warnings) QuickCountSeverities(string filePath)
    {
        int errs = 0;
        int warns = 0;
        var lines = ReadAllLinesShared(filePath, maxLinesToScan: 2000);
        foreach (var line in lines)
        {
            var sev = ClassifyLine(line);
            if (sev == "Error") errs++;
            else if (sev == "Warning") warns++;
        }
        return (errs, warns);
    }

    private static List<string> ReadAllLinesShared(string path, int? maxLinesToScan = null)
    {
        var lines = new List<string>();
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(fs);
        while (reader.ReadLine() is { } line)
        {
            lines.Add(line);
            if (maxLinesToScan.HasValue && lines.Count >= maxLinesToScan.Value)
                break;
        }
        return lines;
    }
}
