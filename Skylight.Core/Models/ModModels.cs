using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Skylight.Core.Models;

public enum DeploymentMethod
{
    Hardlink,
    Copy
}

public sealed class LaunchTarget
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    public string Name { get; set; } = string.Empty;
    public string ExecutablePath { get; set; } = string.Empty;
    public string? Arguments { get; set; }
    public string? WorkingDirectory { get; set; }
    public bool ShowInQuickLaunch { get; set; } = true;
    public bool IsPrimary { get; set; }
    public string IconName { get; set; } = "Play";
}

public sealed record DeploymentProgress(string Stage, int ProcessedFiles, int TotalFiles, string? CurrentFile = null);

public sealed class ModCategoryDefinition
{
    public string Name { get; set; } = string.Empty;
    public string ColorHex { get; set; } = "#64748B";
    public int SortOrder { get; set; }
}

public sealed class GitCheckpointInfo
{
    public string CommitHash { get; set; } = string.Empty;
    public string ShortHash { get; set; } = string.Empty;
    public DateTimeOffset CommittedAtUtc { get; set; }
    public string Message { get; set; } = string.Empty;
    public bool IsAutoDeploy => Message.StartsWith("Deploy:", StringComparison.OrdinalIgnoreCase);
}

public sealed class GitCheckpointDiffResult
{
    public string CommitHash { get; set; } = string.Empty;
    public string ShortHash { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public List<string> SummaryChanges { get; set; } = new();
    public string RawDiff { get; set; } = string.Empty;
}

public sealed class AppSettings
{
    public string GamePath { get; set; } = string.Empty;
    public string StagingPath { get; set; } = string.Empty;
    public string DownloadsPath { get; set; } = string.Empty;
    public string AppDataLocalPath { get; set; } = string.Empty;
    public string MyGamesPath { get; set; } = string.Empty;
    public string SkylightLogsPath { get; set; } = string.Empty;
    public string ConfigHistoryPath { get; set; } = string.Empty;
    public bool AutoGitCheckpointOnDeploy { get; set; } = true;
    public bool AutoDeployOnLaunch { get; set; } = true;
    public bool ShowModCategories { get; set; } = true;
    public string Theme { get; set; } = "Midnight";
    public bool CompactSidebar { get; set; }
    public bool DisableRounding { get; set; }
    public string? LootExecutablePath { get; set; }
    public string? LootMasterlistPath { get; set; }
    public string? NexusApiKey { get; set; }
    public string GameDomain { get; set; } = "skyrimspecialedition";
    public DeploymentMethod DeploymentMethod { get; set; } = DeploymentMethod.Hardlink;
    public List<LaunchTarget> LaunchTargets { get; set; } = new();
    public List<ModCategoryDefinition> Categories { get; set; } = new();
    public Dictionary<string, double> ModColumnWidths { get; set; } = new();
    public List<string> HiddenModColumns { get; set; } = new();

    [JsonIgnore]
    public string GameDataPath => string.IsNullOrWhiteSpace(GamePath)
        ? string.Empty
        : System.IO.Path.Combine(GamePath, "Data");
}

public sealed class ModEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    public string Name { get; set; } = string.Empty;
    public bool Enabled { get; set; } = true;
    public int Priority { get; set; }
    public string Version { get; set; } = "1.0.0";
    public string? Author { get; set; }
    public string Category { get; set; } = "General";
    public string? ColorHex { get; set; }
    public string SourcePath { get; set; } = string.Empty;
    public long? NexusModId { get; set; }
    public long? NexusFileId { get; set; }
    public string? ArchiveFileName { get; set; }
    public string? Notes { get; set; }
    public string? ImportedFrom { get; set; }
    public DateTimeOffset InstalledAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public int FileCount { get; set; }
    public long TotalBytes { get; set; }
    public List<string> Plugins { get; set; } = new();
}

public sealed class PluginEntry
{
    public string FileName { get; set; } = string.Empty;
    public string? ModId { get; set; }
    public string? ModName { get; set; }
    public bool Enabled { get; set; } = true;
    public int LoadOrder { get; set; }
    public bool IsMaster { get; set; }
    public bool IsLight { get; set; }
    public bool IsBaseGame { get; set; }
    public string? Author { get; set; }
    public string? Description { get; set; }
    public List<string> Masters { get; set; } = new();
    public List<string> MissingMasters { get; set; } = new();

    [JsonIgnore]
    public string TypeBadge => (IsMaster, IsLight) switch
    {
        (true, true) => "ESM+ESL",
        (true, false) => "ESM",
        (false, true) => "ESL",
        _ => "ESP"
    };
}

public sealed class LootRule
{
    public string Plugin { get; set; } = string.Empty;
    public List<string> After { get; set; } = new();
    public List<string> Requirements { get; set; } = new();
    public List<string> Incompatibilities { get; set; } = new();
    public string? Group { get; set; }
}

public sealed class LootSortResult
{
    public bool UsedExternalLoot { get; set; }
    public List<PluginEntry> SortedPlugins { get; set; } = new();
    public List<string> Warnings { get; set; } = new();
    public List<string> AppliedRules { get; set; } = new();
}

public sealed class FileConflict
{
    public string RelativePath { get; set; } = string.Empty;
    public string WinnerModId { get; set; } = string.Empty;
    public string WinnerModName { get; set; } = string.Empty;
    public List<string> LoserModIds { get; set; } = new();
    public List<string> LoserModNames { get; set; } = new();
    public List<string> AllModIdsInOrder { get; set; } = new();
}

public sealed class OverrideEdge
{
    public string WinnerModId { get; set; } = string.Empty;
    public string WinnerModName { get; set; } = string.Empty;
    public string LoserModId { get; set; } = string.Empty;
    public string LoserModName { get; set; } = string.Empty;
    public List<string> ConflictingFiles { get; set; } = new();
    public int FileCount => ConflictingFiles.Count;
}

public sealed class OverrideNode
{
    public string ModId { get; set; } = string.Empty;
    public string ModName { get; set; } = string.Empty;
    public int Priority { get; set; }
    public bool Enabled { get; set; }
    public string Category { get; set; } = "General";
    public int TotalFiles { get; set; }
    public int WinningFileCount { get; set; }
    public int OverriddenFileCount { get; set; }
    public int WinsAgainstCount { get; set; }
    public int LosesToCount { get; set; }
}

public sealed class OverrideGraph
{
    public List<OverrideNode> Nodes { get; set; } = new();
    public List<OverrideEdge> Edges { get; set; } = new();
    public List<FileConflict> Conflicts { get; set; } = new();
}

public sealed class DeploymentManifestEntry
{
    public string RelativePath { get; set; } = string.Empty;
    public string ModId { get; set; } = string.Empty;
    public string SourceFile { get; set; } = string.Empty;
    public string Method { get; set; } = "Hardlink";
    public long SourceLength { get; set; }
    public long SourceLastWriteUtcTicks { get; set; }
}

public sealed class DeploymentManifest
{
    public DateTimeOffset DeployedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public string? Signature { get; set; }
    public List<DeploymentManifestEntry> Files { get; set; } = new();
}

public sealed class DeploymentResult
{
    public int DeployedFiles { get; set; }
    public int UnchangedFiles { get; set; }
    public int PurgedPreviousFiles { get; set; }
    public int HardlinkedCount { get; set; }
    public int CopiedCount { get; set; }
    public int PluginsWritten { get; set; }
    public long ElapsedMilliseconds { get; set; }
    public List<string> Warnings { get; set; } = new();
}

public sealed class ModProfileDocument
{
    public string SchemaVersion { get; set; } = "skylight-profile-v1";
    public string ProfileName { get; set; } = "Default";
    public DateTimeOffset ExportedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public string GameDomain { get; set; } = "skyrimspecialedition";
    public List<ModEntry> Mods { get; set; } = new();
    public List<PluginLoadEntry> Plugins { get; set; } = new();
    public List<LootRule> LootCustomRules { get; set; } = new();
}

public sealed class PluginLoadEntry
{
    public string FileName { get; set; } = string.Empty;
    public bool Enabled { get; set; } = true;
    public int LoadOrder { get; set; }
}

public sealed class QueuedNexusDownload
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    public string GameDomain { get; set; } = "skyrimspecialedition";
    public long ModId { get; set; }
    public long FileId { get; set; }
    public string ModName { get; set; } = string.Empty;
    public string? FileName { get; set; }
    public string? Category { get; set; }
    public string? ColorHex { get; set; }
    public List<string> FomodSelections { get; set; } = new();
    public string? Notes { get; set; }
    public string Status { get; set; } = "Pending"; // Pending, Downloading, Installing, Completed, Failed, Skipped
    public string? ErrorMessage { get; set; }
    public DateTimeOffset AddedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    [JsonIgnore]
    public string FilesPageUrl => FileId > 0
        ? $"https://www.nexusmods.com/{GameDomain}/mods/{ModId}?tab=files&file_id={FileId}&nmm=1"
        : $"https://www.nexusmods.com/{GameDomain}/mods/{ModId}?tab=files";
}

public sealed class ProfileModSnapshot
{
    public string ModId { get; set; } = string.Empty;
    public bool Enabled { get; set; }
    public int Priority { get; set; }
    public string Category { get; set; } = "General";
    public string? ColorHex { get; set; }
    public string? Notes { get; set; }
}

public sealed class ModProfileSnapshot
{
    public string Name { get; set; } = "Default";
    public string Theme { get; set; } = "Midnight";
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public List<ProfileModSnapshot> ModStates { get; set; } = new();
    public List<PluginLoadEntry> PluginOrder { get; set; } = new();
    public List<LootRule> LootCustomRules { get; set; } = new();
}

public sealed class SkylightWorkspaceState
{
    public string ActiveProfileName { get; set; } = "Default";
    public AppSettings Settings { get; set; } = new();
    public List<ModProfileSnapshot> Profiles { get; set; } = new();
    public List<ModEntry> Mods { get; set; } = new();
    public List<PluginLoadEntry> PluginOrder { get; set; } = new();
    public List<LootRule> LootCustomRules { get; set; } = new();
    public List<QueuedNexusDownload> DownloadQueue { get; set; } = new();
}
