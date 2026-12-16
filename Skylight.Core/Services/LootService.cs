using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Skylight.Core.Models;

namespace Skylight.Core.Services;

public sealed record PluginSlotSummary(
    int RegularActiveCount,
    int LightActiveCount,
    int TotalActiveCount,
    int MissingMastersPluginsCount,
    bool IsOverRegularSlotLimit,
    bool IsOverLightSlotLimit,
    Dictionary<string, string> SlotLabels);

public sealed class LootService
{
    private static readonly string[] CanonicalBaseOrder =
    {
        "Skyrim.esm",
        "Update.esm",
        "Dawnguard.esm",
        "HearthFires.esm",
        "Dragonborn.esm"
    };

    private static readonly HashSet<string> PluginExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".esm", ".esp", ".esl"
    };

    public Task<List<PluginEntry>> DiscoverPluginsAsync(
        AppSettings settings,
        IEnumerable<ModEntry> mods,
        IEnumerable<PluginLoadEntry>? savedOrder = null,
        CancellationToken cancellationToken = default)
    {
        var modSnapshot = mods.ToList();
        var orderSnapshot = savedOrder?.ToList();
        return Task.Run(() => DiscoverPlugins(settings, modSnapshot, orderSnapshot), cancellationToken);
    }

    public Task<LootSortResult> SortPluginsAsync(
        IReadOnlyList<PluginEntry> plugins,
        IEnumerable<LootRule>? customRules = null,
        string? masterlistPath = null,
        CancellationToken cancellationToken = default)
    {
        var rulesSnapshot = customRules?.ToList();
        return Task.Run(() => SortPlugins(plugins, rulesSnapshot, masterlistPath), cancellationToken);
    }

    public List<PluginEntry> DiscoverPlugins(
        AppSettings settings,
        IEnumerable<ModEntry> mods,
        IEnumerable<PluginLoadEntry>? savedOrder = null)
    {
        var discovered = new Dictionary<string, PluginEntry>(StringComparer.OrdinalIgnoreCase);

        // 1. Collect candidate plugin files (Data\ unmanaged + enabled mods in ascending priority)
        var manifest = DeploymentService.ReadCurrentManifest(settings);
        var deployedSet = new HashSet<string>(
            manifest?.Files.Select(f => Path.GetFileName(f.RelativePath)) ?? Array.Empty<string>(),
            StringComparer.OrdinalIgnoreCase);

        var candidates = new List<(string FilePath, string? ModId, string ModName)>();

        if (!string.IsNullOrWhiteSpace(settings.GameDataPath) && Directory.Exists(settings.GameDataPath))
        {
            foreach (var file in Directory.EnumerateFiles(settings.GameDataPath, "*.*", SearchOption.TopDirectoryOnly))
            {
                if (!PluginExtensions.Contains(Path.GetExtension(file)))
                    continue;

                var fileName = Path.GetFileName(file);
                if (deployedSet.Contains(fileName))
                    continue;

                candidates.Add((file, null, "Base / Unmanaged"));
            }
        }

        // Enabled mods in ascending priority so later entries override earlier ones consistently
        foreach (var mod in mods.Where(m => m.Enabled).OrderBy(m => m.Priority))
        {
            if (string.IsNullOrWhiteSpace(mod.SourcePath) || !Directory.Exists(mod.SourcePath))
                continue;

            foreach (var file in Directory.EnumerateFiles(mod.SourcePath, "*.*", SearchOption.TopDirectoryOnly))
            {
                if (!PluginExtensions.Contains(Path.GetExtension(file)))
                    continue;

                candidates.Add((file, mod.Id, mod.Name));
            }
        }

        // 2. Parse plugin headers in parallel, then apply in candidate order
        var parsedEntries = new PluginEntry[candidates.Count];
        Parallel.For(0, candidates.Count, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount * 2, 4, 16) }, i =>
        {
            var c = candidates[i];
            parsedEntries[i] = TesPluginParser.ParseFile(c.FilePath, c.ModId, c.ModName, enabled: true);
        });

        foreach (var parsed in parsedEntries)
            discovered[parsed.FileName] = parsed;

        // 3. Apply saved load order & enabled state (plus plugins.txt if no saved order)
        var orderLookup = new Dictionary<string, PluginLoadEntry>(StringComparer.OrdinalIgnoreCase);
        if (savedOrder != null)
        {
            foreach (var item in savedOrder)
                orderLookup[item.FileName] = item;
        }

        if (orderLookup.Count == 0)
        {
            foreach (var item in ReadExistingPluginsTxt(settings))
                orderLookup[item.FileName] = item;
        }

        foreach (var plugin in discovered.Values)
        {
            if (orderLookup.TryGetValue(plugin.FileName, out var saved))
            {
                plugin.Enabled = plugin.IsBaseGame || saved.Enabled;
                plugin.LoadOrder = saved.LoadOrder;
            }
            else
            {
                plugin.LoadOrder = int.MaxValue;
            }
        }

        var result = discovered.Values
            .OrderBy(p => GetBaseOrderRank(p.FileName))
            .ThenBy(p => p.LoadOrder)
            .ThenBy(p => GetTier(p))
            .ThenBy(p => p.FileName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        for (int i = 0; i < result.Count; i++)
            result[i].LoadOrder = i;

        PopulateMissingMasters(result);
        return result;
    }

    public LootSortResult SortPlugins(
        IReadOnlyList<PluginEntry> plugins,
        IEnumerable<LootRule>? customRules = null,
        string? masterlistPath = null)
    {
        var result = new LootSortResult();
        if (plugins.Count == 0)
            return result;

        var byName = plugins.ToDictionary(p => p.FileName, p => p, StringComparer.OrdinalIgnoreCase);
        var rules = new Dictionary<string, LootRule>(StringComparer.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(masterlistPath) && File.Exists(masterlistPath))
        {
            foreach (var r in ParseLootYamlRules(masterlistPath))
                MergeRule(rules, r);
        }

        if (customRules != null)
        {
            foreach (var r in customRules)
                MergeRule(rules, r);
        }

        // Adjacency list: edge A -> B means A must load BEFORE B
        var afterEdges = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var inDegree = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in plugins)
        {
            afterEdges[p.FileName] = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            inDegree[p.FileName] = 0;
        }

        void AddEdge(string before, string after, string? reason = null)
        {
            if (!byName.ContainsKey(before) || !byName.ContainsKey(after))
                return;
            if (before.Equals(after, StringComparison.OrdinalIgnoreCase))
                return;

            // Never invert master -> non-master order
            var beforeTier = GetTier(byName[before]);
            var afterTier = GetTier(byName[after]);
            if (beforeTier > afterTier)
                return;

            if (afterEdges[before].Add(after))
            {
                inDegree[after]++;
                if (!string.IsNullOrWhiteSpace(reason))
                    result.AppliedRules.Add(reason);
            }
        }

        // Canonical base ESM chain
        for (int i = 0; i < CanonicalBaseOrder.Length - 1; i++)
        {
            if (byName.ContainsKey(CanonicalBaseOrder[i]) && byName.ContainsKey(CanonicalBaseOrder[i + 1]))
                AddEdge(CanonicalBaseOrder[i], CanonicalBaseOrder[i + 1]);
        }

        // Master dependencies (MAST)
        foreach (var p in plugins)
        {
            foreach (var master in p.Masters)
            {
                if (byName.ContainsKey(master))
                    AddEdge(master, p.FileName, $"{p.FileName} requires master {master}");
                else
                    result.Warnings.Add($"Missing master '{master}' required by '{p.FileName}'.");
            }
        }

        // LOOT masterlist / custom rules
        foreach (var p in plugins)
        {
            if (!rules.TryGetValue(p.FileName, out var rule))
                continue;

            foreach (var afterTarget in rule.After)
                AddEdge(afterTarget, p.FileName, $"LOOT rule: {p.FileName} after {afterTarget}");

            foreach (var req in rule.Requirements)
            {
                if (p.Enabled && (!byName.TryGetValue(req, out var reqPlugin) || !reqPlugin.Enabled))
                    result.Warnings.Add($"LOOT requirement missing/disabled: '{p.FileName}' requires '{req}'.");
            }

            foreach (var inc in rule.Incompatibilities)
            {
                if (p.Enabled && byName.TryGetValue(inc, out var incPlugin) && incPlugin.Enabled)
                    result.Warnings.Add($"LOOT incompatibility: '{p.FileName}' is incompatible with '{inc}'.");
            }
        }

        // Priority-queue Kahn's topological sort using (BaseOrderRank, Tier, CurrentLoadOrder, FileName)
        var ready = new PriorityQueue<PluginEntry, (int BaseRank, int Tier, int OriginalOrder, string Name)>(
            Comparer<(int BaseRank, int Tier, int OriginalOrder, string Name)>.Create((a, b) =>
            {
                int cmp = a.BaseRank.CompareTo(b.BaseRank);
                if (cmp != 0) return cmp;
                cmp = a.Tier.CompareTo(b.Tier);
                if (cmp != 0) return cmp;
                cmp = a.OriginalOrder.CompareTo(b.OriginalOrder);
                if (cmp != 0) return cmp;
                return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            }));

        foreach (var p in plugins)
        {
            if (inDegree[p.FileName] == 0)
                ready.Enqueue(p, (GetBaseOrderRank(p.FileName), GetTier(p), p.LoadOrder, p.FileName));
        }

        var sorted = new List<PluginEntry>(plugins.Count);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        while (ready.Count > 0)
        {
            var current = ready.Dequeue();
            if (!visited.Add(current.FileName))
                continue;

            sorted.Add(CloneWithOrder(current, sorted.Count));
            foreach (var nextName in afterEdges[current.FileName])
            {
                inDegree[nextName]--;
                if (inDegree[nextName] == 0)
                {
                    var next = byName[nextName];
                    ready.Enqueue(next, (GetBaseOrderRank(next.FileName), GetTier(next), next.LoadOrder, next.FileName));
                }
            }
        }

        // Break any cycles deterministically
        if (sorted.Count < plugins.Count)
        {
            result.Warnings.Add("Circular LOOT/master dependency detected; remaining plugins sorted by tier and name.");
            var remaining = plugins
                .Where(p => !visited.Contains(p.FileName))
                .OrderBy(p => GetBaseOrderRank(p.FileName))
                .ThenBy(p => GetTier(p))
                .ThenBy(p => p.FileName, StringComparer.OrdinalIgnoreCase);

            foreach (var rem in remaining)
                sorted.Add(CloneWithOrder(rem, sorted.Count));
        }

        PopulateMissingMasters(sorted);
        result.SortedPlugins = sorted;
        return result;
    }

    public async Task<bool> LaunchExternalLootAsync(AppSettings settings, bool autoSort = false, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(settings.LootExecutablePath) || !File.Exists(settings.LootExecutablePath))
            return false;

        var args = "--game=\"Skyrim Special Edition\"";
        if (autoSort)
            args += " --auto-sort";

        var psi = new ProcessStartInfo
        {
            FileName = settings.LootExecutablePath,
            Arguments = args,
            UseShellExecute = true
        };

        using var process = Process.Start(psi);
        if (process == null)
            return false;

        if (autoSort)
            await process.WaitForExitAsync(cancellationToken);

        return true;
    }

    public static List<LootRule> ParseLootYamlRules(string yamlPath)
    {
        var rules = new List<LootRule>();
        if (!File.Exists(yamlPath))
            return rules;

        LootRule? current = null;
        string? currentSection = null;
        bool inPlugins = false;

        foreach (var rawLine in File.ReadLines(yamlPath))
        {
            var trimmed = rawLine.Trim();
            if (string.IsNullOrWhiteSpace(trimmed) || trimmed.StartsWith('#'))
                continue;

            int indent = rawLine.TakeWhile(c => c == ' ').Count();
            if (indent == 0)
            {
                inPlugins = trimmed.Equals("plugins:", StringComparison.OrdinalIgnoreCase);
                current = null;
                currentSection = null;
                continue;
            }

            if (!inPlugins)
                continue;

            if (trimmed.StartsWith("- name:", StringComparison.OrdinalIgnoreCase))
            {
                var name = UnquoteYaml(trimmed[7..]);
                if (!string.IsNullOrWhiteSpace(name))
                {
                    current = new LootRule { Plugin = name };
                    rules.Add(current);
                    currentSection = null;
                }
                continue;
            }

            if (current == null)
                continue;

            if (trimmed.Equals("after:", StringComparison.OrdinalIgnoreCase)) { currentSection = "after"; continue; }
            if (trimmed.Equals("req:", StringComparison.OrdinalIgnoreCase)) { currentSection = "req"; continue; }
            if (trimmed.Equals("inc:", StringComparison.OrdinalIgnoreCase)) { currentSection = "inc"; continue; }

            if (trimmed.StartsWith("group:", StringComparison.OrdinalIgnoreCase))
            {
                current.Group = UnquoteYaml(trimmed[6..]);
                currentSection = null;
                continue;
            }

            if (trimmed.StartsWith("- ") && currentSection != null)
            {
                var val = UnquoteYaml(trimmed[2..]);
                if (val.StartsWith("name:", StringComparison.OrdinalIgnoreCase))
                    val = UnquoteYaml(val[5..]);

                if (!string.IsNullOrWhiteSpace(val))
                {
                    switch (currentSection)
                    {
                        case "after": current.After.Add(val); break;
                        case "req": current.Requirements.Add(val); break;
                        case "inc": current.Incompatibilities.Add(val); break;
                    }
                }
            }
            else if (trimmed.Contains(':') && !trimmed.StartsWith("- "))
            {
                currentSection = null;
            }
        }

        return rules;
    }

    public static List<PluginLoadEntry> ReadExistingPluginsTxt(AppSettings settings)
    {
        var entries = new List<PluginLoadEntry>();
        if (string.IsNullOrWhiteSpace(settings.AppDataLocalPath))
            return entries;

        var loadOrderPath = Path.Combine(settings.AppDataLocalPath, "loadorder.txt");
        var pluginsPath = Path.Combine(settings.AppDataLocalPath, "plugins.txt");
        var enabledSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (File.Exists(pluginsPath))
        {
            int idx = 0;
            foreach (var line in File.ReadAllLines(pluginsPath))
            {
                var t = line.Trim();
                if (string.IsNullOrWhiteSpace(t) || t.StartsWith('#'))
                    continue;
                bool enabled = t.StartsWith('*');
                var name = enabled ? t[1..].Trim() : t;
                if (enabled)
                    enabledSet.Add(name);
                entries.Add(new PluginLoadEntry { FileName = name, Enabled = enabled, LoadOrder = idx++ });
            }
        }

        if (File.Exists(loadOrderPath))
        {
            var loEntries = new List<PluginLoadEntry>();
            int idx = 0;
            foreach (var line in File.ReadAllLines(loadOrderPath))
            {
                var t = line.Trim();
                if (string.IsNullOrWhiteSpace(t) || t.StartsWith('#'))
                    continue;
                loEntries.Add(new PluginLoadEntry
                {
                    FileName = t,
                    Enabled = enabledSet.Contains(t) || Array.Exists(CanonicalBaseOrder, b => b.Equals(t, StringComparison.OrdinalIgnoreCase)),
                    LoadOrder = idx++
                });
            }
            if (loEntries.Count > 0)
                return loEntries;
        }

        return entries;
    }

    private static void MergeRule(Dictionary<string, LootRule> map, LootRule incoming)
    {
        if (!map.TryGetValue(incoming.Plugin, out var existing))
        {
            existing = new LootRule { Plugin = incoming.Plugin };
            map[incoming.Plugin] = existing;
        }

        existing.After.AddRange(incoming.After);
        existing.Requirements.AddRange(incoming.Requirements);
        existing.Incompatibilities.AddRange(incoming.Incompatibilities);
        if (!string.IsNullOrWhiteSpace(incoming.Group))
            existing.Group = incoming.Group;
    }

    private static void PopulateMissingMasters(List<PluginEntry> plugins)
    {
        var present = new HashSet<string>(plugins.Where(p => p.Enabled).Select(p => p.FileName), StringComparer.OrdinalIgnoreCase);
        foreach (var p in plugins)
        {
            p.MissingMasters = p.Masters
                .Where(m => !present.Contains(m))
                .ToList();
        }
    }

    private static int GetBaseOrderRank(string fileName)
    {
        for (int i = 0; i < CanonicalBaseOrder.Length; i++)
        {
            if (CanonicalBaseOrder[i].Equals(fileName, StringComparison.OrdinalIgnoreCase))
                return i;
        }
        return fileName.StartsWith("cc", StringComparison.OrdinalIgnoreCase) ? 10 : 100;
    }

    private static int GetTier(PluginEntry p)
    {
        if (p.IsMaster && !p.IsLight) return 0; // ESM
        if (p.IsMaster && p.IsLight) return 1;  // ESM+ESL
        if (p.IsLight) return 2;                // ESL
        return 3;                               // ESP
    }

    private static PluginEntry CloneWithOrder(PluginEntry src, int order) => new()
    {
        FileName = src.FileName,
        ModId = src.ModId,
        ModName = src.ModName,
        Enabled = src.Enabled,
        LoadOrder = order,
        IsMaster = src.IsMaster,
        IsLight = src.IsLight,
        IsBaseGame = src.IsBaseGame,
        Author = src.Author,
        Description = src.Description,
        Masters = new List<string>(src.Masters),
        MissingMasters = new List<string>(src.MissingMasters)
    };

    private static string UnquoteYaml(string raw)
    {
        var t = raw.Trim();
        if (t.Length >= 2 && ((t[0] == '\'' && t[^1] == '\'') || (t[0] == '"' && t[^1] == '"')))
            return t[1..^1];
        return t;
    }

    /// <summary>
    /// Computes authentic Skyrim SE plugin form-ID slots: regular ESM/ESP plugins occupy 00..FD (254 slots),
    /// while ESL-flagged plugins share the FE table (FE 000..FE FFF, 4096 slots).
    /// </summary>
    public static PluginSlotSummary ComputePluginSlots(IEnumerable<PluginEntry> plugins)
    {
        var ordered = plugins.OrderBy(p => p.LoadOrder).ToList();
        var labels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        int regularIdx = 0;
        int lightIdx = 0;
        int missingMastersCount = 0;

        foreach (var p in ordered)
        {
            if (p.Enabled && p.MissingMasters.Count > 0)
                missingMastersCount++;

            if (!p.Enabled)
            {
                labels[p.FileName] = "-";
                continue;
            }

            if (p.IsLight)
            {
                labels[p.FileName] = lightIdx < 4096 ? $"FE {lightIdx:X3}" : "OVER!";
                lightIdx++;
            }
            else
            {
                labels[p.FileName] = regularIdx < 254 ? $"{regularIdx:X2}" : "OVER!";
                regularIdx++;
            }
        }

        return new PluginSlotSummary(
            RegularActiveCount: regularIdx,
            LightActiveCount: lightIdx,
            TotalActiveCount: regularIdx + lightIdx,
            MissingMastersPluginsCount: missingMastersCount,
            IsOverRegularSlotLimit: regularIdx > 254,
            IsOverLightSlotLimit: lightIdx > 4096,
            SlotLabels: labels);
    }
}
