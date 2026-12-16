using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Skylight.Core.Models;

namespace Skylight.Core.Services;

public static class JsonProfileService
{
    public static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static async Task<SkylightWorkspaceState> LoadWorkspaceAsync(string? stateFilePath = null, CancellationToken cancellationToken = default)
    {
        var path = string.IsNullOrWhiteSpace(stateFilePath) ? PathDetector.DefaultStateFilePath : stateFilePath;
        if (!File.Exists(path))
        {
            return new SkylightWorkspaceState
            {
                Settings = PathDetector.CreateDefaultSettings()
            };
        }

        var json = await File.ReadAllTextAsync(path, cancellationToken);
        var state = JsonSerializer.Deserialize<SkylightWorkspaceState>(json, SerializerOptions)
            ?? new SkylightWorkspaceState();

        if (state.Settings == null)
        {
            state.Settings = PathDetector.CreateDefaultSettings();
        }
        else if (string.IsNullOrWhiteSpace(state.Settings.StagingPath) ||
                 string.IsNullOrWhiteSpace(state.Settings.DownloadsPath) ||
                 string.IsNullOrWhiteSpace(state.Settings.SkylightLogsPath) ||
                 string.IsNullOrWhiteSpace(state.Settings.AppDataLocalPath) ||
                 string.IsNullOrWhiteSpace(state.Settings.MyGamesPath) ||
                 string.IsNullOrWhiteSpace(state.Settings.ConfigHistoryPath))
        {
            // Only invoke PathDetector (which inspects Registry / drives) once when at least one path is missing.
            var defaults = PathDetector.CreateDefaultSettings();
            if (string.IsNullOrWhiteSpace(state.Settings.StagingPath))
                state.Settings.StagingPath = defaults.StagingPath;
            if (string.IsNullOrWhiteSpace(state.Settings.DownloadsPath))
                state.Settings.DownloadsPath = defaults.DownloadsPath;
            if (string.IsNullOrWhiteSpace(state.Settings.SkylightLogsPath))
                state.Settings.SkylightLogsPath = defaults.SkylightLogsPath;
            if (string.IsNullOrWhiteSpace(state.Settings.AppDataLocalPath))
                state.Settings.AppDataLocalPath = defaults.AppDataLocalPath;
            if (string.IsNullOrWhiteSpace(state.Settings.MyGamesPath))
                state.Settings.MyGamesPath = defaults.MyGamesPath;
            if (string.IsNullOrWhiteSpace(state.Settings.ConfigHistoryPath))
                state.Settings.ConfigHistoryPath = defaults.ConfigHistoryPath;
        }
        if (state.Settings.LaunchTargets == null || state.Settings.LaunchTargets.Count == 0)
            state.Settings.LaunchTargets = PathDetector.DetectDefaultLaunchTargets(state.Settings);
        state.Settings.Categories ??= PathDetector.CreateDefaultCategories();
        state.Settings.ModColumnWidths ??= new Dictionary<string, double>();
        state.Settings.HiddenModColumns ??= new List<string>();
        if (!state.Settings.ShowModCategories && !state.Settings.HiddenModColumns.Contains("cat", StringComparer.OrdinalIgnoreCase))
            state.Settings.HiddenModColumns.Add("cat");
        state.Profiles ??= new List<ModProfileSnapshot>();

        NormalizePriorities(state.Mods);
        EnsureDefaultProfile(state);
        return state;
    }

    public static async Task SaveWorkspaceAsync(SkylightWorkspaceState state, string? stateFilePath = null, CancellationToken cancellationToken = default)
    {
        var path = string.IsNullOrWhiteSpace(stateFilePath) ? PathDetector.DefaultStateFilePath : stateFilePath;
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        NormalizePriorities(state.Mods);
        SyncActiveProfileSnapshot(state);
        var json = JsonSerializer.Serialize(state, SerializerOptions);
        var tempPath = path + ".tmp";
        await File.WriteAllTextAsync(tempPath, json, cancellationToken);
        File.Move(tempPath, path, overwrite: true);
    }

    public static void EnsureDefaultProfile(SkylightWorkspaceState state)
    {
        state.Profiles ??= new List<ModProfileSnapshot>();
        if (string.IsNullOrWhiteSpace(state.ActiveProfileName))
            state.ActiveProfileName = "Default";

        var active = state.Profiles.FirstOrDefault(p => p.Name.Equals(state.ActiveProfileName, StringComparison.OrdinalIgnoreCase));
        if (active == null)
        {
            SyncActiveProfileSnapshot(state);
        }
        else if (!string.IsNullOrWhiteSpace(active.Theme))
        {
            state.Settings.Theme = active.Theme;
        }
    }

    public static ModProfileSnapshot SyncActiveProfileSnapshot(SkylightWorkspaceState state)
    {
        state.Profiles ??= new List<ModProfileSnapshot>();
        if (string.IsNullOrWhiteSpace(state.ActiveProfileName))
            state.ActiveProfileName = "Default";

        var snapshot = state.Profiles.FirstOrDefault(p => p.Name.Equals(state.ActiveProfileName, StringComparison.OrdinalIgnoreCase));
        if (snapshot == null)
        {
            snapshot = new ModProfileSnapshot
            {
                Name = state.ActiveProfileName,
                Theme = string.IsNullOrWhiteSpace(state.Settings.Theme) ? "Midnight" : state.Settings.Theme
            };
            state.Profiles.Add(snapshot);
        }

        snapshot.Theme = string.IsNullOrWhiteSpace(state.Settings.Theme) ? snapshot.Theme : state.Settings.Theme;
        snapshot.UpdatedAtUtc = DateTimeOffset.UtcNow;
        snapshot.ModStates = state.Mods
            .OrderBy(m => m.Priority)
            .Select(m => new ProfileModSnapshot
            {
                ModId = m.Id,
                Enabled = m.Enabled,
                Priority = m.Priority,
                Category = m.Category,
                ColorHex = m.ColorHex,
                Notes = m.Notes
            })
            .ToList();
        snapshot.PluginOrder = state.PluginOrder
            .OrderBy(p => p.LoadOrder)
            .Select(p => new PluginLoadEntry
            {
                FileName = p.FileName,
                Enabled = p.Enabled,
                LoadOrder = p.LoadOrder
            })
            .ToList();
        snapshot.LootCustomRules = state.LootCustomRules
            .Select(r => new LootRule
            {
                Plugin = r.Plugin,
                After = new List<string>(r.After),
                Requirements = new List<string>(r.Requirements),
                Incompatibilities = new List<string>(r.Incompatibilities),
                Group = r.Group
            })
            .ToList();

        return snapshot;
    }

    public static ModProfileSnapshot SwitchProfile(SkylightWorkspaceState state, string targetProfileName)
    {
        if (string.IsNullOrWhiteSpace(targetProfileName))
            throw new InvalidOperationException("Profile name cannot be empty.");

        EnsureDefaultProfile(state);
        if (!state.ActiveProfileName.Equals(targetProfileName, StringComparison.OrdinalIgnoreCase))
            SyncActiveProfileSnapshot(state);

        var target = state.Profiles.FirstOrDefault(p => p.Name.Equals(targetProfileName, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"Profile '{targetProfileName}' does not exist.");

        state.ActiveProfileName = target.Name;
        if (!string.IsNullOrWhiteSpace(target.Theme))
            state.Settings.Theme = target.Theme;

        var byId = target.ModStates.ToDictionary(s => s.ModId, StringComparer.OrdinalIgnoreCase);
        int nextTrailingPriority = target.ModStates.Count > 0 ? target.ModStates.Max(s => s.Priority) + 1 : 0;

        foreach (var mod in state.Mods.OrderBy(m => m.Priority))
        {
            if (byId.TryGetValue(mod.Id, out var snap))
            {
                mod.Enabled = snap.Enabled;
                mod.Priority = snap.Priority;
                if (!string.IsNullOrWhiteSpace(snap.Category))
                    mod.Category = snap.Category;
                mod.ColorHex = snap.ColorHex;
                mod.Notes = snap.Notes;
            }
            else
            {
                mod.Enabled = false;
                mod.Priority = nextTrailingPriority++;
            }
        }

        NormalizePriorities(state.Mods);

        state.PluginOrder = target.PluginOrder
            .OrderBy(p => p.LoadOrder)
            .Select(p => new PluginLoadEntry
            {
                FileName = p.FileName,
                Enabled = p.Enabled,
                LoadOrder = p.LoadOrder
            })
            .ToList();

        state.LootCustomRules = target.LootCustomRules
            .Select(r => new LootRule
            {
                Plugin = r.Plugin,
                After = new List<string>(r.After),
                Requirements = new List<string>(r.Requirements),
                Incompatibilities = new List<string>(r.Incompatibilities),
                Group = r.Group
            })
            .ToList();

        return target;
    }

    public static ModProfileSnapshot CreateProfile(
        SkylightWorkspaceState state,
        string profileName,
        string? themeId = null,
        bool copyCurrentSetup = true,
        bool switchTo = true)
    {
        var trimmed = profileName.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
            throw new InvalidOperationException("Profile name cannot be empty.");

        EnsureDefaultProfile(state);
        SyncActiveProfileSnapshot(state);

        if (state.Profiles.Any(p => p.Name.Equals(trimmed, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException($"A profile named '{trimmed}' already exists.");

        var resolvedTheme = string.IsNullOrWhiteSpace(themeId) ? state.Settings.Theme : themeId.Trim();
        var created = new ModProfileSnapshot
        {
            Name = trimmed,
            Theme = string.IsNullOrWhiteSpace(resolvedTheme) ? "Midnight" : resolvedTheme,
            UpdatedAtUtc = DateTimeOffset.UtcNow,
            ModStates = state.Mods
                .OrderBy(m => m.Priority)
                .Select(m => new ProfileModSnapshot
                {
                    ModId = m.Id,
                    Enabled = copyCurrentSetup && m.Enabled,
                    Priority = m.Priority,
                    Category = m.Category,
                    ColorHex = m.ColorHex,
                    Notes = m.Notes
                })
                .ToList(),
            PluginOrder = copyCurrentSetup
                ? state.PluginOrder.Select(p => new PluginLoadEntry { FileName = p.FileName, Enabled = p.Enabled, LoadOrder = p.LoadOrder }).ToList()
                : new List<PluginLoadEntry>(),
            LootCustomRules = copyCurrentSetup
                ? state.LootCustomRules.Select(r => new LootRule { Plugin = r.Plugin, After = new List<string>(r.After), Requirements = new List<string>(r.Requirements), Incompatibilities = new List<string>(r.Incompatibilities), Group = r.Group }).ToList()
                : new List<LootRule>()
        };

        state.Profiles.Add(created);
        if (switchTo)
            SwitchProfile(state, created.Name);

        return created;
    }

    public static void RenameProfile(SkylightWorkspaceState state, string currentName, string newName)
    {
        var trimmed = newName.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
            throw new InvalidOperationException("Profile name cannot be empty.");

        EnsureDefaultProfile(state);
        var target = state.Profiles.FirstOrDefault(p => p.Name.Equals(currentName, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"Profile '{currentName}' not found.");

        if (!currentName.Equals(trimmed, StringComparison.OrdinalIgnoreCase) &&
            state.Profiles.Any(p => p.Name.Equals(trimmed, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException($"A profile named '{trimmed}' already exists.");
        }

        bool wasActive = state.ActiveProfileName.Equals(target.Name, StringComparison.OrdinalIgnoreCase);
        target.Name = trimmed;
        target.UpdatedAtUtc = DateTimeOffset.UtcNow;
        if (wasActive)
            state.ActiveProfileName = trimmed;
    }

    public static void SetProfileTheme(SkylightWorkspaceState state, string profileName, string themeId)
    {
        EnsureDefaultProfile(state);
        var target = state.Profiles.FirstOrDefault(p => p.Name.Equals(profileName, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"Profile '{profileName}' not found.");

        target.Theme = themeId;
        target.UpdatedAtUtc = DateTimeOffset.UtcNow;
        if (state.ActiveProfileName.Equals(target.Name, StringComparison.OrdinalIgnoreCase))
            state.Settings.Theme = themeId;
    }

    public static string DeleteProfile(SkylightWorkspaceState state, string profileName)
    {
        EnsureDefaultProfile(state);
        if (state.Profiles.Count <= 1)
            throw new InvalidOperationException("Cannot delete the last remaining profile.");

        var target = state.Profiles.FirstOrDefault(p => p.Name.Equals(profileName, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"Profile '{profileName}' not found.");

        if (state.ActiveProfileName.Equals(target.Name, StringComparison.OrdinalIgnoreCase))
        {
            var fallback = state.Profiles.First(p => !p.Name.Equals(target.Name, StringComparison.OrdinalIgnoreCase));
            SwitchProfile(state, fallback.Name);
        }

        state.Profiles.RemoveAll(p => p.Name.Equals(profileName, StringComparison.OrdinalIgnoreCase));
        return state.ActiveProfileName;
    }

    public static string ExportProfileToJson(SkylightWorkspaceState state, IEnumerable<PluginEntry>? currentPlugins = null, string? profileName = null)
    {
        var plugins = currentPlugins != null
            ? currentPlugins.OrderBy(p => p.LoadOrder).Select(p => new PluginLoadEntry
            {
                FileName = p.FileName,
                Enabled = p.Enabled,
                LoadOrder = p.LoadOrder
            }).ToList()
            : state.PluginOrder;

        var doc = new ModProfileDocument
        {
            SchemaVersion = "skylight-profile-v1",
            ProfileName = string.IsNullOrWhiteSpace(profileName) ? state.ActiveProfileName : profileName!,
            ExportedAtUtc = DateTimeOffset.UtcNow,
            GameDomain = state.Settings.GameDomain,
            Mods = state.Mods.OrderBy(m => m.Priority).ToList(),
            Plugins = plugins,
            LootCustomRules = state.LootCustomRules
        };

        return JsonSerializer.Serialize(doc, SerializerOptions);
    }

    public static async Task ExportProfileToFileAsync(
        SkylightWorkspaceState state,
        string outputPath,
        IEnumerable<PluginEntry>? currentPlugins = null,
        string? profileName = null,
        CancellationToken cancellationToken = default)
    {
        var dir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        var json = ExportProfileToJson(state, currentPlugins, profileName);
        await File.WriteAllTextAsync(outputPath, json, cancellationToken);
    }

    public static ModProfileDocument ImportProfileFromJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new InvalidOperationException("JSON profile content is empty.");

        var doc = JsonSerializer.Deserialize<ModProfileDocument>(json, SerializerOptions)
            ?? throw new InvalidOperationException("Could not parse Skylight JSON profile.");

        return doc;
    }

    public static async Task<ModProfileDocument> ImportProfileFromFileAsync(string filePath, CancellationToken cancellationToken = default)
    {
        var json = await File.ReadAllTextAsync(filePath, cancellationToken);
        return ImportProfileFromJson(json);
    }

    public static (int ImportedMods, int ImportedPlugins, List<string> MissingSourcePaths) ApplyImportedProfile(
        SkylightWorkspaceState workspace,
        ModProfileDocument profile,
        bool replaceExisting = true)
    {
        var missingPaths = new List<string>();
        if (replaceExisting)
        {
            workspace.Mods.Clear();
            workspace.PluginOrder.Clear();
            workspace.LootCustomRules.Clear();
        }

        int existingOffset = replaceExisting ? 0 : (workspace.Mods.Count > 0 ? workspace.Mods.Max(m => m.Priority) + 1 : 0);
        int importedMods = 0;

        foreach (var incoming in profile.Mods.OrderBy(m => m.Priority))
        {
            var clone = new ModEntry
            {
                Id = string.IsNullOrWhiteSpace(incoming.Id) ? Guid.NewGuid().ToString("N")[..12] : incoming.Id,
                Name = incoming.Name,
                Enabled = incoming.Enabled,
                Priority = replaceExisting ? incoming.Priority : existingOffset + importedMods,
                Version = incoming.Version,
                Author = incoming.Author,
                Category = incoming.Category,
                ColorHex = incoming.ColorHex,
                SourcePath = incoming.SourcePath,
                NexusModId = incoming.NexusModId,
                NexusFileId = incoming.NexusFileId,
                ArchiveFileName = incoming.ArchiveFileName,
                Notes = incoming.Notes,
                ImportedFrom = incoming.ImportedFrom ?? "JSON",
                InstalledAtUtc = incoming.InstalledAtUtc,
                FileCount = incoming.FileCount,
                TotalBytes = incoming.TotalBytes,
                Plugins = new List<string>(incoming.Plugins)
            };

            if (!string.IsNullOrWhiteSpace(clone.SourcePath) && Directory.Exists(clone.SourcePath))
                ConflictAnalyzer.RefreshModStats(clone);
            else if (!string.IsNullOrWhiteSpace(clone.SourcePath))
                missingPaths.Add($"{clone.Name}: {clone.SourcePath}");

            if (!replaceExisting)
            {
                var dup = workspace.Mods.FirstOrDefault(m => m.Name.Equals(clone.Name, StringComparison.OrdinalIgnoreCase));
                if (dup != null)
                {
                    dup.Enabled = clone.Enabled;
                    dup.Version = clone.Version;
                    dup.NexusModId = clone.NexusModId ?? dup.NexusModId;
                    dup.Notes = clone.Notes ?? dup.Notes;
                    importedMods++;
                    continue;
                }
            }

            workspace.Mods.Add(clone);
            importedMods++;
        }

        NormalizePriorities(workspace.Mods);

        if (profile.Plugins.Count > 0)
        {
            if (replaceExisting)
            {
                workspace.PluginOrder = profile.Plugins.OrderBy(p => p.LoadOrder).ToList();
            }
            else
            {
                var known = new HashSet<string>(workspace.PluginOrder.Select(p => p.FileName), StringComparer.OrdinalIgnoreCase);
                foreach (var p in profile.Plugins.OrderBy(p => p.LoadOrder))
                {
                    if (known.Add(p.FileName))
                        workspace.PluginOrder.Add(new PluginLoadEntry { FileName = p.FileName, Enabled = p.Enabled, LoadOrder = workspace.PluginOrder.Count });
                }
            }
        }

        if (profile.LootCustomRules.Count > 0)
            workspace.LootCustomRules.AddRange(profile.LootCustomRules);

        if (!string.IsNullOrWhiteSpace(profile.ProfileName))
            workspace.ActiveProfileName = profile.ProfileName;

        return (importedMods, profile.Plugins.Count, missingPaths);
    }

    public static void NormalizePriorities(List<ModEntry> mods)
    {
        var ordered = mods.OrderBy(m => m.Priority).ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToList();
        for (int i = 0; i < ordered.Count; i++)
            ordered[i].Priority = i;
        mods.Clear();
        mods.AddRange(ordered);
    }
}
