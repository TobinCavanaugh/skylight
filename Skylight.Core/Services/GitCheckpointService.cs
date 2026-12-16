using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Skylight.Core.Models;

namespace Skylight.Core.Services;

public sealed class GitCheckpointService
{
    private readonly SemaphoreSlim _gitLock = new(1, 1);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public static async Task<bool> IsGitAvailableAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var (exitCode, _, _) = await RunGitAsync(Directory.GetCurrentDirectory(), new[] { "--version" }, cancellationToken).ConfigureAwait(false);
            return exitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    public async Task<string> EnsureRepositoryAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        var repoPath = ResolveRepoPath(settings);
        await _gitLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureRepositoryUnlockedAsync(repoPath, cancellationToken).ConfigureAwait(false);
            return repoPath;
        }
        finally
        {
            _gitLock.Release();
        }
    }

    public async Task<GitCheckpointInfo?> CreateCheckpointAsync(
        SkylightWorkspaceState state,
        IEnumerable<PluginEntry> plugins,
        string message,
        bool allowEmpty = false,
        CancellationToken cancellationToken = default)
    {
        var repoPath = ResolveRepoPath(state.Settings);
        await _gitLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureRepositoryUnlockedAsync(repoPath, cancellationToken).ConfigureAwait(false);
            await WriteConfigSnapshotAsync(repoPath, state, plugins, cancellationToken).ConfigureAwait(false);

            await RunGitCheckedAsync(repoPath, new[] { "add", "-A" }, cancellationToken).ConfigureAwait(false);
            var (_, statusOut, _) = await RunGitCheckedAsync(repoPath, new[] { "status", "--porcelain" }, cancellationToken).ConfigureAwait(false);

            if (string.IsNullOrWhiteSpace(statusOut) && !allowEmpty)
                return null;

            var commitArgs = new List<string> { "commit", "-m", message };
            if (allowEmpty && string.IsNullOrWhiteSpace(statusOut))
                commitArgs.Add("--allow-empty");

            await RunGitCheckedAsync(repoPath, commitArgs, cancellationToken).ConfigureAwait(false);
            var list = await ReadCheckpointsUnlockedAsync(repoPath, 1, cancellationToken).ConfigureAwait(false);
            return list.FirstOrDefault();
        }
        finally
        {
            _gitLock.Release();
        }
    }

    public async Task<List<GitCheckpointInfo>> GetCheckpointsAsync(
        AppSettings settings,
        int limit = 100,
        CancellationToken cancellationToken = default)
    {
        var repoPath = ResolveRepoPath(settings);
        if (!Directory.Exists(Path.Combine(repoPath, ".git")))
            return new List<GitCheckpointInfo>();

        await _gitLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await ReadCheckpointsUnlockedAsync(repoPath, limit, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gitLock.Release();
        }
    }

    public async Task<GitCheckpointDiffResult> GetCheckpointDiffAsync(
        AppSettings settings,
        string commitHash,
        CancellationToken cancellationToken = default)
    {
        var repoPath = ResolveRepoPath(settings);
        await _gitLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var (_, metaOut, _) = await RunGitCheckedAsync(
                repoPath,
                new[] { "show", "-s", "--format=%H%x1f%h%x1f%s", commitHash },
                cancellationToken).ConfigureAwait(false);

            var parts = metaOut.Trim().Split('\x1f');
            var fullHash = parts.Length > 0 ? parts[0] : commitHash;
            var shortHash = parts.Length > 1 ? parts[1] : commitHash[..Math.Min(7, commitHash.Length)];
            var message = parts.Length > 2 ? parts[2] : string.Empty;

            // Check if parent exists
            var (parentExit, _, _) = await RunGitAsync(repoPath, new[] { "rev-parse", "--verify", $"{commitHash}^" }, cancellationToken).ConfigureAwait(false);
            string rawDiff;
            if (parentExit == 0)
            {
                var (_, diffOut, _) = await RunGitCheckedAsync(repoPath, new[] { "diff", $"{commitHash}^", commitHash }, cancellationToken).ConfigureAwait(false);
                rawDiff = diffOut;
            }
            else
            {
                var (_, showOut, _) = await RunGitCheckedAsync(repoPath, new[] { "show", "--format=", commitHash }, cancellationToken).ConfigureAwait(false);
                rawDiff = showOut;
            }

            var currentProfileJson = await TryReadFileAtCommitAsync(repoPath, commitHash, "profile.json", cancellationToken).ConfigureAwait(false);
            var parentProfileJson = parentExit == 0
                ? await TryReadFileAtCommitAsync(repoPath, $"{commitHash}^", "profile.json", cancellationToken).ConfigureAwait(false)
                : null;

            var summary = BuildHumanDiffSummary(parentProfileJson, currentProfileJson);
            return new GitCheckpointDiffResult
            {
                CommitHash = fullHash,
                ShortHash = shortHash,
                Message = message,
                SummaryChanges = summary,
                RawDiff = rawDiff
            };
        }
        finally
        {
            _gitLock.Release();
        }
    }

    public async Task<GitCheckpointInfo?> RevertToCheckpointAsync(
        SkylightWorkspaceState currentWorkspace,
        string commitHash,
        IEnumerable<PluginEntry> currentPlugins,
        CancellationToken cancellationToken = default)
    {
        var repoPath = ResolveRepoPath(currentWorkspace.Settings);
        await _gitLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var profileJson = await TryReadFileAtCommitAsync(repoPath, commitHash, "profile.json", cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException($"Checkpoint '{commitHash}' does not contain profile.json.");

            var restoredProfile = JsonProfileService.ImportProfileFromJson(profileJson);

            // Preserve valid SourcePaths if mod folders moved or existed locally
            var existingSourceById = currentWorkspace.Mods
                .Where(m => !string.IsNullOrWhiteSpace(m.SourcePath))
                .ToDictionary(m => m.Id, m => m.SourcePath, StringComparer.OrdinalIgnoreCase);

            JsonProfileService.ApplyImportedProfile(currentWorkspace, restoredProfile, replaceExisting: true);
            foreach (var mod in currentWorkspace.Mods)
            {
                if ((string.IsNullOrWhiteSpace(mod.SourcePath) || !Directory.Exists(mod.SourcePath)) &&
                    existingSourceById.TryGetValue(mod.Id, out var fallbackPath) &&
                    Directory.Exists(fallbackPath))
                {
                    mod.SourcePath = fallbackPath;
                }
            }

            // Also restore settings snapshot (categories & non-secret prefs) if present
            var settingsJson = await TryReadFileAtCommitAsync(repoPath, commitHash, "settings.json", cancellationToken).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(settingsJson))
            {
                try
                {
                    var restoredSettings = JsonSerializer.Deserialize<AppSettings>(settingsJson, JsonProfileService.SerializerOptions);
                    if (restoredSettings != null)
                    {
                        currentWorkspace.Settings.DeploymentMethod = restoredSettings.DeploymentMethod;
                        if (restoredSettings.Categories.Count > 0)
                            currentWorkspace.Settings.Categories = restoredSettings.Categories;
                        if (restoredSettings.LaunchTargets.Count > 0)
                            currentWorkspace.Settings.LaunchTargets = restoredSettings.LaunchTargets;
                    }
                }
                catch
                {
                    // Keep existing settings if snapshot format differs
                }
            }

            // Record forward-safe revert commit in Git history
            var (_, metaOut, _) = await RunGitCheckedAsync(repoPath, new[] { "show", "-s", "--format=%h%x1f%s", commitHash }, cancellationToken).ConfigureAwait(false);
            var metaParts = metaOut.Trim().Split('\x1f');
            var shortHash = metaParts.Length > 0 ? metaParts[0] : commitHash[..Math.Min(7, commitHash.Length)];
            var origMsg = metaParts.Length > 1 ? metaParts[1] : commitHash;

            await WriteConfigSnapshotAsync(repoPath, currentWorkspace, currentPlugins, cancellationToken).ConfigureAwait(false);
            await RunGitCheckedAsync(repoPath, new[] { "add", "-A" }, cancellationToken).ConfigureAwait(false);
            await RunGitCheckedAsync(
                repoPath,
                new[] { "commit", "--allow-empty", "-m", $"Revert to {shortHash}: {origMsg}" },
                cancellationToken).ConfigureAwait(false);

            var latest = await ReadCheckpointsUnlockedAsync(repoPath, 1, cancellationToken).ConfigureAwait(false);
            return latest.FirstOrDefault();
        }
        finally
        {
            _gitLock.Release();
        }
    }

    private static string ResolveRepoPath(AppSettings settings) =>
        !string.IsNullOrWhiteSpace(settings.ConfigHistoryPath)
            ? settings.ConfigHistoryPath
            : Path.Combine(PathDetector.DefaultWorkspaceRoot, "config-history");

    private static async Task EnsureRepositoryUnlockedAsync(string repoPath, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(repoPath);
        if (!Directory.Exists(Path.Combine(repoPath, ".git")))
        {
            await RunGitCheckedAsync(repoPath, new[] { "init" }, cancellationToken).ConfigureAwait(false);
        }

        // Fast path: check .git/config directly before spawning git config subprocesses
        var gitConfigPath = Path.Combine(repoPath, ".git", "config");
        var hasUserConfig = false;
        if (File.Exists(gitConfigPath))
        {
            try
            {
                var cfg = await File.ReadAllTextAsync(gitConfigPath, cancellationToken).ConfigureAwait(false);
                hasUserConfig = cfg.Contains("[user]", StringComparison.OrdinalIgnoreCase)
                    && cfg.Contains("name =", StringComparison.OrdinalIgnoreCase)
                    && cfg.Contains("email =", StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                hasUserConfig = false;
            }
        }

        if (!hasUserConfig)
        {
            // Ensure local repo identity exists so commits never fail when global git user.name isn't set
            var (nameExit, nameOut, _) = await RunGitAsync(repoPath, new[] { "config", "--get", "user.name" }, cancellationToken).ConfigureAwait(false);
            if (nameExit != 0 || string.IsNullOrWhiteSpace(nameOut))
                await RunGitCheckedAsync(repoPath, new[] { "config", "--local", "user.name", "Skylight Mod Manager" }, cancellationToken).ConfigureAwait(false);

            var (emailExit, emailOut, _) = await RunGitAsync(repoPath, new[] { "config", "--get", "user.email" }, cancellationToken).ConfigureAwait(false);
            if (emailExit != 0 || string.IsNullOrWhiteSpace(emailOut))
                await RunGitCheckedAsync(repoPath, new[] { "config", "--local", "user.email", "skylight@local" }, cancellationToken).ConfigureAwait(false);
        }

        var gitignorePath = Path.Combine(repoPath, ".gitignore");
        if (!File.Exists(gitignorePath))
        {
            await File.WriteAllTextAsync(gitignorePath, """
                # Skylight Git tracks game configuration only — never mod binaries or archives
                *.zip
                *.7z
                *.rar
                *.dds
                *.nif
                *.bsa
                *.ba2
                *.dll
                *.exe
                *.esp
                *.esm
                *.esl
                staging/
                downloads/
                """, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task WriteConfigSnapshotAsync(
        string repoPath,
        SkylightWorkspaceState state,
        IEnumerable<PluginEntry> plugins,
        CancellationToken cancellationToken)
    {
        var pluginList = plugins.OrderBy(p => p.LoadOrder).ToList();

        // 1. profile.json (authoritative mod list, priorities, categories, colors, plugin order, LOOT rules)
        var profileJson = JsonProfileService.ExportProfileToJson(state, pluginList);
        await File.WriteAllTextAsync(Path.Combine(repoPath, "profile.json"), profileJson, Encoding.UTF8, cancellationToken).ConfigureAwait(false);

        // 2. plugins.txt & loadorder.txt snapshots (read easily in git diff!)
        var pluginsLines = new List<string> { "# Skylight Config Snapshot" };
        var loadOrderLines = new List<string> { "# Skylight Config Snapshot" };
        if (pluginList.Count > 0)
        {
            foreach (var p in pluginList)
            {
                loadOrderLines.Add(p.FileName);
                pluginsLines.Add(p.Enabled ? "*" + p.FileName : p.FileName);
            }
        }
        else
        {
            foreach (var p in state.PluginOrder.OrderBy(p => p.LoadOrder))
            {
                loadOrderLines.Add(p.FileName);
                pluginsLines.Add(p.Enabled ? "*" + p.FileName : p.FileName);
            }
        }

        await File.WriteAllLinesAsync(Path.Combine(repoPath, "plugins.txt"), pluginsLines, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
        await File.WriteAllLinesAsync(Path.Combine(repoPath, "loadorder.txt"), loadOrderLines, Encoding.UTF8, cancellationToken).ConfigureAwait(false);

        // 3. Sanitized settings.json (omitting NexusApiKey)
        var sanitized = new AppSettings
        {
            GamePath = state.Settings.GamePath,
            StagingPath = state.Settings.StagingPath,
            DownloadsPath = state.Settings.DownloadsPath,
            AppDataLocalPath = state.Settings.AppDataLocalPath,
            MyGamesPath = state.Settings.MyGamesPath,
            SkylightLogsPath = state.Settings.SkylightLogsPath,
            ConfigHistoryPath = state.Settings.ConfigHistoryPath,
            AutoGitCheckpointOnDeploy = state.Settings.AutoGitCheckpointOnDeploy,
            LootExecutablePath = state.Settings.LootExecutablePath,
            LootMasterlistPath = state.Settings.LootMasterlistPath,
            NexusApiKey = null,
            GameDomain = state.Settings.GameDomain,
            DeploymentMethod = state.Settings.DeploymentMethod,
            LaunchTargets = state.Settings.LaunchTargets,
            Categories = state.Settings.Categories
        };
        var settingsJson = JsonSerializer.Serialize(sanitized, JsonProfileService.SerializerOptions);
        await File.WriteAllTextAsync(Path.Combine(repoPath, "settings.json"), settingsJson, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<List<GitCheckpointInfo>> ReadCheckpointsUnlockedAsync(string repoPath, int limit, CancellationToken cancellationToken)
    {
        var (exit, output, _) = await RunGitAsync(
            repoPath,
            new[] { "log", $"-n{limit}", "--format=%H%x1f%h%x1f%cI%x1f%s" },
            cancellationToken).ConfigureAwait(false);

        var result = new List<GitCheckpointInfo>();
        if (exit != 0 || string.IsNullOrWhiteSpace(output))
            return result;

        foreach (var line in output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split('\x1f');
            if (parts.Length < 4)
                continue;

            DateTimeOffset.TryParse(parts[2], out var ts);
            result.Add(new GitCheckpointInfo
            {
                CommitHash = parts[0],
                ShortHash = parts[1],
                CommittedAtUtc = ts,
                Message = parts[3]
            });
        }

        return result;
    }

    private static async Task<string?> TryReadFileAtCommitAsync(string repoPath, string commitRef, string relPath, CancellationToken cancellationToken)
    {
        var (exit, stdout, _) = await RunGitAsync(repoPath, new[] { "show", $"{commitRef}:{relPath}" }, cancellationToken).ConfigureAwait(false);
        return exit == 0 ? stdout : null;
    }

    private static List<string> BuildHumanDiffSummary(string? prevProfileJson, string? currProfileJson)
    {
        var changes = new List<string>();
        if (string.IsNullOrWhiteSpace(currProfileJson))
            return changes;

        ModProfileDocument? prev = null;
        ModProfileDocument? curr = null;
        try
        {
            if (!string.IsNullOrWhiteSpace(prevProfileJson))
                prev = JsonProfileService.ImportProfileFromJson(prevProfileJson);
            curr = JsonProfileService.ImportProfileFromJson(currProfileJson);
        }
        catch
        {
            return changes;
        }

        if (curr == null)
            return changes;

        if (prev == null)
        {
            changes.Add($"Initial checkpoint: {curr.Mods.Count} mods ({curr.Mods.Count(m => m.Enabled)} enabled), {curr.Plugins.Count} plugins.");
            return changes;
        }

        var prevMods = prev.Mods.ToDictionary(m => m.Id, StringComparer.OrdinalIgnoreCase);
        var currMods = curr.Mods.ToDictionary(m => m.Id, StringComparer.OrdinalIgnoreCase);

        foreach (var m in curr.Mods)
        {
            if (!prevMods.TryGetValue(m.Id, out var old))
            {
                changes.Add($"+ Added mod: {m.Name} (P{m.Priority}, {(m.Enabled ? "Enabled" : "Disabled")})");
                continue;
            }

            if (old.Enabled != m.Enabled)
                changes.Add($"{(m.Enabled ? "✓ Enabled" : "✗ Disabled")} mod: {m.Name}");
            if (old.Priority != m.Priority)
                changes.Add($"↕ Priority changed: {m.Name} (P{old.Priority} → P{m.Priority})");
            if (!string.Equals(old.Category, m.Category, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(old.ColorHex, m.ColorHex, StringComparison.OrdinalIgnoreCase))
            {
                changes.Add($"● Category/Color changed: {m.Name} ({old.Category} → {m.Category})");
            }
        }

        foreach (var old in prev.Mods)
        {
            if (!currMods.ContainsKey(old.Id))
                changes.Add($"- Removed mod: {old.Name}");
        }

        var prevPlugins = prev.Plugins.ToDictionary(p => p.FileName, StringComparer.OrdinalIgnoreCase);
        var currPlugins = curr.Plugins.ToDictionary(p => p.FileName, StringComparer.OrdinalIgnoreCase);

        foreach (var p in curr.Plugins)
        {
            if (!prevPlugins.TryGetValue(p.FileName, out var oldP))
            {
                changes.Add($"+ Added plugin: {p.FileName} (#{p.LoadOrder})");
                continue;
            }

            if (oldP.Enabled != p.Enabled)
                changes.Add($"{(p.Enabled ? "✓ Enabled" : "✗ Disabled")} plugin: {p.FileName}");
            if (oldP.LoadOrder != p.LoadOrder)
                changes.Add($"↕ Plugin load order: {p.FileName} (#{oldP.LoadOrder} → #{p.LoadOrder})");
        }

        foreach (var oldP in prev.Plugins)
        {
            if (!currPlugins.ContainsKey(oldP.FileName))
                changes.Add($"- Removed plugin: {oldP.FileName}");
        }

        if (changes.Count == 0)
            changes.Add("No mod or plugin changes (settings/checkpoint metadata updated).");

        return changes;
    }

    private static async Task<(int ExitCode, string StdOut, string StdErr)> RunGitCheckedAsync(
        string workingDirectory,
        IEnumerable<string> args,
        CancellationToken cancellationToken)
    {
        var res = await RunGitAsync(workingDirectory, args, cancellationToken).ConfigureAwait(false);
        if (res.ExitCode != 0)
            throw new InvalidOperationException($"git {string.Join(' ', args)} failed (exit {res.ExitCode}): {res.StdErr.Trim()}");
        return res;
    }

    private static async Task<(int ExitCode, string StdOut, string StdErr)> RunGitAsync(
        string workingDirectory,
        IEnumerable<string> args,
        CancellationToken cancellationToken)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "git",
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        foreach (var a in args)
            psi.ArgumentList.Add(a);

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start git process.");
        var outTask = proc.StandardOutput.ReadToEndAsync(cancellationToken);
        var errTask = proc.StandardError.ReadToEndAsync(cancellationToken);

        await proc.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        return (proc.ExitCode, await outTask.ConfigureAwait(false), await errTask.ConfigureAwait(false));
    }
}
