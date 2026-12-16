using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Skylight.Core.Models;

namespace Skylight.Core.Services;

public static class ConflictAnalyzer
{
    private static readonly string[] IgnoredTopFolders = { "fomod", "__macosx" };
    private static readonly HashSet<string> IgnoredFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "meta.ini",
        "skylight.deployment.json",
        "vortex.deployment.json"
    };

    public static bool ShouldDeployRelativePath(string relativePath)
    {
        var normalized = relativePath.Replace('\\', '/').TrimStart('/');
        if (string.IsNullOrWhiteSpace(normalized))
            return false;

        var fileName = Path.GetFileName(normalized);
        if (IgnoredFiles.Contains(fileName))
            return false;

        foreach (var prefix in IgnoredTopFolders)
        {
            if (normalized.Equals(prefix, StringComparison.OrdinalIgnoreCase) ||
                normalized.StartsWith(prefix + "/", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    public static IEnumerable<(string RelativePath, string FullPath)> EnumerateModFiles(string modSourcePath)
    {
        foreach (var (rel, info) in EnumerateModFileInfos(modSourcePath))
            yield return (rel, info.FullName);
    }

    private static IEnumerable<(string RelativePath, FileInfo Info)> EnumerateModFileInfos(string modSourcePath)
    {
        if (string.IsNullOrWhiteSpace(modSourcePath) || !Directory.Exists(modSourcePath))
            yield break;

        var rootDir = new DirectoryInfo(modSourcePath);
        foreach (var info in rootDir.EnumerateFiles("*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(modSourcePath, info.FullName).Replace('\\', '/');
            if (ShouldDeployRelativePath(rel))
                yield return (rel, info);
        }
    }

    private static readonly ConcurrentDictionary<string, List<string>> ModFilesCache = new(StringComparer.OrdinalIgnoreCase);

    public static void InvalidateModCache(string? sourcePath = null)
    {
        if (string.IsNullOrWhiteSpace(sourcePath))
            ModFilesCache.Clear();
        else
            ModFilesCache.TryRemove(sourcePath, out _);
    }

    public static Task<OverrideGraph> AnalyzeAsync(
        IEnumerable<ModEntry> mods,
        bool includeDisabledNodes = false,
        CancellationToken cancellationToken = default,
        bool useCache = false)
    {
        var snapshot = mods.ToList();
        return Task.Run(() => Analyze(snapshot, includeDisabledNodes, useCache), cancellationToken);
    }

    public static Task RefreshModStatsAsync(IEnumerable<ModEntry> mods, CancellationToken cancellationToken = default)
    {
        var snapshot = mods.ToList();
        return Task.Run(() =>
        {
            var opts = new ParallelOptions
            {
                MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount * 2, 4, 16),
                CancellationToken = cancellationToken
            };
            Parallel.ForEach(snapshot, opts, RefreshModStats);
        }, cancellationToken);
    }

    public static OverrideGraph Analyze(IEnumerable<ModEntry> mods, bool includeDisabledNodes = false, bool useCache = false)
    {
        var allMods = mods.OrderBy(m => m.Priority).ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToList();
        var enabledMods = allMods.Where(m => m.Enabled).ToList();

        // Enumerate each enabled mod's files in parallel, then merge in priority order
        var enumeratedPerMod = new List<string>[enabledMods.Count];
        Parallel.For(0, enabledMods.Count, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount * 2, 4, 16) }, i =>
        {
            var src = enabledMods[i].SourcePath;
            if (useCache && !string.IsNullOrWhiteSpace(src) && ModFilesCache.TryGetValue(src, out var cached))
            {
                enumeratedPerMod[i] = cached;
                return;
            }

            var list = new List<string>();
            foreach (var (relPath, _) in EnumerateModFiles(src))
                list.Add(relPath);
            if (!string.IsNullOrWhiteSpace(src))
                ModFilesCache[src] = list;
            enumeratedPerMod[i] = list;
        });

        // relativePath -> ordered list of mods touching it (ascending priority, last wins)
        var ownership = new Dictionary<string, List<ModEntry>>(StringComparer.OrdinalIgnoreCase);
        var fileCountByMod = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < enabledMods.Count; i++)
        {
            var mod = enabledMods[i];
            var relPaths = enumeratedPerMod[i];
            fileCountByMod[mod.Id] = relPaths.Count;

            foreach (var relPath in relPaths)
            {
                if (!ownership.TryGetValue(relPath, out var list))
                {
                    list = new List<ModEntry>();
                    ownership[relPath] = list;
                }
                list.Add(mod);
            }
        }

        var conflicts = new List<FileConflict>();
        var edgeFiles = new Dictionary<(string WinnerId, string LoserId), (ModEntry Winner, ModEntry Loser, List<string> Files)>();
        var winningFilesByMod = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var overriddenFilesByMod = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var kvp in ownership)
        {
            if (kvp.Value.Count < 2)
                continue;

            var ordered = kvp.Value;
            var winner = ordered[^1];
            var losers = ordered.Take(ordered.Count - 1).ToList();

            conflicts.Add(new FileConflict
            {
                RelativePath = kvp.Key,
                WinnerModId = winner.Id,
                WinnerModName = winner.Name,
                LoserModIds = losers.Select(l => l.Id).ToList(),
                LoserModNames = losers.Select(l => l.Name).ToList(),
                AllModIdsInOrder = ordered.Select(m => m.Id).ToList()
            });

            winningFilesByMod[winner.Id] = winningFilesByMod.GetValueOrDefault(winner.Id) + 1;

            foreach (var loser in losers)
            {
                overriddenFilesByMod[loser.Id] = overriddenFilesByMod.GetValueOrDefault(loser.Id) + 1;

                var edgeKey = (winner.Id, loser.Id);
                if (!edgeFiles.TryGetValue(edgeKey, out var entry))
                {
                    entry = (winner, loser, new List<string>());
                    edgeFiles[edgeKey] = entry;
                }
                entry.Files.Add(kvp.Key);
            }
        }

        var edges = edgeFiles.Values
            .Select(e => new OverrideEdge
            {
                WinnerModId = e.Winner.Id,
                WinnerModName = e.Winner.Name,
                LoserModId = e.Loser.Id,
                LoserModName = e.Loser.Name,
                ConflictingFiles = e.Files.OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList()
            })
            .OrderByDescending(e => e.FileCount)
            .ThenBy(e => e.WinnerModName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var winsAgainstCount = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var losesToCount = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var edge in edges)
        {
            winsAgainstCount[edge.WinnerModId] = winsAgainstCount.GetValueOrDefault(edge.WinnerModId) + 1;
            losesToCount[edge.LoserModId] = losesToCount.GetValueOrDefault(edge.LoserModId) + 1;
        }

        var nodeSource = includeDisabledNodes ? allMods : enabledMods;
        var nodes = nodeSource.Select(m => new OverrideNode
        {
            ModId = m.Id,
            ModName = m.Name,
            Priority = m.Priority,
            Enabled = m.Enabled,
            Category = m.Category,
            TotalFiles = fileCountByMod.GetValueOrDefault(m.Id, m.FileCount),
            WinningFileCount = winningFilesByMod.GetValueOrDefault(m.Id),
            OverriddenFileCount = overriddenFilesByMod.GetValueOrDefault(m.Id),
            WinsAgainstCount = winsAgainstCount.GetValueOrDefault(m.Id),
            LosesToCount = losesToCount.GetValueOrDefault(m.Id)
        }).ToList();

        return new OverrideGraph
        {
            Nodes = nodes,
            Edges = edges,
            Conflicts = conflicts.OrderBy(c => c.RelativePath, StringComparer.OrdinalIgnoreCase).ToList()
        };
    }

    public static FileConflict? GetFileWinner(IEnumerable<ModEntry> mods, string relativePath)
    {
        var target = relativePath.Replace('\\', '/').TrimStart('/');
        var matchingMods = mods
            .Where(m => m.Enabled && !string.IsNullOrWhiteSpace(m.SourcePath) && Directory.Exists(m.SourcePath))
            .OrderBy(m => m.Priority)
            .Where(m => File.Exists(Path.Combine(m.SourcePath, target.Replace('/', Path.DirectorySeparatorChar))))
            .ToList();

        if (matchingMods.Count == 0)
            return null;

        var winner = matchingMods[^1];
        var losers = matchingMods.Take(matchingMods.Count - 1).ToList();

        return new FileConflict
        {
            RelativePath = target,
            WinnerModId = winner.Id,
            WinnerModName = winner.Name,
            LoserModIds = losers.Select(l => l.Id).ToList(),
            LoserModNames = losers.Select(l => l.Name).ToList(),
            AllModIdsInOrder = matchingMods.Select(m => m.Id).ToList()
        };
    }

    public static void RefreshModStats(ModEntry mod)
    {
        if (string.IsNullOrWhiteSpace(mod.SourcePath) || !Directory.Exists(mod.SourcePath))
        {
            mod.FileCount = 0;
            mod.TotalBytes = 0;
            mod.Plugins.Clear();
            return;
        }

        int count = 0;
        long bytes = 0;
        var plugins = new List<string>();
        var relPaths = new List<string>();

        foreach (var (rel, info) in EnumerateModFileInfos(mod.SourcePath))
        {
            count++;
            relPaths.Add(rel);
            try
            {
                bytes += info.Length;
            }
            catch
            {
                // Ignore transient file access
            }

            if (!rel.Contains('/'))
            {
                var ext = Path.GetExtension(rel);
                if (ext.Equals(".esm", StringComparison.OrdinalIgnoreCase) ||
                    ext.Equals(".esp", StringComparison.OrdinalIgnoreCase) ||
                    ext.Equals(".esl", StringComparison.OrdinalIgnoreCase))
                {
                    plugins.Add(Path.GetFileName(rel));
                }
            }
        }

        mod.FileCount = count;
        mod.TotalBytes = bytes;
        mod.Plugins = plugins.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
        if (!string.IsNullOrWhiteSpace(mod.SourcePath))
            ModFilesCache[mod.SourcePath] = relPaths;
    }
}
