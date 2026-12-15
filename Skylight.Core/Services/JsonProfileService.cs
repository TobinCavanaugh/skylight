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
            state.Settings = PathDetector.CreateDefaultSettings();

        if (string.IsNullOrWhiteSpace(state.Settings.StagingPath))
            state.Settings.StagingPath = PathDetector.CreateDefaultSettings().StagingPath;
        if (string.IsNullOrWhiteSpace(state.Settings.DownloadsPath))
            state.Settings.DownloadsPath = PathDetector.CreateDefaultSettings().DownloadsPath;
        if (string.IsNullOrWhiteSpace(state.Settings.SkylightLogsPath))
            state.Settings.SkylightLogsPath = PathDetector.CreateDefaultSettings().SkylightLogsPath;
        if (string.IsNullOrWhiteSpace(state.Settings.AppDataLocalPath))
            state.Settings.AppDataLocalPath = PathDetector.CreateDefaultSettings().AppDataLocalPath;
        if (string.IsNullOrWhiteSpace(state.Settings.MyGamesPath))
            state.Settings.MyGamesPath = PathDetector.CreateDefaultSettings().MyGamesPath;
        if (string.IsNullOrWhiteSpace(state.Settings.ConfigHistoryPath))
            state.Settings.ConfigHistoryPath = PathDetector.CreateDefaultSettings().ConfigHistoryPath;
        if (state.Settings.LaunchTargets == null || state.Settings.LaunchTargets.Count == 0)
            state.Settings.LaunchTargets = PathDetector.DetectDefaultLaunchTargets(state.Settings);
        if (state.Settings.Categories == null || state.Settings.Categories.Count == 0)
            state.Settings.Categories = PathDetector.CreateDefaultCategories();

        NormalizePriorities(state.Mods);
        return state;
    }

    public static async Task SaveWorkspaceAsync(SkylightWorkspaceState state, string? stateFilePath = null, CancellationToken cancellationToken = default)
    {
        var path = string.IsNullOrWhiteSpace(stateFilePath) ? PathDetector.DefaultStateFilePath : stateFilePath;
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        NormalizePriorities(state.Mods);
        var json = JsonSerializer.Serialize(state, SerializerOptions);
        var tempPath = path + ".tmp";
        await File.WriteAllTextAsync(tempPath, json, cancellationToken);
        File.Move(tempPath, path, overwrite: true);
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
