using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Skylight.Core.Models;

namespace Skylight.Core.Services;

public sealed class DeploymentService
{
    private const string ManifestFileName = "skylight.deployment.json";
    private const string VortexManifestFileName = "vortex.deployment.json";
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private static readonly HashSet<string> ImplicitBasePlugins = new(StringComparer.OrdinalIgnoreCase)
    {
        "Skyrim.esm",
        "Update.esm",
        "Dawnguard.esm",
        "HearthFires.esm",
        "Dragonborn.esm"
    };

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateHardLinkW(string lpFileName, string lpExistingFileName, IntPtr lpSecurityAttributes);

    private static int IoParallelism => Math.Clamp(Environment.ProcessorCount * 2, 4, 16);

    public async Task<DeploymentResult> DeployAsync(
        AppSettings settings,
        IEnumerable<ModEntry> mods,
        IEnumerable<PluginEntry> plugins,
        CancellationToken cancellationToken = default,
        IProgress<DeploymentProgress>? progress = null)
    {
        if (string.IsNullOrWhiteSpace(settings.GameDataPath))
            throw new InvalidOperationException("Skyrim Data path is not configured.");

        var sw = Stopwatch.StartNew();
        var allMods = mods.OrderBy(m => m.Priority).ToList();
        var enabledMods = allMods.Where(m => m.Enabled).ToList();
        var disabledMods = allMods.Where(m => !m.Enabled).ToList();

        var existingManifest = ReadCurrentManifest(settings);
        var result = new DeploymentResult();

        var (manifest, warnings, removedCount, unchangedCount) = await Task.Run(() =>
        {
            Directory.CreateDirectory(settings.GameDataPath);
            var warnBag = new ConcurrentBag<string>();
            var parallelOpts = new ParallelOptions
            {
                MaxDegreeOfParallelism = IoParallelism,
                CancellationToken = cancellationToken
            };

            // 1. Hand over cleanly from Vortex if vortex.deployment.json is still present
            int removed = PurgeVortexDeploymentIfPresent(settings, warnBag, parallelOpts);

            // 2. Enumerate enabled mods' files in parallel, then merge in Priority order
            progress?.Report(new DeploymentProgress("Scanning mods", 0, enabledMods.Count));
            var modFilesByIndex = new List<(string RelPath, string FullPath, long Length, long LastWriteTicks)>[enabledMods.Count];
            Parallel.For(0, enabledMods.Count, parallelOpts, i =>
            {
                var list = new List<(string, string, long, long)>();
                foreach (var (rel, full) in ConflictAnalyzer.EnumerateModFiles(enabledMods[i].SourcePath))
                {
                    var fi = new FileInfo(full);
                    list.Add((rel, full, fi.Length, fi.LastWriteTimeUtc.Ticks));
                }
                modFilesByIndex[i] = list;
            });

            var winners = new Dictionary<string, (ModEntry Mod, string SourceFile, long Length, long LastWriteTicks)>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < enabledMods.Count; i++)
            {
                var mod = enabledMods[i];
                foreach (var item in modFilesByIndex[i])
                    winners[item.RelPath] = (mod, item.FullPath, item.Length, item.LastWriteTicks);
            }

            // 3. Differential comparison against existing Skylight deployment manifest
            var prevByRel = new Dictionary<string, DeploymentManifestEntry>(StringComparer.OrdinalIgnoreCase);
            if (existingManifest?.Files != null)
            {
                foreach (var entry in existingManifest.Files)
                    prevByRel[entry.RelativePath] = entry;
            }

            var toRemove = prevByRel.Values
                .Where(e => !winners.ContainsKey(e.RelativePath))
                .ToList();

            string desiredMethod = settings.DeploymentMethod == DeploymentMethod.Hardlink && OperatingSystem.IsWindows()
                ? "Hardlink"
                : "Copy";

            var keptEntries = new ConcurrentBag<DeploymentManifestEntry>();
            var toDeploy = new List<(string RelPath, ModEntry Mod, string SourceFile, long Length, long LastWriteTicks, bool PreviouslyTracked)>();

            foreach (var (relPath, info) in winners)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var targetPath = ToTargetPath(settings.GameDataPath, relPath);

                if (prevByRel.TryGetValue(relPath, out var prev) &&
                    prev.SourceFile.Equals(info.SourceFile, StringComparison.OrdinalIgnoreCase) &&
                    prev.Method.Equals(desiredMethod, StringComparison.OrdinalIgnoreCase) &&
                    prev.SourceLength == info.Length &&
                    prev.SourceLastWriteUtcTicks == info.LastWriteTicks &&
                    info.LastWriteTicks != 0 &&
                    File.Exists(targetPath))
                {
                    keptEntries.Add(prev);
                }
                else
                {
                    toDeploy.Add((relPath, info.Mod, info.SourceFile, info.Length, info.LastWriteTicks, prev != null));
                }
            }

            // 4. Remove obsolete deployed files in parallel
            if (toRemove.Count > 0)
            {
                progress?.Report(new DeploymentProgress("Removing obsolete files", 0, toRemove.Count));
                var dirsToCheck = new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
                int delDone = 0;

                Parallel.ForEach(toRemove, parallelOpts, entry =>
                {
                    var targetPath = ToTargetPath(settings.GameDataPath, entry.RelativePath);
                    if (File.Exists(targetPath))
                    {
                        File.Delete(targetPath);
                        Interlocked.Increment(ref removed);
                    }

                    var backupPath = targetPath + ".skylight_backup";
                    if (File.Exists(backupPath) && !File.Exists(targetPath))
                        File.Move(backupPath, targetPath);

                    CollectAncestorDirs(settings.GameDataPath, targetPath, dirsToCheck);

                    int cur = Interlocked.Increment(ref delDone);
                    if (cur % 100 == 0 || cur == toRemove.Count)
                        progress?.Report(new DeploymentProgress("Removing obsolete files", cur, toRemove.Count, entry.RelativePath));
                });

                PruneEmptyDirectories(dirsToCheck.Keys);
            }

            // 5. Remove any stale files belonging to disabled mods
            CleanupDisabledModLeftovers(settings, disabledMods, winners.Keys, warnBag, parallelOpts);

            // 6. Pre-create unique target directories once, then deploy changed/new files in parallel
            if (toDeploy.Count > 0)
            {
                var uniqueDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var item in toDeploy)
                {
                    var dir = Path.GetDirectoryName(ToTargetPath(settings.GameDataPath, item.RelPath));
                    if (!string.IsNullOrWhiteSpace(dir))
                        uniqueDirs.Add(dir);
                }

                foreach (var dir in uniqueDirs)
                    Directory.CreateDirectory(dir);

                int deployedSoFar = 0;
                int hardlinked = 0;
                int copied = 0;
                int totalDeploy = toDeploy.Count;

                Parallel.ForEach(toDeploy, parallelOpts, item =>
                {
                    var targetPath = ToTargetPath(settings.GameDataPath, item.RelPath);

                    if (File.Exists(targetPath))
                    {
                        if (item.PreviouslyTracked)
                        {
                            File.Delete(targetPath);
                        }
                        else
                        {
                            var backupPath = targetPath + ".skylight_backup";
                            if (!File.Exists(backupPath))
                                File.Move(targetPath, backupPath);
                            else
                                File.Delete(targetPath);
                            warnBag.Add($"Existing file backed up before override: {item.RelPath}");
                        }
                    }

                    string usedMethod = "Copy";
                    if (settings.DeploymentMethod == DeploymentMethod.Hardlink && OperatingSystem.IsWindows())
                    {
                        if (CreateHardLinkW(targetPath, item.SourceFile, IntPtr.Zero))
                        {
                            usedMethod = "Hardlink";
                            Interlocked.Increment(ref hardlinked);
                        }
                        else
                        {
                            File.Copy(item.SourceFile, targetPath, overwrite: true);
                            Interlocked.Increment(ref copied);
                            warnBag.Add($"Hardlink failed for '{item.RelPath}' (cross-volume or permissions); copied instead.");
                        }
                    }
                    else
                    {
                        File.Copy(item.SourceFile, targetPath, overwrite: true);
                        Interlocked.Increment(ref copied);
                    }

                    keptEntries.Add(new DeploymentManifestEntry
                    {
                        RelativePath = item.RelPath,
                        ModId = item.Mod.Id,
                        SourceFile = item.SourceFile,
                        Method = usedMethod,
                        SourceLength = item.Length,
                        SourceLastWriteUtcTicks = item.LastWriteTicks
                    });

                    int cur = Interlocked.Increment(ref deployedSoFar);
                    if (cur % 50 == 0 || cur == totalDeploy)
                        progress?.Report(new DeploymentProgress("Deploying", cur, totalDeploy, item.RelPath));
                });

                result.HardlinkedCount = hardlinked;
                result.CopiedCount = copied;
                result.DeployedFiles = deployedSoFar;
            }

            var newManifest = new DeploymentManifest
            {
                DeployedAtUtc = DateTimeOffset.UtcNow,
                Signature = ComputeDeploymentSignature(settings, allMods, plugins),
                Files = keptEntries.OrderBy(e => e.RelativePath, StringComparer.OrdinalIgnoreCase).ToList()
            };

            return (newManifest, warnBag.ToList(), removed, winners.Count - toDeploy.Count);
        }, cancellationToken).ConfigureAwait(false);

        result.PurgedPreviousFiles = removedCount;
        result.UnchangedFiles = unchangedCount;
        result.Warnings.AddRange(warnings);

        var manifestPath = Path.Combine(settings.GameDataPath, ManifestFileName);
        var json = JsonSerializer.Serialize(manifest, JsonOptions);
        await File.WriteAllTextAsync(manifestPath, json, cancellationToken).ConfigureAwait(false);
        CacheManifest(manifestPath, manifest);

        result.PluginsWritten = await WriteLoadOrderFilesAsync(settings, plugins, cancellationToken).ConfigureAwait(false);
        sw.Stop();
        result.ElapsedMilliseconds = sw.ElapsedMilliseconds;
        return result;
    }

    public async Task<int> PurgeAsync(
        AppSettings settings,
        CancellationToken cancellationToken = default,
        IProgress<DeploymentProgress>? progress = null)
    {
        if (string.IsNullOrWhiteSpace(settings.GameDataPath) || !Directory.Exists(settings.GameDataPath))
            return 0;

        var manifestPath = Path.Combine(settings.GameDataPath, ManifestFileName);
        if (!File.Exists(manifestPath))
            return 0;

        DeploymentManifest? manifest;
        try
        {
            var raw = await File.ReadAllTextAsync(manifestPath, cancellationToken).ConfigureAwait(false);
            manifest = JsonSerializer.Deserialize<DeploymentManifest>(raw);
        }
        catch
        {
            return 0;
        }

        return await Task.Run(() =>
        {
            int removed = 0;
            int done = 0;
            var dirsToCheck = new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
            var files = manifest?.Files ?? new List<DeploymentManifestEntry>();
            int total = files.Count;

            var parallelOpts = new ParallelOptions
            {
                MaxDegreeOfParallelism = IoParallelism,
                CancellationToken = cancellationToken
            };

            Parallel.ForEach(files, parallelOpts, entry =>
            {
                var targetPath = ToTargetPath(settings.GameDataPath, entry.RelativePath);
                if (File.Exists(targetPath))
                {
                    File.Delete(targetPath);
                    Interlocked.Increment(ref removed);
                }

                var backupPath = targetPath + ".skylight_backup";
                if (File.Exists(backupPath) && !File.Exists(targetPath))
                    File.Move(backupPath, targetPath);

                CollectAncestorDirs(settings.GameDataPath, targetPath, dirsToCheck);

                int cur = Interlocked.Increment(ref done);
                if (cur % 100 == 0 || cur == total)
                    progress?.Report(new DeploymentProgress("Purging", cur, total, entry.RelativePath));
            });

            PruneEmptyDirectories(dirsToCheck.Keys);

            if (File.Exists(manifestPath))
                File.Delete(manifestPath);
            InvalidateManifestCache(manifestPath);

            return removed;
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<int> WriteLoadOrderFilesAsync(
        AppSettings settings,
        IEnumerable<PluginEntry> plugins,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(settings.AppDataLocalPath))
            return 0;

        Directory.CreateDirectory(settings.AppDataLocalPath);
        var ordered = plugins.OrderBy(p => p.LoadOrder).ToList();

        var pluginsLines = new List<string> { "# Generated by Skylight Mod Manager" };
        var loadOrderLines = new List<string> { "# Generated by Skylight Mod Manager" };

        foreach (var plugin in ordered)
        {
            loadOrderLines.Add(plugin.FileName);
            if (!ImplicitBasePlugins.Contains(plugin.FileName))
                pluginsLines.Add(plugin.Enabled ? "*" + plugin.FileName : plugin.FileName);
        }

        await File.WriteAllLinesAsync(Path.Combine(settings.AppDataLocalPath, "plugins.txt"), pluginsLines, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
        await File.WriteAllLinesAsync(Path.Combine(settings.AppDataLocalPath, "loadorder.txt"), loadOrderLines, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
        return ordered.Count;
    }

    public static string ComputeDeploymentSignature(
        AppSettings settings,
        IEnumerable<ModEntry> mods,
        IEnumerable<PluginEntry> plugins)
    {
        var sb = new StringBuilder();
        sb.Append(settings.DeploymentMethod).Append('|');
        foreach (var m in mods.Where(m => m.Enabled).OrderBy(m => m.Priority))
            sb.Append(m.Id).Append(':').Append(m.Priority).Append(':').Append(m.SourcePath).Append(';');
        sb.Append('|');
        foreach (var p in plugins.OrderBy(p => p.LoadOrder))
            sb.Append(p.FileName).Append('=').Append(p.Enabled ? '1' : '0').Append(';');
        return sb.ToString();
    }

    public static bool HasPendingDeploymentChanges(
        AppSettings settings,
        IEnumerable<ModEntry> mods,
        IEnumerable<PluginEntry> plugins)
    {
        var modList = mods.ToList();
        var enabledMods = modList.Where(m => m.Enabled).ToList();
        var manifest = ReadCurrentManifest(settings);

        if (manifest == null)
            return enabledMods.Count > 0;

        if (!string.IsNullOrWhiteSpace(settings.GameDataPath) &&
            File.Exists(Path.Combine(settings.GameDataPath, VortexManifestFileName)))
        {
            return true;
        }

        if (string.IsNullOrEmpty(manifest.Signature))
            return false;

        var currentSig = ComputeDeploymentSignature(settings, modList, plugins);
        return !string.Equals(manifest.Signature, currentSig, StringComparison.Ordinal);
    }

    private static readonly ConcurrentDictionary<string, (long LastWriteTicks, long Length, DeploymentManifest Manifest)> ManifestCache =
        new(StringComparer.OrdinalIgnoreCase);

    private static void CacheManifest(string manifestPath, DeploymentManifest manifest)
    {
        try
        {
            var fi = new FileInfo(manifestPath);
            if (fi.Exists)
                ManifestCache[manifestPath] = (fi.LastWriteTimeUtc.Ticks, fi.Length, manifest);
        }
        catch
        {
            InvalidateManifestCache(manifestPath);
        }
    }

    private static void InvalidateManifestCache(string manifestPath) =>
        ManifestCache.TryRemove(manifestPath, out _);

    public static DeploymentManifest? ReadCurrentManifest(AppSettings settings)
    {
        if (string.IsNullOrWhiteSpace(settings.GameDataPath))
            return null;

        var manifestPath = Path.Combine(settings.GameDataPath, ManifestFileName);
        try
        {
            var fi = new FileInfo(manifestPath);
            if (!fi.Exists)
            {
                InvalidateManifestCache(manifestPath);
                return null;
            }

            long ticks = fi.LastWriteTimeUtc.Ticks;
            long len = fi.Length;
            if (ManifestCache.TryGetValue(manifestPath, out var cached) &&
                cached.LastWriteTicks == ticks &&
                cached.Length == len)
            {
                return cached.Manifest;
            }

            var manifest = JsonSerializer.Deserialize<DeploymentManifest>(File.ReadAllText(manifestPath));
            if (manifest != null)
                ManifestCache[manifestPath] = (ticks, len, manifest);
            return manifest;
        }
        catch
        {
            return null;
        }
    }

    private static int PurgeVortexDeploymentIfPresent(
        AppSettings settings,
        ConcurrentBag<string> warnings,
        ParallelOptions parallelOpts)
    {
        var vortexManifestPath = Path.Combine(settings.GameDataPath, VortexManifestFileName);
        if (!File.Exists(vortexManifestPath))
            return 0;

        int removed = 0;
        var dirsToCheck = new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);

        try
        {
            var relPaths = new List<string>();
            using (var doc = JsonDocument.Parse(File.ReadAllText(vortexManifestPath)))
            {
                if (doc.RootElement.TryGetProperty("files", out var filesEl) && filesEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in filesEl.EnumerateArray())
                    {
                        var rel = item.TryGetProperty("relPath", out var rp) ? rp.GetString() : null;
                        if (!string.IsNullOrWhiteSpace(rel))
                            relPaths.Add(rel);
                    }
                }
            }

            Parallel.ForEach(relPaths, parallelOpts, rel =>
            {
                var targetPath = ToTargetPath(settings.GameDataPath, rel);
                if (File.Exists(targetPath))
                {
                    File.Delete(targetPath);
                    Interlocked.Increment(ref removed);
                }

                var skylightBackup = targetPath + ".skylight_backup";
                if (File.Exists(skylightBackup))
                    File.Delete(skylightBackup);

                CollectAncestorDirs(settings.GameDataPath, targetPath, dirsToCheck);
            });

            PruneEmptyDirectories(dirsToCheck.Keys);

            var backupDir = !string.IsNullOrWhiteSpace(settings.SkylightLogsPath)
                ? Path.Combine(Path.GetDirectoryName(settings.SkylightLogsPath) ?? settings.SkylightLogsPath, "backups")
                : Path.Combine(PathDetector.DefaultWorkspaceRoot, "backups");
            Directory.CreateDirectory(backupDir);
            var archivedManifest = Path.Combine(backupDir, $"vortex.deployment.{DateTimeOffset.UtcNow:yyyyMMddHHmmss}.json");
            File.Move(vortexManifestPath, archivedManifest, overwrite: true);

            warnings.Add($"Migrated and cleared {removed} previously Vortex-deployed file(s) from Data.");
        }
        catch (Exception ex)
        {
            warnings.Add($"Could not purge legacy vortex.deployment.json: {ex.Message}");
        }

        return removed;
    }

    private static void CleanupDisabledModLeftovers(
        AppSettings settings,
        List<ModEntry> disabledMods,
        IEnumerable<string> enabledRelativePaths,
        ConcurrentBag<string> warnings,
        ParallelOptions parallelOpts)
    {
        if (disabledMods.Count == 0)
            return;

        var enabledSet = new HashSet<string>(enabledRelativePaths, StringComparer.OrdinalIgnoreCase);
        var dirsToCheck = new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);

        Parallel.ForEach(disabledMods, parallelOpts, mod =>
        {
            foreach (var (relPath, modFile) in ConflictAnalyzer.EnumerateModFiles(mod.SourcePath))
            {
                if (enabledSet.Contains(relPath))
                    continue;

                var targetPath = ToTargetPath(settings.GameDataPath, relPath);
                if (File.Exists(targetPath) && FilesHaveSameContent(targetPath, modFile))
                {
                    File.Delete(targetPath);
                    warnings.Add($"Removed leftover file from disabled mod '{mod.Name}': {relPath}");
                    CollectAncestorDirs(settings.GameDataPath, targetPath, dirsToCheck);
                }

                var backupPath = targetPath + ".skylight_backup";
                if (File.Exists(backupPath) && FilesHaveSameContent(backupPath, modFile))
                    File.Delete(backupPath);
            }
        });

        PruneEmptyDirectories(dirsToCheck.Keys);
    }

    private static string ToTargetPath(string gameDataPath, string relPath) =>
        Path.Combine(gameDataPath, relPath.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar));

    private static void CollectAncestorDirs(string rootDir, string filePath, ConcurrentDictionary<string, byte> dirs)
    {
        var dir = Path.GetDirectoryName(filePath);
        while (!string.IsNullOrWhiteSpace(dir) &&
               !dir.Equals(rootDir, StringComparison.OrdinalIgnoreCase) &&
               dir.StartsWith(rootDir, StringComparison.OrdinalIgnoreCase))
        {
            dirs.TryAdd(dir, 0);
            dir = Path.GetDirectoryName(dir);
        }
    }

    private static void PruneEmptyDirectories(IEnumerable<string> dirs)
    {
        foreach (var dir in dirs.OrderByDescending(d => d.Length))
        {
            if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
                Directory.Delete(dir);
        }
    }

    private static bool FilesHaveSameContent(string pathA, string pathB)
    {
        try
        {
            var infoA = new FileInfo(pathA);
            var infoB = new FileInfo(pathB);
            if (infoA.Length != infoB.Length)
                return false;

            const int bufSize = 65536;
            using var fsA = File.OpenRead(pathA);
            using var fsB = File.OpenRead(pathB);
            var bufA = new byte[bufSize];
            var bufB = new byte[bufSize];
            while (true)
            {
                int readA = fsA.Read(bufA, 0, bufSize);
                int readB = fsB.Read(bufB, 0, bufSize);
                if (readA != readB)
                    return false;
                if (readA == 0)
                    return true;
                if (!bufA.AsSpan(0, readA).SequenceEqual(bufB.AsSpan(0, readB)))
                    return false;
            }
        }
        catch
        {
            return false;
        }
    }
}
