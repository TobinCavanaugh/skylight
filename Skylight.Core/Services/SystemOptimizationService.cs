using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using Skylight.Core.Models;

namespace Skylight.Core.Services;

public sealed class SystemHardwareInfo
{
    public string OsVersion { get; set; } = string.Empty;
    public string CpuName { get; set; } = string.Empty;
    public int LogicalCores { get; set; }
    public double TotalRamGb { get; set; }
    public List<GpuDeviceInfo> Gpus { get; set; } = new();
    public long? SkyrimDriveFreeGb { get; set; }
}

public sealed class GpuDeviceInfo
{
    public string Name { get; set; } = string.Empty;
    public double VramGb { get; set; }
    public string? Resolution { get; set; }
}

public static class SystemOptimizationService
{
    public static async Task<SystemHardwareInfo> GetHardwareInfoAsync(AppSettings? settings = null, CancellationToken cancellationToken = default)
    {
        var info = new SystemHardwareInfo
        {
            OsVersion = Environment.OSVersion.VersionString,
            LogicalCores = Environment.ProcessorCount,
            TotalRamGb = Math.Round(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / (1024.0 * 1024.0 * 1024.0), 1)
        };

        if (!string.IsNullOrWhiteSpace(settings?.GamePath))
        {
            try
            {
                var root = Path.GetPathRoot(settings.GamePath);
                if (!string.IsNullOrWhiteSpace(root))
                {
                    var drive = new DriveInfo(root);
                    if (drive.IsReady)
                        info.SkyrimDriveFreeGb = drive.AvailableFreeSpace / (1024L * 1024L * 1024L);
                }
            }
            catch
            {
                // Ignore drive lookup failures
            }
        }

        if (OperatingSystem.IsWindows())
        {
            info.CpuName = ReadCpuNameFromRegistry() ?? "Unknown CPU";
            await PopulateWindowsHardwareAsync(info, cancellationToken).ConfigureAwait(false);
        }

        return info;
    }

    [SupportedOSPlatform("windows")]
    private static string? ReadCpuNameFromRegistry()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            return (key?.GetValue("ProcessorNameString") as string)?.Trim();
        }
        catch
        {
            return null;
        }
    }

    private static async Task PopulateWindowsHardwareAsync(SystemHardwareInfo info, CancellationToken cancellationToken)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "powershell",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("-NoProfile");
            psi.ArgumentList.Add("-Command");
            psi.ArgumentList.Add(
                "Get-CimInstance Win32_VideoController | Select-Object Name, AdapterRAM, CurrentHorizontalResolution, CurrentVerticalResolution | ConvertTo-Json -Compress");

            using var proc = Process.Start(psi);
            if (proc == null)
                return;

            var json = await proc.StandardOutput.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
            await proc.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(json))
                return;

            using var doc = JsonDocument.Parse(json);
            var elements = doc.RootElement.ValueKind == JsonValueKind.Array
                ? doc.RootElement.EnumerateArray().ToList()
                : new List<JsonElement> { doc.RootElement };

            foreach (var el in elements)
            {
                var name = el.TryGetProperty("Name", out var n) ? n.GetString() ?? string.Empty : string.Empty;
                if (string.IsNullOrWhiteSpace(name))
                    continue;

                double vramGb = 0;
                if (el.TryGetProperty("AdapterRAM", out var ram) && ram.TryGetInt64(out var bytes) && bytes > 0)
                    vramGb = Math.Round(bytes / (1024.0 * 1024.0 * 1024.0), 1);

                string? res = null;
                if (el.TryGetProperty("CurrentHorizontalResolution", out var w) && w.TryGetInt32(out var wi) && wi > 0 &&
                    el.TryGetProperty("CurrentVerticalResolution", out var h) && h.TryGetInt32(out var hi) && hi > 0)
                {
                    res = $"{wi}x{hi}";
                }

                info.Gpus.Add(new GpuDeviceInfo
                {
                    Name = name,
                    VramGb = vramGb,
                    Resolution = res
                });
            }
        }
        catch
        {
            // Keep partial hardware info if CIM query fails
        }
    }

    public static Dictionary<string, Dictionary<string, Dictionary<string, string>>> ReadSkyrimIniFiles(AppSettings settings)
    {
        var result = new Dictionary<string, Dictionary<string, Dictionary<string, string>>>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(settings.MyGamesPath) || !Directory.Exists(settings.MyGamesPath))
            return result;

        foreach (var fileName in new[] { "Skyrim.ini", "SkyrimPrefs.ini", "SkyrimCustom.ini" })
        {
            var path = Path.Combine(settings.MyGamesPath, fileName);
            if (File.Exists(path))
                result[fileName] = ParseIni(File.ReadAllLines(path));
        }

        return result;
    }

    public static async Task<string> UpdateSkyrimIniSettingAsync(
        AppSettings settings,
        string fileName,
        string section,
        string key,
        string value,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(settings.MyGamesPath))
            throw new InvalidOperationException("MyGamesPath is not configured.");

        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Skyrim.ini", "SkyrimPrefs.ini", "SkyrimCustom.ini" };
        if (!allowed.Contains(fileName))
            throw new InvalidOperationException($"Unsupported INI file '{fileName}'. Allowed: Skyrim.ini, SkyrimPrefs.ini, SkyrimCustom.ini.");

        Directory.CreateDirectory(settings.MyGamesPath);
        var path = Path.Combine(settings.MyGamesPath, fileName);
        var lines = File.Exists(path)
            ? (await File.ReadAllLinesAsync(path, cancellationToken).ConfigureAwait(false)).ToList()
            : new List<string>();

        int sectionStart = -1;
        int sectionEnd = lines.Count;
        string headerTarget = $"[{section.Trim()}]";

        for (int i = 0; i < lines.Count; i++)
        {
            var t = lines[i].Trim();
            if (t.StartsWith('[') && t.EndsWith(']'))
            {
                if (sectionStart >= 0)
                {
                    sectionEnd = i;
                    break;
                }
                if (t.Equals(headerTarget, StringComparison.OrdinalIgnoreCase))
                    sectionStart = i;
            }
        }

        if (sectionStart < 0)
        {
            if (lines.Count > 0 && !string.IsNullOrWhiteSpace(lines[^1]))
                lines.Add(string.Empty);
            lines.Add(headerTarget);
            lines.Add($"{key}={value}");
        }
        else
        {
            bool replaced = false;
            for (int i = sectionStart + 1; i < sectionEnd; i++)
            {
                var t = lines[i].Trim();
                if (string.IsNullOrWhiteSpace(t) || t.StartsWith(';') || t.StartsWith('#'))
                    continue;

                int eq = t.IndexOf('=');
                if (eq > 0 && t[..eq].Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
                {
                    lines[i] = $"{key}={value}";
                    replaced = true;
                    break;
                }
            }

            if (!replaced)
            {
                int insertAt = sectionEnd;
                while (insertAt > sectionStart + 1 && string.IsNullOrWhiteSpace(lines[insertAt - 1]))
                    insertAt--;
                lines.Insert(insertAt, $"{key}={value}");
            }
        }

        await File.WriteAllLinesAsync(path, lines, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
        return path;
    }

    public static Dictionary<string, Dictionary<string, string>> ParseIni(IEnumerable<string> lines)
    {
        var sections = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        string currentSection = "General";

        foreach (var raw in lines)
        {
            var t = raw.Trim();
            if (string.IsNullOrWhiteSpace(t) || t.StartsWith(';') || t.StartsWith('#'))
                continue;

            if (t.StartsWith('[') && t.EndsWith(']') && t.Length > 2)
            {
                currentSection = t[1..^1].Trim();
                if (!sections.ContainsKey(currentSection))
                    sections[currentSection] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                continue;
            }

            int eq = t.IndexOf('=');
            if (eq > 0)
            {
                if (!sections.TryGetValue(currentSection, out var map))
                {
                    map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    sections[currentSection] = map;
                }
                map[t[..eq].Trim()] = t[(eq + 1)..].Trim();
            }
        }

        return sections;
    }
}
