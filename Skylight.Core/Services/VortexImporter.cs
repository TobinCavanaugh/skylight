using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Skylight.Core.Models;

namespace Skylight.Core.Services;

public sealed class VortexDetectedSource
{
    public string Kind { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
}

public sealed class VortexImportResult
{
    public string SourceKind { get; set; } = string.Empty;
    public string SourcePath { get; set; } = string.Empty;
    public List<ModEntry> Mods { get; set; } = new();
    public List<PluginLoadEntry> Plugins { get; set; } = new();
    public List<string> Warnings { get; set; } = new();
}

public static class VortexImporter
{
    public static Task<List<VortexDetectedSource>> AutoDetectSourcesAsync(
        AppSettings settings,
        CancellationToken cancellationToken = default) =>
        Task.Run(() => AutoDetectSources(settings), cancellationToken);

    public static List<VortexDetectedSource> AutoDetectSources(AppSettings settings)
    {
        var found = new List<VortexDetectedSource>();

        if (!string.IsNullOrWhiteSpace(settings.GameDataPath))
        {
            var deployManifest = Path.Combine(settings.GameDataPath, "vortex.deployment.json");
            if (File.Exists(deployManifest))
            {
                found.Add(new VortexDetectedSource
                {
                    Kind = "DeploymentManifest",
                    Path = deployManifest,
                    Description = "Vortex deployment manifest in Skyrim Data folder"
                });
            }
        }

        var vortexAppData = PathDetector.DetectVortexAppDataPath();
        if (!string.IsNullOrWhiteSpace(vortexAppData))
        {
            var backupDir = Path.Combine(vortexAppData, "state.v2", "backups");
            if (Directory.Exists(backupDir))
            {
                foreach (var file in Directory.EnumerateFiles(backupDir, "*.json").OrderByDescending(File.GetLastWriteTimeUtc))
                {
                    found.Add(new VortexDetectedSource
                    {
                        Kind = "StateBackupJson",
                        Path = file,
                        Description = $"Vortex state backup ({Path.GetFileName(file)})"
                    });
                }
            }

            var stagingCandidate = Path.Combine(vortexAppData, "skyrimse", "mods");
            if (Directory.Exists(stagingCandidate))
            {
                found.Add(new VortexDetectedSource
                {
                    Kind = "StagingFolder",
                    Path = stagingCandidate,
                    Description = "Default Vortex Skyrim SE staging folder"
                });
            }
        }

        return found;
    }

    public static async Task<VortexImportResult> PreviewAsync(
        string sourcePath,
        AppSettings settings,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(sourcePath))
            throw new ArgumentException("Vortex source path is required.", nameof(sourcePath));

        if (Directory.Exists(sourcePath))
            return await Task.Run(() => ImportFromStagingDirectory(sourcePath, settings), cancellationToken).ConfigureAwait(false);

        if (!File.Exists(sourcePath))
            throw new FileNotFoundException("Vortex source file or folder not found.", sourcePath);

        var fileName = Path.GetFileName(sourcePath);
        if (fileName.Equals("vortex.deployment.json", StringComparison.OrdinalIgnoreCase))
            return await ImportFromDeploymentManifestAsync(sourcePath, settings, cancellationToken).ConfigureAwait(false);

        var json = await File.ReadAllTextAsync(sourcePath, cancellationToken).ConfigureAwait(false);
        return await Task.Run(() =>
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            if (root.TryGetProperty("files", out _) && root.TryGetProperty("instance", out _))
                return ParseDeploymentManifestJson(root, sourcePath, settings);

            return ParseVortexStateJson(root, sourcePath, settings);
        }, cancellationToken).ConfigureAwait(false);
    }

    public static async Task<VortexImportResult> ImportIntoWorkspaceAsync(
        string sourcePath,
        SkylightWorkspaceState workspace,
        bool copyToSkylightStaging = false,
        bool replaceExisting = false,
        CancellationToken cancellationToken = default)
    {
        var preview = await PreviewAsync(sourcePath, workspace.Settings, cancellationToken).ConfigureAwait(false);

        await Task.Run(() =>
        {
            if (replaceExisting)
            {
                workspace.Mods.Clear();
                workspace.PluginOrder.Clear();
            }

            int priority = workspace.Mods.Count > 0 ? workspace.Mods.Max(m => m.Priority) + 1 : 0;
            var existingNames = new HashSet<string>(workspace.Mods.Select(m => m.Name), StringComparer.OrdinalIgnoreCase);

            foreach (var mod in preview.Mods.OrderBy(m => m.Priority))
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (copyToSkylightStaging && !string.IsNullOrWhiteSpace(mod.SourcePath) && Directory.Exists(mod.SourcePath))
                {
                    Directory.CreateDirectory(workspace.Settings.StagingPath);
                    var safeName = SanitizeFolderName(mod.Name);
                    var targetDir = Path.Combine(workspace.Settings.StagingPath, safeName);
                    int idx = 2;
                    while (Directory.Exists(targetDir))
                        targetDir = Path.Combine(workspace.Settings.StagingPath, $"{safeName}_{idx++}");

                    ArchiveInstaller.CopyDirectory(mod.SourcePath, targetDir);
                    mod.SourcePath = targetDir;
                }

                if (!string.IsNullOrWhiteSpace(mod.SourcePath) && Directory.Exists(mod.SourcePath))
                    ConflictAnalyzer.RefreshModStats(mod);

                mod.Priority = priority++;
                mod.ImportedFrom = $"Vortex ({preview.SourceKind})";

                if (!replaceExisting && !existingNames.Add(mod.Name))
                {
                    mod.Name = $"{mod.Name} (Vortex)";
                    existingNames.Add(mod.Name);
                }

                workspace.Mods.Add(mod);
            }

            JsonProfileService.NormalizePriorities(workspace.Mods);
        }, cancellationToken).ConfigureAwait(false);

        if (preview.Plugins.Count > 0)
        {
            if (replaceExisting || workspace.PluginOrder.Count == 0)
            {
                workspace.PluginOrder = preview.Plugins;
            }
            else
            {
                var knownPlugins = new HashSet<string>(workspace.PluginOrder.Select(p => p.FileName), StringComparer.OrdinalIgnoreCase);
                foreach (var p in preview.Plugins)
                {
                    if (knownPlugins.Add(p.FileName))
                    {
                        workspace.PluginOrder.Add(new PluginLoadEntry
                        {
                            FileName = p.FileName,
                            Enabled = p.Enabled,
                            LoadOrder = workspace.PluginOrder.Count
                        });
                    }
                }
            }
        }

        return preview;
    }

    private static async Task<VortexImportResult> ImportFromDeploymentManifestAsync(
        string manifestPath,
        AppSettings settings,
        CancellationToken cancellationToken)
    {
        var json = await File.ReadAllTextAsync(manifestPath, cancellationToken);
        using var doc = JsonDocument.Parse(json);
        return ParseDeploymentManifestJson(doc.RootElement, manifestPath, settings);
    }

    private static VortexImportResult ParseDeploymentManifestJson(JsonElement root, string sourcePath, AppSettings settings)
    {
        var result = new VortexImportResult
        {
            SourceKind = "DeploymentManifest",
            SourcePath = sourcePath
        };

        string? stagingHint = TryFindStagingFromVortex(settings);
        var byModFolder = new Dictionary<string, (string ModName, string? SourceDir, int FileCount)>(StringComparer.OrdinalIgnoreCase);

        if (root.TryGetProperty("files", out var filesEl) && filesEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var f in filesEl.EnumerateArray())
            {
                var relPath = GetString(f, "relPath");
                var sourceTag = GetString(f, "source");
                if (string.IsNullOrWhiteSpace(sourceTag))
                    sourceTag = GetString(f, "modId");

                if (string.IsNullOrWhiteSpace(sourceTag))
                    continue;

                if (!byModFolder.TryGetValue(sourceTag, out var existing))
                {
                    string? resolvedDir = null;
                    if (Path.IsPathRooted(sourceTag) && Directory.Exists(sourceTag))
                        resolvedDir = sourceTag;
                    else if (!string.IsNullOrWhiteSpace(stagingHint))
                    {
                        var candidate = Path.Combine(stagingHint, sourceTag);
                        if (Directory.Exists(candidate))
                            resolvedDir = candidate;
                    }

                    existing = (Path.GetFileName(sourceTag.TrimEnd('\\', '/')), resolvedDir, 0);
                }

                byModFolder[sourceTag] = (existing.ModName, existing.SourceDir, existing.FileCount + 1);
            }
        }

        int priority = 0;
        foreach (var kvp in byModFolder.OrderBy(k => k.Value.ModName, StringComparer.OrdinalIgnoreCase))
        {
            var mod = new ModEntry
            {
                Name = kvp.Value.ModName,
                Enabled = true,
                Priority = priority++,
                Category = "Vortex Import",
                SourcePath = kvp.Value.SourceDir ?? string.Empty,
                FileCount = kvp.Value.FileCount,
                ImportedFrom = "Vortex (DeploymentManifest)"
            };

            if (!string.IsNullOrWhiteSpace(mod.SourcePath) && Directory.Exists(mod.SourcePath))
                ConflictAnalyzer.RefreshModStats(mod);
            else
                result.Warnings.Add($"Could not locate staging folder for '{mod.Name}' (tag: {kvp.Key}).");

            result.Mods.Add(mod);
        }

        result.Plugins = LootService.ReadExistingPluginsTxt(settings);
        return result;
    }

    private static VortexImportResult ParseVortexStateJson(JsonElement root, string sourcePath, AppSettings settings)
    {
        var result = new VortexImportResult
        {
            SourceKind = "StateBackupJson",
            SourcePath = sourcePath
        };

        string? stagingPath = null;
        if (root.TryGetProperty("settings", out var settingsEl) &&
            settingsEl.TryGetProperty("mods", out var modsSettingsEl) &&
            modsSettingsEl.TryGetProperty("installPath", out var installPathEl))
        {
            if (installPathEl.TryGetProperty("skyrimse", out var skyPathEl))
                stagingPath = skyPathEl.GetString();
            else if (installPathEl.ValueKind == JsonValueKind.String)
                stagingPath = installPathEl.GetString();
        }
        stagingPath ??= TryFindStagingFromVortex(settings);

        if (!root.TryGetProperty("persistent", out var persistent))
        {
            result.Warnings.Add("JSON does not contain Vortex 'persistent' section.");
            return result;
        }

        // Determine active profile mod enablement if available
        var enabledModIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (persistent.TryGetProperty("profiles", out var profilesEl) && profilesEl.ValueKind == JsonValueKind.Object)
        {
            foreach (var profProp in profilesEl.EnumerateObject())
            {
                var prof = profProp.Value;
                if (!GetString(prof, "gameId").Equals("skyrimse", StringComparison.OrdinalIgnoreCase))
                    continue;

                if (prof.TryGetProperty("modState", out var modStateEl) && modStateEl.ValueKind == JsonValueKind.Object)
                {
                    foreach (var ms in modStateEl.EnumerateObject())
                    {
                        if (ms.Value.TryGetProperty("enabled", out var en) && en.ValueKind == JsonValueKind.True)
                            enabledModIds.Add(ms.Name);
                    }
                }
                break;
            }
        }

        // Parse mods under persistent.mods.skyrimse
        if (persistent.TryGetProperty("mods", out var modsRoot) &&
            modsRoot.TryGetProperty("skyrimse", out var skyMods) &&
            skyMods.ValueKind == JsonValueKind.Object)
        {
            int priority = 0;
            foreach (var modProp in skyMods.EnumerateObject())
            {
                var id = modProp.Name;
                var val = modProp.Value;
                var attrs = val.TryGetProperty("attributes", out var a) ? a : default;

                var installPath = GetString(val, "installationPath");
                var name = GetString(attrs, "customFileName");
                if (string.IsNullOrWhiteSpace(name)) name = GetString(attrs, "modName");
                if (string.IsNullOrWhiteSpace(name)) name = GetString(attrs, "name");
                if (string.IsNullOrWhiteSpace(name)) name = !string.IsNullOrWhiteSpace(installPath) ? installPath : id;

                long? nexusId = null;
                if (attrs.ValueKind == JsonValueKind.Object &&
                    attrs.TryGetProperty("modId", out var mid))
                {
                    if (mid.ValueKind == JsonValueKind.Number && mid.TryGetInt64(out var n)) nexusId = n;
                    else if (mid.ValueKind == JsonValueKind.String && long.TryParse(mid.GetString(), out var ns)) nexusId = ns;
                }

                string resolvedSource = string.Empty;
                if (!string.IsNullOrWhiteSpace(installPath))
                {
                    if (Path.IsPathRooted(installPath) && Directory.Exists(installPath))
                        resolvedSource = installPath;
                    else if (!string.IsNullOrWhiteSpace(stagingPath))
                    {
                        var candidate = Path.Combine(stagingPath, installPath);
                        if (Directory.Exists(candidate))
                            resolvedSource = candidate;
                    }
                }

                var entry = new ModEntry
                {
                    Name = name,
                    Enabled = enabledModIds.Count == 0 || enabledModIds.Contains(id),
                    Priority = priority++,
                    Version = GetString(attrs, "version") is { Length: > 0 } v ? v : "1.0.0",
                    Author = GetString(attrs, "author") is { Length: > 0 } au ? au : null,
                    Category = "Vortex Import",
                    SourcePath = resolvedSource,
                    NexusModId = nexusId,
                    ArchiveFileName = GetString(attrs, "fileName") is { Length: > 0 } fn ? fn : null,
                    ImportedFrom = "Vortex (StateBackupJson)"
                };

                if (!string.IsNullOrWhiteSpace(resolvedSource))
                    ConflictAnalyzer.RefreshModStats(entry);
                else
                    result.Warnings.Add($"Mod '{entry.Name}' has no accessible staging path on disk.");

                result.Mods.Add(entry);
            }
        }

        // Parse load order under persistent.loadOrder
        if (persistent.TryGetProperty("loadOrder", out var loEl) && loEl.ValueKind == JsonValueKind.Object)
        {
            var items = new List<(string Name, bool Enabled, int Order)>();
            foreach (var prop in loEl.EnumerateObject())
            {
                var v = prop.Value;
                bool enabled = v.TryGetProperty("enabled", out var en) && en.ValueKind == JsonValueKind.True;
                int order = v.TryGetProperty("loadOrder", out var ord) && ord.TryGetInt32(out var o) ? o : items.Count;
                items.Add((prop.Name, enabled, order));
            }

            result.Plugins = items
                .OrderBy(i => i.Order)
                .Select((i, idx) => new PluginLoadEntry
                {
                    FileName = i.Name,
                    Enabled = i.Enabled,
                    LoadOrder = idx
                })
                .ToList();
        }
        else
        {
            result.Plugins = LootService.ReadExistingPluginsTxt(settings);
        }

        return result;
    }

    private static VortexImportResult ImportFromStagingDirectory(string stagingDir, AppSettings settings)
    {
        var result = new VortexImportResult
        {
            SourceKind = "StagingFolder",
            SourcePath = stagingDir
        };

        int priority = 0;
        foreach (var dir in Directory.EnumerateDirectories(stagingDir).OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
        {
            var folderName = Path.GetFileName(dir);
            if (folderName.StartsWith('.') || folderName.StartsWith("__vortex", StringComparison.OrdinalIgnoreCase))
                continue;

            var mod = new ModEntry
            {
                Name = folderName,
                Enabled = true,
                Priority = priority++,
                Category = "Vortex Staging",
                SourcePath = dir,
                ImportedFrom = "Vortex (StagingFolder)"
            };

            ConflictAnalyzer.RefreshModStats(mod);
            result.Mods.Add(mod);
        }

        result.Plugins = LootService.ReadExistingPluginsTxt(settings);
        return result;
    }

    private static string? TryFindStagingFromVortex(AppSettings settings)
    {
        var vortexAppData = PathDetector.DetectVortexAppDataPath();
        if (vortexAppData != null)
        {
            var candidate = Path.Combine(vortexAppData, "skyrimse", "mods");
            if (Directory.Exists(candidate))
                return candidate;
        }
        return null;
    }

    private static string GetString(JsonElement el, string prop) =>
        el.ValueKind == JsonValueKind.Object &&
        el.TryGetProperty(prop, out var val) &&
        val.ValueKind == JsonValueKind.String
            ? val.GetString() ?? string.Empty
            : string.Empty;

    private static string SanitizeFolderName(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        return string.IsNullOrWhiteSpace(name) ? "ImportedMod" : name.Trim();
    }
}
