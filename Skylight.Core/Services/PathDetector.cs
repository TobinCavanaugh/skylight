using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Versioning;
using Microsoft.Win32;
using Skylight.Core.Models;

namespace Skylight.Core.Services;

public static class PathDetector
{
    /// <summary>Data folder. Set SKYLIGHT_HOME to keep a separate workspace (portable setups, testing).</summary>
    public static string DefaultWorkspaceRoot { get; } =
        Environment.GetEnvironmentVariable("SKYLIGHT_HOME") is { } home && !string.IsNullOrWhiteSpace(home)
            ? Path.GetFullPath(home)
            : Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "SkylightModManager");

    public static string DefaultStateFilePath => Path.Combine(DefaultWorkspaceRoot, "state.json");

    public static AppSettings CreateDefaultSettings()
    {
        var root = DefaultWorkspaceRoot;
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var myDocs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

        var settings = new AppSettings
        {
            GamePath = DetectSkyrimPath() ?? string.Empty,
            StagingPath = Path.Combine(root, "staging"),
            DownloadsPath = Path.Combine(root, "downloads"),
            SkylightLogsPath = Path.Combine(root, "logs"),
            ConfigHistoryPath = Path.Combine(root, "config-history"),
            AutoGitCheckpointOnDeploy = true,
            AppDataLocalPath = Path.Combine(localAppData, "Skyrim Special Edition"),
            MyGamesPath = Path.Combine(myDocs, "My Games", "Skyrim Special Edition"),
            LootExecutablePath = DetectLootExecutable(),
            LootMasterlistPath = DetectLootMasterlist(),
            GameDomain = "skyrimspecialedition",
            DeploymentMethod = DeploymentMethod.Hardlink
        };

        settings.LaunchTargets = DetectDefaultLaunchTargets(settings);
        settings.Categories = CreateDefaultCategories();
        return settings;
    }

    public static List<ModCategoryDefinition> CreateDefaultCategories() => new()
    {
        new() { Name = "Bug Fixes & Core", ColorHex = "#3B82F6", SortOrder = 0 },
        new() { Name = "SKSE & Framework", ColorHex = "#6366F1", SortOrder = 1 },
        new() { Name = "UI & HUD", ColorHex = "#06B6D4", SortOrder = 2 },
        new() { Name = "Textures & Meshes", ColorHex = "#10B981", SortOrder = 3 },
        new() { Name = "Lighting & Weather", ColorHex = "#F59E0B", SortOrder = 4 },
        new() { Name = "Locations & Overhauls", ColorHex = "#8B5CF6", SortOrder = 5 },
        new() { Name = "Gameplay & Combat", ColorHex = "#EF4444", SortOrder = 6 },
        new() { Name = "Audio & Music", ColorHex = "#EC4899", SortOrder = 7 },
        new() { Name = "Patches & Compat", ColorHex = "#F97316", SortOrder = 8 },
        new() { Name = "FOMOD", ColorHex = "#14B8A6", SortOrder = 9 },
        new() { Name = "Vortex Import", ColorHex = "#64748B", SortOrder = 10 },
        new() { Name = "General", ColorHex = "#94A3B8", SortOrder = 11 }
    };

    public static List<LaunchTarget> DetectDefaultLaunchTargets(AppSettings settings)
    {
        var targets = new List<LaunchTarget>();
        var gamePath = settings.GamePath ?? string.Empty;

        var sksePath = string.IsNullOrWhiteSpace(gamePath) ? string.Empty : Path.Combine(gamePath, "skse64_loader.exe");
        targets.Add(new LaunchTarget
        {
            Id = "skse64",
            Name = "SKSE64",
            ExecutablePath = File.Exists(sksePath) ? sksePath : sksePath,
            WorkingDirectory = gamePath,
            ShowInQuickLaunch = true,
            IsPrimary = true,
            IconName = "Rocket"
        });

        var skyrimExe = string.IsNullOrWhiteSpace(gamePath) ? string.Empty : Path.Combine(gamePath, "SkyrimSE.exe");
        targets.Add(new LaunchTarget
        {
            Id = "skyrimse",
            Name = "Skyrim SE",
            ExecutablePath = skyrimExe,
            WorkingDirectory = gamePath,
            ShowInQuickLaunch = true,
            IsPrimary = false,
            IconName = "Play"
        });

        if (!string.IsNullOrWhiteSpace(settings.LootExecutablePath) && File.Exists(settings.LootExecutablePath))
        {
            targets.Add(new LaunchTarget
            {
                Id = "loot",
                Name = "LOOT",
                ExecutablePath = settings.LootExecutablePath,
                Arguments = "--game=\"Skyrim Special Edition\"",
                WorkingDirectory = Path.GetDirectoryName(settings.LootExecutablePath),
                ShowInQuickLaunch = true,
                IsPrimary = false,
                IconName = "Sort"
            });
        }

        return targets;
    }

    public static string? DetectSkyrimPath()
    {
        if (OperatingSystem.IsWindows())
        {
            var regPath = TryReadSkyrimRegistry();
            if (!string.IsNullOrWhiteSpace(regPath) && Directory.Exists(regPath))
                return regPath;
        }

        var candidates = new List<string>
        {
            @"C:\Program Files (x86)\Steam\steamapps\common\Skyrim Special Edition",
            @"C:\Program Files\Steam\steamapps\common\Skyrim Special Edition",
            @"D:\SteamLibrary\steamapps\common\Skyrim Special Edition",
            @"E:\SteamLibrary\steamapps\common\Skyrim Special Edition",
            @"F:\SteamLibrary\steamapps\common\Skyrim Special Edition",
            @"C:\GOG Games\Skyrim Special Edition",
            @"D:\GOG Games\Skyrim Special Edition"
        };

        foreach (var path in candidates)
        {
            if (Directory.Exists(path) && (File.Exists(Path.Combine(path, "SkyrimSE.exe")) || Directory.Exists(Path.Combine(path, "Data"))))
                return path;
        }

        return null;
    }

    [SupportedOSPlatform("windows")]
    private static string? TryReadSkyrimRegistry()
    {
        string[] subKeys =
        {
            @"SOFTWARE\WOW6432Node\Bethesda Softworks\Skyrim Special Edition",
            @"SOFTWARE\Bethesda Softworks\Skyrim Special Edition"
        };

        foreach (var subKey in subKeys)
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(subKey);
                var val = key?.GetValue("Installed Path") as string;
                if (!string.IsNullOrWhiteSpace(val))
                    return val.TrimEnd('\\', '/');
            }
            catch
            {
                // Ignore registry access failures
            }
        }

        return null;
    }

    public static string? DetectLootExecutable()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string[] candidates =
        {
            @"C:\Program Files\LOOT\LOOT.exe",
            @"C:\Program Files (x86)\LOOT\LOOT.exe",
            Path.Combine(localAppData, "LOOT", "LOOT.exe")
        };

        foreach (var path in candidates)
        {
            if (File.Exists(path))
                return path;
        }

        return null;
    }

    public static string? DetectLootMasterlist()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string[] candidates =
        {
            Path.Combine(localAppData, "LOOT", "games", "Skyrim Special Edition", "masterlist.yaml"),
            Path.Combine(localAppData, "LOOT", "Skyrim Special Edition", "masterlist.yaml")
        };

        foreach (var path in candidates)
        {
            if (File.Exists(path))
                return path;
        }

        return null;
    }

    public static string? DetectVortexAppDataPath()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var vortexDir = Path.Combine(appData, "Vortex");
        return Directory.Exists(vortexDir) ? vortexDir : null;
    }
}
