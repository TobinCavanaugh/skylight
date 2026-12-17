using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using Skylight.Core.Models;
using Skylight.Core.Services;

namespace Skylight.App.Services;

public enum ActivityKind
{
    Idle,
    Deploying,
    Downloading
}

public sealed class AppController
{
    private readonly LogService _logService = new();
    private readonly LootService _lootService = new();
    private readonly DeploymentService _deploymentService = new();
    private readonly GitCheckpointService _gitService = new();
    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    private FileSystemWatcher? _stateWatcher;
    private DateTimeOffset _ignoreWatcherUntilUtc = DateTimeOffset.MinValue;
    private CancellationTokenSource? _idleClearCts;
    private CancellationTokenSource? _toggleDebounceCts;

    private bool _hasPendingDeploymentChanges;
    private bool _workspaceApplied;

    public SkylightWorkspaceState State { get; private set; } = new()
    {
        Settings = new AppSettings()
    };

    public List<PluginEntry> Plugins { get; private set; } = new();
    public OverrideGraph Graph { get; private set; } = new();
    public List<LogSourceInfo> Logs { get; private set; } = new();
    public List<GitCheckpointInfo> Checkpoints { get; private set; } = new();
    public bool IsGitAvailable { get; private set; }
    public string? PendingNxmUri { get; set; }
    public bool HasPendingDeploymentChanges => _hasPendingDeploymentChanges;

    public event Action? WorkspaceLoaded;
    public event Action? StateChanged;
    public event Action<ActivityKind, double, string>? ActivityChanged;

    public void ReportActivity(ActivityKind kind, double percent, string message)
    {
        _idleClearCts?.Cancel();
        ActivityChanged?.Invoke(kind, Math.Clamp(percent, 0, 100), message);
    }

    public void CompleteActivity(ActivityKind kind, string message, int clearDelayMs = 1800)
    {
        _idleClearCts?.Cancel();
        ActivityChanged?.Invoke(kind, 100, message);
        var cts = new CancellationTokenSource();
        _idleClearCts = cts;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(clearDelayMs, cts.Token);
                ActivityChanged?.Invoke(ActivityKind.Idle, 100, "Ready.");
            }
            catch (OperationCanceledException)
            {
                // Superseded by newer activity
            }
        });
    }

    private void RefreshPendingDeployCache()
    {
        _hasPendingDeploymentChanges = DeploymentService.HasPendingDeploymentChanges(State.Settings, State.Mods, Plugins);
    }

    public void ApplyPreloadedWorkspace(SkylightWorkspaceState state)
    {
        State = state;
        _workspaceApplied = true;
    }

    public async Task InitializeAsync(Task<SkylightWorkspaceState>? preloadedWorkspaceTask = null, Stopwatch? startupWatch = null, string? windowTimings = null)
    {
        // Stage 1: Load saved workspace fast (~10ms) and immediately let UI paint real theme, profile & mods.
        if (!_workspaceApplied)
        {
            State = preloadedWorkspaceTask != null
                ? await preloadedWorkspaceTask.ConfigureAwait(false)
                : await JsonProfileService.LoadWorkspaceAsync().ConfigureAwait(false);

            WorkspaceLoaded?.Invoke();
            StateChanged?.Invoke();
        }
        long stage1Ms = startupWatch?.ElapsedMilliseconds ?? 0;

        // Start file watcher & ensure workspace directories without blocking Stage 2.
        var ensureDirsTask = EnsureDirectoriesAsync();
        StartStateWatcher();

        // Stage 2: Refresh only unpopulated mod stats, plus OverrideGraph, Plugins, and Logs in parallel.
        await _refreshLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var missingStatMods = State.Mods
                .Where(m => m.FileCount == 0 && !string.IsNullOrWhiteSpace(m.SourcePath))
                .ToList();
            if (missingStatMods.Count > 0)
                await ConflictAnalyzer.RefreshModStatsAsync(missingStatMods).ConfigureAwait(false);

            var graphTask = ConflictAnalyzer.AnalyzeAsync(State.Mods, includeDisabledNodes: true, useCache: true);
            var pluginsTask = _lootService.DiscoverPluginsAsync(State.Settings, State.Mods, State.PluginOrder);
            var logsTask = _logService.DiscoverLogsAsync(State.Settings);

            await Task.WhenAll(ensureDirsTask, graphTask, pluginsTask, logsTask).ConfigureAwait(false);

            Graph = await graphTask;
            Plugins = await pluginsTask;
            Logs = await logsTask;
            RefreshPendingDeployCache();
        }
        finally
        {
            _refreshLock.Release();
        }

        long stage2Ms = startupWatch?.ElapsedMilliseconds ?? 0;
        StateChanged?.Invoke();

        // Stage 3: Git availability/repo check & history load run in background so git.exe never delays UI readiness.
        _ = Task.Run(async () =>
        {
            try
            {
                IsGitAvailable = await GitCheckpointService.IsGitAvailableAsync().ConfigureAwait(false);
                if (IsGitAvailable)
                {
                    await _gitService.EnsureRepositoryAsync(State.Settings).ConfigureAwait(false);
                    Checkpoints = await _gitService.GetCheckpointsAsync(State.Settings).ConfigureAwait(false);
                    StateChanged?.Invoke();
                }

                long totalMs = startupWatch?.ElapsedMilliseconds ?? 0;
                var winInfo = string.IsNullOrEmpty(windowTimings) ? string.Empty : windowTimings + ", ";
                await LogService.AppendAppLogAsync(
                    State.Settings,
                    "App",
                    $"Skylight Mod Manager started ({winInfo}workspace={stage1Ms}ms, ready={stage2Ms}ms, git={totalMs}ms).").ConfigureAwait(false);
            }
            catch
            {
                // Startup logging & Git status are best-effort background tasks
            }
        });
    }

    private void StartStateWatcher()
    {
        try
        {
            var dir = Path.GetDirectoryName(PathDetector.DefaultStateFilePath);
            var file = Path.GetFileName(PathDetector.DefaultStateFilePath);
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
                return;

            _stateWatcher = new FileSystemWatcher(dir, "*.json")
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.CreationTime,
                EnableRaisingEvents = true
            };

            async void OnExternalStateTouch(string? touchedName)
            {
                if (!string.Equals(touchedName, file, StringComparison.OrdinalIgnoreCase))
                    return;
                if (DateTimeOffset.UtcNow < _ignoreWatcherUntilUtc)
                    return;

                await Task.Delay(250);
                if (DateTimeOffset.UtcNow < _ignoreWatcherUntilUtc)
                    return;

                try
                {
                    await ReloadFromDiskAsync();
                }
                catch
                {
                    // Ignore transient file read locks
                }
            }

            _stateWatcher.Changed += (_, e) => OnExternalStateTouch(e.Name);
            _stateWatcher.Created += (_, e) => OnExternalStateTouch(e.Name);
            _stateWatcher.Renamed += (_, e) => OnExternalStateTouch(e.Name);
        }
        catch
        {
            // Watcher is optional
        }
    }

    public async Task ReloadFromDiskAsync(CancellationToken ct = default)
    {
        ConflictAnalyzer.InvalidateModCache();
        var reloaded = await JsonProfileService.LoadWorkspaceAsync(cancellationToken: ct);
        State = reloaded;
        await RefreshDerivedStateAsync(ct);
    }

    public Task EnsureDirectoriesAsync() => Task.Run(() =>
    {
        if (!string.IsNullOrWhiteSpace(State.Settings.StagingPath))
            Directory.CreateDirectory(State.Settings.StagingPath);
        if (!string.IsNullOrWhiteSpace(State.Settings.DownloadsPath))
            Directory.CreateDirectory(State.Settings.DownloadsPath);
        if (!string.IsNullOrWhiteSpace(State.Settings.SkylightLogsPath))
            Directory.CreateDirectory(State.Settings.SkylightLogsPath);
        if (!string.IsNullOrWhiteSpace(State.Settings.ConfigHistoryPath))
            Directory.CreateDirectory(State.Settings.ConfigHistoryPath);
    });

    public async Task RefreshDerivedStateAsync(CancellationToken ct = default)
    {
        await _refreshLock.WaitAsync(ct);
        try
        {
            await ConflictAnalyzer.RefreshModStatsAsync(State.Mods, ct);
            var graphTask = ConflictAnalyzer.AnalyzeAsync(State.Mods, includeDisabledNodes: true, ct);
            var pluginsTask = _lootService.DiscoverPluginsAsync(State.Settings, State.Mods, State.PluginOrder, ct);
            var logsTask = _logService.DiscoverLogsAsync(State.Settings, ct);
            var checkpointsTask = IsGitAvailable
                ? _gitService.GetCheckpointsAsync(State.Settings, cancellationToken: ct)
                : Task.FromResult(new List<GitCheckpointInfo>());

            await Task.WhenAll(graphTask, pluginsTask, logsTask, checkpointsTask);

            Graph = await graphTask;
            Plugins = await pluginsTask;
            Logs = await logsTask;
            Checkpoints = await checkpointsTask;
            RefreshPendingDeployCache();
        }
        finally
        {
            _refreshLock.Release();
        }

        StateChanged?.Invoke();
    }

    public async Task SaveAndRefreshAsync(CancellationToken ct = default)
    {
        State.PluginOrder = Plugins.Select(p => new PluginLoadEntry
        {
            FileName = p.FileName,
            Enabled = p.Enabled,
            LoadOrder = p.LoadOrder
        }).ToList();

        JsonProfileService.SyncActiveProfileSnapshot(State);
        _ignoreWatcherUntilUtc = DateTimeOffset.UtcNow.AddSeconds(1.2);
        await JsonProfileService.SaveWorkspaceAsync(State, cancellationToken: ct);
        await RefreshDerivedStateAsync(ct);
    }

    public async Task SaveOnlyAsync(CancellationToken ct = default)
    {
        JsonProfileService.SyncActiveProfileSnapshot(State);
        RefreshPendingDeployCache();
        _ignoreWatcherUntilUtc = DateTimeOffset.UtcNow.AddSeconds(1.2);
        await JsonProfileService.SaveWorkspaceAsync(State, cancellationToken: ct);
        StateChanged?.Invoke();
    }

    /// <summary>
    /// Saves state and refreshes override conflicts rapidly using the in-memory mod file cache,
    /// coalescing rapid checkbox toggles without rescanning disk folders, logs, or git history.
    /// </summary>
    public async Task ScheduleFastToggleSaveAsync(bool refreshPlugins = true)
    {
        _toggleDebounceCts?.Cancel();
        var cts = new CancellationTokenSource();
        _toggleDebounceCts = cts;

        try
        {
            await Task.Delay(140, cts.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        await _refreshLock.WaitAsync(cts.Token);
        try
        {
            if (cts.IsCancellationRequested)
                return;

            var graphTask = ConflictAnalyzer.AnalyzeAsync(State.Mods, includeDisabledNodes: true, cts.Token, useCache: true);
            Task<List<PluginEntry>>? pluginsTask = refreshPlugins
                ? _lootService.DiscoverPluginsAsync(State.Settings, State.Mods, State.PluginOrder, cts.Token)
                : null;

            Graph = await graphTask;
            if (pluginsTask != null)
                Plugins = await pluginsTask;

            State.PluginOrder = Plugins.Select(p => new PluginLoadEntry
            {
                FileName = p.FileName,
                Enabled = p.Enabled,
                LoadOrder = p.LoadOrder
            }).ToList();

            JsonProfileService.SyncActiveProfileSnapshot(State);
            RefreshPendingDeployCache();
            _ignoreWatcherUntilUtc = DateTimeOffset.UtcNow.AddSeconds(1.2);
            await JsonProfileService.SaveWorkspaceAsync(State, cancellationToken: cts.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        finally
        {
            _refreshLock.Release();
        }

        StateChanged?.Invoke();
    }

    public async Task SaveConflictsFastAsync(CancellationToken ct = default)
    {
        await _refreshLock.WaitAsync(ct);
        try
        {
            Graph = await ConflictAnalyzer.AnalyzeAsync(State.Mods, includeDisabledNodes: true, ct, useCache: true);
            Plugins = await _lootService.DiscoverPluginsAsync(State.Settings, State.Mods, State.PluginOrder, ct);
            State.PluginOrder = Plugins.Select(p => new PluginLoadEntry
            {
                FileName = p.FileName,
                Enabled = p.Enabled,
                LoadOrder = p.LoadOrder
            }).ToList();

            JsonProfileService.SyncActiveProfileSnapshot(State);
            RefreshPendingDeployCache();
            _ignoreWatcherUntilUtc = DateTimeOffset.UtcNow.AddSeconds(1.2);
            await JsonProfileService.SaveWorkspaceAsync(State, cancellationToken: ct);
        }
        finally
        {
            _refreshLock.Release();
        }

        StateChanged?.Invoke();
    }

    public async Task SwitchProfileAsync(string profileName, CancellationToken ct = default)
    {
        await _refreshLock.WaitAsync(ct);
        try
        {
            JsonProfileService.SwitchProfile(State, profileName);
            Graph = await ConflictAnalyzer.AnalyzeAsync(State.Mods, includeDisabledNodes: true, ct, useCache: true);
            Plugins = await _lootService.DiscoverPluginsAsync(State.Settings, State.Mods, State.PluginOrder, ct);
            RefreshPendingDeployCache();
            _ignoreWatcherUntilUtc = DateTimeOffset.UtcNow.AddSeconds(1.2);
            await JsonProfileService.SaveWorkspaceAsync(State, cancellationToken: ct);
        }
        finally
        {
            _refreshLock.Release();
        }

        await LogService.AppendAppLogAsync(State.Settings, "Profile", $"Switched to profile '{State.ActiveProfileName}' (theme '{State.Settings.Theme}').");
        StateChanged?.Invoke();
    }

    public async Task<ModProfileSnapshot> CreateProfileAsync(string name, string? themeId = null, bool copyCurrentSetup = true, bool switchTo = true, CancellationToken ct = default)
    {
        ModProfileSnapshot created;
        await _refreshLock.WaitAsync(ct);
        try
        {
            created = JsonProfileService.CreateProfile(State, name, themeId, copyCurrentSetup, switchTo);
            Graph = await ConflictAnalyzer.AnalyzeAsync(State.Mods, includeDisabledNodes: true, ct, useCache: true);
            Plugins = await _lootService.DiscoverPluginsAsync(State.Settings, State.Mods, State.PluginOrder, ct);
            RefreshPendingDeployCache();
            _ignoreWatcherUntilUtc = DateTimeOffset.UtcNow.AddSeconds(1.2);
            await JsonProfileService.SaveWorkspaceAsync(State, cancellationToken: ct);
        }
        finally
        {
            _refreshLock.Release();
        }

        await LogService.AppendAppLogAsync(State.Settings, "Profile", $"Created profile '{created.Name}' (theme '{created.Theme}').");
        StateChanged?.Invoke();
        return created;
    }

    public async Task RenameProfileAsync(string currentName, string newName, CancellationToken ct = default)
    {
        JsonProfileService.RenameProfile(State, currentName, newName);
        await SaveOnlyAsync(ct);
    }

    public async Task SetProfileThemeAsync(string profileName, string themeId, CancellationToken ct = default)
    {
        JsonProfileService.SetProfileTheme(State, profileName, themeId);
        await SaveOnlyAsync(ct);
    }

    public async Task<string> DeleteProfileAsync(string profileName, CancellationToken ct = default)
    {
        string activeAfter;
        await _refreshLock.WaitAsync(ct);
        try
        {
            activeAfter = JsonProfileService.DeleteProfile(State, profileName);
            Graph = await ConflictAnalyzer.AnalyzeAsync(State.Mods, includeDisabledNodes: true, ct, useCache: true);
            Plugins = await _lootService.DiscoverPluginsAsync(State.Settings, State.Mods, State.PluginOrder, ct);
            _ignoreWatcherUntilUtc = DateTimeOffset.UtcNow.AddSeconds(1.2);
            await JsonProfileService.SaveWorkspaceAsync(State, cancellationToken: ct);
        }
        finally
        {
            _refreshLock.Release();
        }

        await LogService.AppendAppLogAsync(State.Settings, "Profile", $"Deleted profile '{profileName}'. Active profile is '{activeAfter}'.");
        StateChanged?.Invoke();
        return activeAfter;
    }

    public string ResolveModColorHex(ModEntry mod)
    {
        if (!string.IsNullOrWhiteSpace(mod.ColorHex))
            return mod.ColorHex!;

        var cat = State.Settings.Categories.FirstOrDefault(c => c.Name.Equals(mod.Category, StringComparison.OrdinalIgnoreCase));
        return cat?.ColorHex ?? "#64748B";
    }

    public async Task SetModCategoryAndColorAsync(ModEntry mod, string categoryName, string? colorHex)
    {
        mod.Category = categoryName;
        mod.ColorHex = colorHex;
        await SaveOnlyAsync();
    }

    public async Task MoveModPriorityAsync(ModEntry mod, int delta)
    {
        var ordered = State.Mods.OrderBy(m => m.Priority).ToList();
        int idx = ordered.FindIndex(m => m.Id == mod.Id);
        if (idx < 0) return;

        int target = Math.Clamp(idx + delta, 0, ordered.Count - 1);
        await MoveModToIndexAsync(mod, target);
    }

    public async Task MoveModToIndexAsync(ModEntry mod, int targetIndex)
    {
        var ordered = State.Mods.OrderBy(m => m.Priority).ToList();
        int idx = ordered.FindIndex(m => m.Id == mod.Id);
        if (idx < 0) return;

        int target = Math.Clamp(targetIndex, 0, ordered.Count - 1);
        if (target == idx) return;

        ordered.RemoveAt(idx);
        ordered.Insert(target, mod);
        for (int i = 0; i < ordered.Count; i++)
            ordered[i].Priority = i;

        State.Mods = ordered;
        await SaveConflictsFastAsync();
    }

    public async Task MoveModsBatchAsync(IReadOnlyList<ModEntry> targets, int delta)
    {
        if (targets.Count == 0 || delta == 0)
            return;

        var targetIds = targets.Select(t => t.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var ordered = State.Mods.OrderBy(m => m.Priority).ToList();

        if (delta < 0)
        {
            for (int i = 1; i < ordered.Count; i++)
            {
                if (targetIds.Contains(ordered[i].Id) && !targetIds.Contains(ordered[i - 1].Id))
                {
                    (ordered[i - 1], ordered[i]) = (ordered[i], ordered[i - 1]);
                }
            }
        }
        else
        {
            for (int i = ordered.Count - 2; i >= 0; i--)
            {
                if (targetIds.Contains(ordered[i].Id) && !targetIds.Contains(ordered[i + 1].Id))
                {
                    (ordered[i + 1], ordered[i]) = (ordered[i], ordered[i + 1]);
                }
            }
        }

        for (int i = 0; i < ordered.Count; i++)
            ordered[i].Priority = i;

        State.Mods = ordered;
        await SaveConflictsFastAsync();
    }

    public async Task MoveModsToEdgeAsync(IReadOnlyList<ModEntry> targets, bool toTop)
    {
        if (targets.Count == 0)
            return;

        var targetIds = targets.Select(t => t.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var ordered = State.Mods.OrderBy(m => m.Priority).ToList();
        var moving = ordered.Where(m => targetIds.Contains(m.Id)).ToList();
        var staying = ordered.Where(m => !targetIds.Contains(m.Id)).ToList();

        var result = toTop
            ? moving.Concat(staying).ToList()
            : staying.Concat(moving).ToList();

        for (int i = 0; i < result.Count; i++)
            result[i].Priority = i;

        State.Mods = result;
        await SaveConflictsFastAsync();
    }

    public async Task LetModWinOverAsync(string loserModId, string winnerModId)
    {
        var ordered = State.Mods.OrderBy(m => m.Priority).ToList();
        var loserIdx = ordered.FindIndex(m => m.Id.Equals(loserModId, StringComparison.OrdinalIgnoreCase));
        var winnerIdx = ordered.FindIndex(m => m.Id.Equals(winnerModId, StringComparison.OrdinalIgnoreCase));
        if (loserIdx < 0 || winnerIdx < 0 || loserIdx > winnerIdx)
            return;

        var loser = ordered[loserIdx];
        ordered.RemoveAt(loserIdx);
        // After removal, winnerIdx shifted left by 1 since loserIdx < winnerIdx; insert right after winner
        ordered.Insert(winnerIdx, loser);

        for (int i = 0; i < ordered.Count; i++)
            ordered[i].Priority = i;

        State.Mods = ordered;
        await SaveConflictsFastAsync();
    }

    public async Task GroupPrioritiesByCategoryAsync()
    {
        var catOrder = State.Settings.Categories
            .Select((c, idx) => (c.Name, Index: idx))
            .ToDictionary(x => x.Name, x => x.Index, StringComparer.OrdinalIgnoreCase);

        var ordered = State.Mods
            .OrderBy(m => catOrder.TryGetValue(m.Category, out var idx) ? idx : int.MaxValue)
            .ThenBy(m => m.Category, StringComparer.OrdinalIgnoreCase)
            .ThenBy(m => ResolveModColorHex(m), StringComparer.OrdinalIgnoreCase)
            .ThenBy(m => m.Priority)
            .ToList();

        for (int i = 0; i < ordered.Count; i++)
            ordered[i].Priority = i;

        State.Mods = ordered;
        await LogService.AppendAppLogAsync(State.Settings, "Mods", "Grouped mod priorities by category/color.");
        await SaveConflictsFastAsync();
    }

    public async Task<ModEntry?> InstallArchiveInteractiveAsync(
        string archivePath,
        Func<FomodPackage, FomodEnvironmentContext, Task<IReadOnlySet<string>?>> promptFomod,
        string? overrideModName = null,
        long? nexusModId = null,
        long? nexusFileId = null)
    {
        using var prepared = await ArchiveInstaller.PrepareArchiveAsync(archivePath, State.Settings.StagingPath);
        var fomodEnv = new FomodEnvironmentContext(State.Settings, Plugins);

        IReadOnlySet<string>? selections = null;
        if (prepared.FomodPackage != null)
        {
            selections = await promptFomod(prepared.FomodPackage, fomodEnv);
            if (selections == null)
                return null;
        }

        int nextPriority = State.Mods.Count > 0 ? State.Mods.Max(m => m.Priority) + 1 : 0;
        var mod = await ArchiveInstaller.CommitPreparedInstallAsync(
            prepared,
            State.Settings.StagingPath,
            nextPriority,
            selections,
            fomodEnv,
            overrideModName,
            nexusModId,
            nexusFileId);

        State.Mods.Add(mod);
        var kind = prepared.FomodPackage != null ? "FOMOD" : "archive";
        await LogService.AppendAppLogAsync(State.Settings, "Installer", $"Installed {kind} '{mod.Name}' ({mod.FileCount} files).");
        await SaveAndRefreshAsync();
        return mod;
    }

    public async Task<bool> ReinstallModInteractiveAsync(
        ModEntry existingMod,
        string archivePath,
        Func<FomodPackage, FomodEnvironmentContext, Task<IReadOnlySet<string>?>> promptFomod)
    {
        using var prepared = await ArchiveInstaller.PrepareArchiveAsync(archivePath, State.Settings.StagingPath);
        var fomodEnv = new FomodEnvironmentContext(State.Settings, Plugins);

        IReadOnlySet<string>? selections = null;
        if (prepared.FomodPackage != null)
        {
            selections = await promptFomod(prepared.FomodPackage, fomodEnv);
            if (selections == null)
                return false;
        }

        var oldPath = existingMod.SourcePath;
        var fresh = await ArchiveInstaller.CommitPreparedInstallAsync(
            prepared,
            State.Settings.StagingPath,
            existingMod.Priority,
            selections,
            fomodEnv,
            overrideModName: existingMod.Name,
            nexusModId: existingMod.NexusModId,
            nexusFileId: existingMod.NexusFileId);

        // Preserve existing identity, priority, category, color, enabled state, notes
        existingMod.SourcePath = fresh.SourcePath;
        existingMod.Version = fresh.Version;
        existingMod.Author ??= fresh.Author;
        existingMod.ArchiveFileName = fresh.ArchiveFileName;
        existingMod.FileCount = fresh.FileCount;
        existingMod.TotalBytes = fresh.TotalBytes;
        existingMod.Plugins = fresh.Plugins;
        existingMod.InstalledAtUtc = DateTimeOffset.UtcNow;

        // Clean up old Skylight-owned staging folder if different
        if (!string.IsNullOrWhiteSpace(oldPath) &&
            !oldPath.Equals(fresh.SourcePath, StringComparison.OrdinalIgnoreCase) &&
            oldPath.StartsWith(State.Settings.StagingPath, StringComparison.OrdinalIgnoreCase) &&
            Directory.Exists(oldPath))
        {
            await Task.Run(() => Directory.Delete(oldPath, recursive: true));
        }

        await LogService.AppendAppLogAsync(State.Settings, "Installer", $"Reinstalled '{existingMod.Name}' ({existingMod.FileCount} files).");
        await SaveAndRefreshAsync();
        return true;
    }

    public Task<ModEntry?> InstallArchiveAsync(string archivePath) =>
        InstallArchiveInteractiveAsync(archivePath, (pkg, env) => Task.FromResult<IReadOnlySet<string>?>(FomodService.GetRecommendedSelections(pkg, env)));

    public async Task<ModEntry> AddExistingModFolderAsync(string folderPath)
    {
        int nextPriority = State.Mods.Count > 0 ? State.Mods.Max(m => m.Priority) + 1 : 0;
        var mod = new ModEntry
        {
            Name = Path.GetFileName(folderPath.TrimEnd('\\', '/')),
            Enabled = true,
            Priority = nextPriority,
            Category = "General",
            SourcePath = folderPath
        };
        await ConflictAnalyzer.RefreshModStatsAsync(new[] { mod });
        State.Mods.Add(mod);
        await LogService.AppendAppLogAsync(State.Settings, "Mods", $"Added mod folder '{mod.Name}'.");
        await SaveAndRefreshAsync();
        return mod;
    }

    public async Task RemoveModAsync(ModEntry mod, bool deleteStagingFolder = false)
    {
        State.Mods.RemoveAll(m => m.Id == mod.Id);
        JsonProfileService.NormalizePriorities(State.Mods);

        if (deleteStagingFolder &&
            !string.IsNullOrWhiteSpace(mod.SourcePath) &&
            mod.SourcePath.StartsWith(State.Settings.StagingPath, StringComparison.OrdinalIgnoreCase) &&
            Directory.Exists(mod.SourcePath))
        {
            ConflictAnalyzer.InvalidateModCache(mod.SourcePath);
            await Task.Run(() => Directory.Delete(mod.SourcePath, recursive: true));
        }
        ConflictAnalyzer.InvalidateModCache(mod.SourcePath);

        await LogService.AppendAppLogAsync(State.Settings, "Mods", $"Removed mod '{mod.Name}' from list.");
        await SaveAndRefreshAsync();
    }

    public async Task<DeploymentResult> DeployAsync(IProgress<DeploymentProgress>? progress = null, CancellationToken ct = default)
    {
        ReportActivity(ActivityKind.Deploying, 5, "Scanning mods for deployment...");
        var bridgedProgress = new Progress<DeploymentProgress>(p =>
        {
            progress?.Report(p);
            double pct = p.TotalFiles > 0 ? Math.Max(8, (double)p.ProcessedFiles / p.TotalFiles * 95.0) : 15;
            ReportActivity(ActivityKind.Deploying, pct, $"{p.Stage}: {p.ProcessedFiles}/{p.TotalFiles} ({p.CurrentFile})");
        });

        try
        {
            var result = await _deploymentService.DeployAsync(State.Settings, State.Mods, Plugins, ct, bridgedProgress);
            await LogService.AppendAppLogAsync(
                State.Settings,
                "Deploy",
                $"Deployed in {result.ElapsedMilliseconds} ms: {result.DeployedFiles} updated, {result.PurgedPreviousFiles} removed, {result.UnchangedFiles} unchanged ({result.HardlinkedCount} hardlinked, {result.CopiedCount} copied), {result.PluginsWritten} plugins.");

            if (State.Settings.AutoGitCheckpointOnDeploy && IsGitAvailable)
            {
                ReportActivity(ActivityKind.Deploying, 97, "Creating Git config checkpoint...");
                try
                {
                    var msg = $"Deploy: {State.Mods.Count} mods ({State.Mods.Count(m => m.Enabled)} enabled), {Plugins.Count} plugins";
                    var cp = await _gitService.CreateCheckpointAsync(State, Plugins, msg, allowEmpty: false, ct);
                    if (cp != null)
                    {
                        Checkpoints = await _gitService.GetCheckpointsAsync(State.Settings, cancellationToken: ct);
                        await LogService.AppendAppLogAsync(State.Settings, "Git", $"Auto-checkpoint {cp.ShortHash}: {cp.Message}");
                    }
                }
                catch (Exception ex)
                {
                    await LogService.AppendAppLogAsync(State.Settings, "Git", $"Auto-checkpoint skipped: {ex.Message}", "WARN", ct);
                }
            }

            await RefreshLogsOnlyAsync(ct);
            RefreshPendingDeployCache();
            StateChanged?.Invoke();
            CompleteActivity(ActivityKind.Deploying, $"Deployed in {result.ElapsedMilliseconds} ms ({result.DeployedFiles} updated, {result.UnchangedFiles} unchanged).");
            return result;
        }
        catch
        {
            CompleteActivity(ActivityKind.Idle, "Deployment failed.", 100);
            throw;
        }
    }

    public async Task<int> PurgeAsync(IProgress<DeploymentProgress>? progress = null, CancellationToken ct = default)
    {
        ReportActivity(ActivityKind.Deploying, 10, "Purging deployed files...");
        var bridgedProgress = new Progress<DeploymentProgress>(p =>
        {
            progress?.Report(p);
            double pct = p.TotalFiles > 0 ? (double)p.ProcessedFiles / p.TotalFiles * 100.0 : 50;
            ReportActivity(ActivityKind.Deploying, pct, $"Purging: {p.ProcessedFiles}/{p.TotalFiles}");
        });

        int removed = await _deploymentService.PurgeAsync(State.Settings, ct, bridgedProgress);
        await LogService.AppendAppLogAsync(State.Settings, "Deploy", $"Purged {removed} deployed files.");
        await RefreshLogsOnlyAsync(ct);
        RefreshPendingDeployCache();
        StateChanged?.Invoke();
        CompleteActivity(ActivityKind.Deploying, $"Purged {removed} deployed files.");
        return removed;
    }

    public async Task<GitCheckpointInfo?> CreateManualCheckpointAsync(string message, CancellationToken ct = default)
    {
        if (!IsGitAvailable)
            throw new InvalidOperationException("Git CLI is not installed or not available on PATH.");

        var cp = await _gitService.CreateCheckpointAsync(State, Plugins, message, allowEmpty: true, ct);
        Checkpoints = await _gitService.GetCheckpointsAsync(State.Settings, cancellationToken: ct);
        await LogService.AppendAppLogAsync(State.Settings, "Git", $"Created checkpoint {cp?.ShortHash}: {message}");
        StateChanged?.Invoke();
        return cp;
    }

    public Task<GitCheckpointDiffResult> GetCheckpointDiffAsync(string commitHash, CancellationToken ct = default) =>
        _gitService.GetCheckpointDiffAsync(State.Settings, commitHash, ct);

    public async Task<GitCheckpointInfo?> RevertToCheckpointAsync(string commitHash, bool deployAfterRevert = true, CancellationToken ct = default)
    {
        var cp = await _gitService.RevertToCheckpointAsync(State, commitHash, Plugins, ct);
        await JsonProfileService.SaveWorkspaceAsync(State, cancellationToken: ct);
        await RefreshDerivedStateAsync(ct);
        await _deploymentService.WriteLoadOrderFilesAsync(State.Settings, Plugins, ct);
        await LogService.AppendAppLogAsync(State.Settings, "Git", $"Reverted config to checkpoint {commitHash[..Math.Min(7, commitHash.Length)]}.");

        if (deployAfterRevert && !string.IsNullOrWhiteSpace(State.Settings.GameDataPath) && Directory.Exists(State.Settings.GameDataPath))
        {
            await _deploymentService.DeployAsync(State.Settings, State.Mods, Plugins, ct);
        }

        Checkpoints = await _gitService.GetCheckpointsAsync(State.Settings, cancellationToken: ct);
        StateChanged?.Invoke();
        return cp;
    }

    public async Task<LootSortResult> SortWithLootAsync()
    {
        var res = await _lootService.SortPluginsAsync(Plugins, State.LootCustomRules, State.Settings.LootMasterlistPath);
        Plugins = res.SortedPlugins;
        await LogService.AppendAppLogAsync(
            State.Settings,
            "LOOT",
            $"Sorted {Plugins.Count} plugins ({res.AppliedRules.Count} rules applied, {res.Warnings.Count} warnings).");
        await SaveAndRefreshAsync();
        return res;
    }

    public Task<bool> LaunchExternalLootAsync(bool autoSort = false) =>
        _lootService.LaunchExternalLootAsync(State.Settings, autoSort);

    public async Task WritePluginsTxtAsync()
    {
        int written = await _deploymentService.WriteLoadOrderFilesAsync(State.Settings, Plugins);
        await LogService.AppendAppLogAsync(State.Settings, "Plugins", $"Wrote {written} plugins to plugins.txt & loadorder.txt.");
        await RefreshDerivedStateAsync();
    }

    public Task<List<LogLineEntry>> ReadLogAsync(string path, int tailLines = 500, string? search = null, string? severity = null, CancellationToken ct = default) =>
        _logService.ReadLogAsync(path, tailLines, search, severity, ct);

    public async Task RefreshLogsOnlyAsync(CancellationToken ct = default)
    {
        Logs = await _logService.DiscoverLogsAsync(State.Settings, ct);
    }

    public async Task LaunchTargetAsync(LaunchTarget target)
    {
        if (string.IsNullOrWhiteSpace(target.ExecutablePath) || !File.Exists(target.ExecutablePath))
            throw new FileNotFoundException($"Executable not found for '{target.Name}': {target.ExecutablePath}", target.ExecutablePath);

        var workDir = !string.IsNullOrWhiteSpace(target.WorkingDirectory) && Directory.Exists(target.WorkingDirectory)
            ? target.WorkingDirectory
            : Path.GetDirectoryName(target.ExecutablePath) ?? State.Settings.GamePath;

        var psi = new ProcessStartInfo
        {
            FileName = target.ExecutablePath,
            Arguments = target.Arguments ?? string.Empty,
            WorkingDirectory = string.IsNullOrWhiteSpace(workDir) ? string.Empty : workDir,
            UseShellExecute = true
        };

        var proc = await Task.Run(() => Process.Start(psi));
        await LogService.AppendAppLogAsync(State.Settings, "Launcher", $"Launched '{target.Name}' ({target.ExecutablePath}).");

        // Watch for any Windows startup popup dialogs (SKSE Plugin Loader, EngineFixes, etc.) for 45s
        _ = StartupDiagnosticsService.WatchLaunchDialogsAsync(State.Settings, proc?.Id, TimeSpan.FromSeconds(45));
    }

    public async Task AddToDownloadQueueAsync(QueuedNexusDownload item)
    {
        var existing = State.DownloadQueue.FirstOrDefault(q => q.ModId == item.ModId && q.FileId == item.FileId && q.Status == "Pending");
        if (existing == null)
        {
            State.DownloadQueue.Add(item);
            await SaveOnlyAsync();
        }
    }

    public async Task ClearCompletedQueueAsync(bool all = false)
    {
        if (all)
            State.DownloadQueue.Clear();
        else
            State.DownloadQueue.RemoveAll(q => q.Status is "Completed" or "Skipped");
        await SaveOnlyAsync();
    }

    public async Task<ModEntry?> InstallDownloadedArchiveWithQueueMetaAsync(
        string archivePath,
        QueuedNexusDownload? queueItem,
        Func<FomodPackage, FomodEnvironmentContext, Task<IReadOnlySet<string>?>> promptFomod,
        string? knownName = null,
        string? knownAuthor = null,
        string? knownVersion = null,
        long? modId = null,
        long? fileId = null)
    {
        using var prepared = await ArchiveInstaller.PrepareArchiveAsync(archivePath, State.Settings.StagingPath);
        var fomodEnv = new FomodEnvironmentContext(State.Settings, Plugins);

        IReadOnlySet<string>? selections = null;
        if (prepared.FomodPackage != null)
        {
            if (queueItem != null && queueItem.FomodSelections.Count > 0)
            {
                var wanted = queueItem.FomodSelections.ToHashSet(StringComparer.OrdinalIgnoreCase);
                var resolved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var step in prepared.FomodPackage.Steps)
                {
                    foreach (var group in step.Groups)
                    {
                        foreach (var p in group.Plugins)
                        {
                            if (wanted.Contains(p.Id) || wanted.Contains(p.Name))
                                resolved.Add(p.Id);
                        }
                    }
                }
                selections = resolved;
            }
            else
            {
                selections = await promptFomod(prepared.FomodPackage, fomodEnv);
                if (selections == null)
                    return null;
            }
        }

        int nextPriority = State.Mods.Count > 0 ? State.Mods.Max(m => m.Priority) + 1 : 0;
        var mod = await ArchiveInstaller.CommitPreparedInstallAsync(
            prepared,
            State.Settings.StagingPath,
            nextPriority,
            selections,
            fomodEnv,
            overrideModName: queueItem?.ModName is { Length: > 0 } qn && !qn.StartsWith("Mod #") ? qn : knownName,
            nexusModId: modId ?? queueItem?.ModId,
            nexusFileId: fileId ?? queueItem?.FileId);

        if (!string.IsNullOrWhiteSpace(knownAuthor))
            mod.Author ??= knownAuthor;
        if (!string.IsNullOrWhiteSpace(knownVersion))
            mod.Version = knownVersion;
        mod.ImportedFrom = "Nexus Mods";

        if (queueItem != null)
        {
            if (!string.IsNullOrWhiteSpace(queueItem.Category))
                mod.Category = queueItem.Category!;
            if (!string.IsNullOrWhiteSpace(queueItem.ColorHex))
                mod.ColorHex = queueItem.ColorHex;
            if (!string.IsNullOrWhiteSpace(queueItem.Notes))
                mod.Notes = queueItem.Notes;
        }

        State.Mods.Add(mod);
        await LogService.AppendAppLogAsync(State.Settings, "Nexus", $"Installed '{mod.Name}' ({mod.FileCount} files, Nexus #{mod.NexusModId}).");
        await SaveAndRefreshAsync();
        return mod;
    }

    public async Task<ModEntry?> DownloadAndInstallNxmAsync(
        string nxmUri,
        QueuedNexusDownload? queueItem,
        Func<FomodPackage, FomodEnvironmentContext, Task<IReadOnlySet<string>?>> promptFomod,
        IProgress<double>? progress = null,
        Action<string>? statusUpdate = null)
    {
        var parsed = NexusModsClient.ParseNxmUri(nxmUri)
            ?? throw new InvalidOperationException("Invalid nxm:// link.");

        var apiKey = State.Settings.NexusApiKey;
        if (string.IsNullOrWhiteSpace(apiKey))
            throw new InvalidOperationException("Nexus API Key is not configured in MCP & Settings (needed to resolve nxm:// download links).");

        if (queueItem == null)
        {
            queueItem = State.DownloadQueue.FirstOrDefault(q =>
                q.ModId == parsed.ModId &&
                (q.FileId == 0 || q.FileId == parsed.FileId) &&
                q.Status is "Pending" or "Failed");
        }

        if (queueItem != null)
        {
            queueItem.Status = "Downloading";
            await SaveOnlyAsync();
        }

        try
        {
            using var client = new NexusModsClient();
            ReportActivity(ActivityKind.Downloading, 5, $"Resolving download link for Mod #{parsed.ModId}...");
            statusUpdate?.Invoke($"Fetching metadata for Mod #{parsed.ModId}...");
            var info = await client.GetModInfoAsync(apiKey, parsed.GameDomain, parsed.ModId);
            var links = await client.GetDownloadLinksAsync(apiKey, parsed.GameDomain, parsed.ModId, parsed.FileId, parsed.Key, parsed.Expires);
            if (links.Count == 0)
                throw new InvalidOperationException("No download mirrors returned by Nexus Mods.");

            statusUpdate?.Invoke($"Downloading '{info.Name}' from {links[0].Name}...");
            var combinedProgress = new Progress<double>(pct =>
            {
                progress?.Report(pct);
                ReportActivity(ActivityKind.Downloading, pct * 0.9, $"Downloading '{info.Name}'... {pct:N0}%");
            });
            var archivePath = await client.DownloadFileAsync(links[0].Uri, State.Settings.DownloadsPath, progress: combinedProgress);

            if (queueItem != null)
            {
                queueItem.Status = "Installing";
                await SaveOnlyAsync();
            }

            ReportActivity(ActivityKind.Downloading, 94, $"Extracting & installing '{info.Name}'...");
            statusUpdate?.Invoke($"Installing '{info.Name}'...");
            var installed = await InstallDownloadedArchiveWithQueueMetaAsync(
                archivePath,
                queueItem,
                promptFomod,
                info.Name,
                info.Author,
                info.Version,
                parsed.ModId,
                parsed.FileId);

            if (queueItem != null)
            {
                queueItem.Status = installed != null ? "Completed" : "Skipped";
                queueItem.ErrorMessage = null;
                await SaveOnlyAsync();
            }

            CompleteActivity(ActivityKind.Downloading, installed != null ? $"Installed '{installed.Name}'." : "Skipped.");
            return installed;
        }
        catch (Exception ex)
        {
            if (queueItem != null)
            {
                queueItem.Status = "Failed";
                queueItem.ErrorMessage = ex.Message;
                await SaveOnlyAsync();
            }
            CompleteActivity(ActivityKind.Idle, $"Download failed: {ex.Message}", 100);
            throw;
        }
    }

    public static void RegisterNxmProtocolHandler(string appExecutablePath)
    {
        if (!OperatingSystem.IsWindows())
            return;

        using var key = Registry.CurrentUser.CreateSubKey(@"Software\Classes\nxm");
        key.SetValue("", "URL:Nexus Mod Manager Protocol");
        key.SetValue("URL Protocol", "");

        using var cmdKey = key.CreateSubKey(@"shell\open\command");
        cmdKey.SetValue("", $"\"{appExecutablePath}\" \"%1\"");
    }
}
