using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;
using Skylight.Core.Models;
using Skylight.Core.Services;

namespace Skylight.Mcp;

public sealed class McpServer
{
    private readonly string? _stateFilePath;
    private readonly LogService _logService = new();
    private readonly LootService _lootService = new();
    private readonly DeploymentService _deploymentService = new();
    private readonly GitCheckpointService _gitService = new();

    private static readonly JsonSerializerOptions JsonOut = new()
    {
        WriteIndented = false,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver()
    };

    private static readonly JsonSerializerOptions PrettyOut = new()
    {
        WriteIndented = true,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver()
    };

    public McpServer(string? stateFilePath = null)
    {
        _stateFilePath = stateFilePath;
    }

    public async Task RunAsync(TextReader input, TextWriter output, CancellationToken cancellationToken = default)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            var line = await input.ReadLineAsync(cancellationToken);
            if (line == null)
                break;

            if (string.IsNullOrWhiteSpace(line))
                continue;

            var response = await HandleMessageAsync(line, cancellationToken);
            if (response != null)
            {
                await output.WriteLineAsync(response);
                await output.FlushAsync(cancellationToken);
            }
        }
    }

    public async Task<string?> HandleMessageAsync(string rawJson, CancellationToken cancellationToken = default)
    {
        rawJson = rawJson.TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(rawJson);
        }
        catch (Exception ex)
        {
            return SerializeError(null, -32700, $"Parse error: {ex.Message}");
        }

        if (root is not JsonObject req)
            return SerializeError(null, -32600, "Invalid JSON-RPC request object.");

        var idNode = req["id"];
        var method = req["method"]?.GetValue<string>();
        var paramsObj = req["params"] as JsonObject;

        // Notifications have no id and expect no response
        if (idNode == null)
            return null;

        if (string.IsNullOrWhiteSpace(method))
            return SerializeError(idNode.DeepClone(), -32600, "Missing method.");

        try
        {
            JsonNode? result = method switch
            {
                "initialize" => HandleInitialize(),
                "ping" => new JsonObject(),
                "tools/list" => HandleToolsList(),
                "tools/call" => await HandleToolsCallAsync(paramsObj, cancellationToken),
                "resources/list" => HandleResourcesList(),
                "resources/read" => await HandleResourcesReadAsync(paramsObj, cancellationToken),
                _ => throw new McpMethodNotFoundException($"Unknown method: {method}")
            };

            return new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = idNode.DeepClone(),
                ["result"] = result
            }.ToJsonString(JsonOut);
        }
        catch (McpMethodNotFoundException ex)
        {
            return SerializeError(idNode.DeepClone(), -32601, ex.Message);
        }
        catch (Exception ex)
        {
            return SerializeError(idNode.DeepClone(), -32603, ex.Message);
        }
    }

    private static JsonObject HandleInitialize() => new()
    {
        ["protocolVersion"] = "2024-11-05",
        ["capabilities"] = new JsonObject
        {
            ["tools"] = new JsonObject { ["listChanged"] = false },
            ["resources"] = new JsonObject { ["subscribe"] = false, ["listChanged"] = false }
        },
        ["serverInfo"] = new JsonObject
        {
            ["name"] = "skylight-mod-manager",
            ["version"] = "1.0.0"
        }
    };

    private static JsonObject HandleToolsList()
    {
        var tools = new JsonArray
        {
            ToolDef("list_mods", "List all mods in priority order (higher priority wins file overrides).",
                Props(new Dictionary<string, (string Type, string Desc)>
                {
                    ["enabledOnly"] = ("boolean", "If true, return only enabled mods.")
                })),
            ToolDef("set_mod_enabled", "Enable or disable a mod by ID or exact name.",
                Props(new Dictionary<string, (string, string)>
                {
                    ["mod"] = ("string", "Mod ID or exact mod name."),
                    ["enabled"] = ("boolean", "True to enable, false to disable.")
                }, "mod", "enabled")),
            ToolDef("set_mod_priority", "Move a mod to a target priority index (higher priority overrides lower priority).",
                Props(new Dictionary<string, (string, string)>
                {
                    ["mod"] = ("string", "Mod ID or exact mod name."),
                    ["priority"] = ("integer", "New zero-based priority index.")
                }, "mod", "priority")),
            ToolDef("inspect_fomod_archive", "Inspect a mod archive for a FOMOD ModuleConfig.xml installer and list its steps, groups, and options.",
                Props(new Dictionary<string, (string, string)>
                {
                    ["archivePath"] = ("string", "Path to the mod archive file.")
                }, "archivePath")),
            ToolDef("install_mod_archive", "Extract and install a Skyrim mod archive (.zip, .7z, .rar) into staging, applying FOMOD options if present.",
                Props(new Dictionary<string, (string, string)>
                {
                    ["archivePath"] = ("string", "Path to the mod archive file."),
                    ["modName"] = ("string", "Optional display name override."),
                    ["fomodSelections"] = ("array", "Optional list of FOMOD option names or IDs to select (defaults to Recommended options).")
                }, "archivePath")),
            ToolDef("analyze_conflicts", "Analyze file overrides across enabled mods and return nodes, edges, and conflicts.",
                Props(new Dictionary<string, (string, string)>
                {
                    ["modFilter"] = ("string", "Optional mod ID or name to filter edges and conflicts.")
                })),
            ToolDef("get_file_winner", "Determine which enabled mod wins a specific Data relative file path.",
                Props(new Dictionary<string, (string, string)>
                {
                    ["relativePath"] = ("string", "Relative path under Skyrim Data (e.g., textures/sky/skyrim.dds).")
                }, "relativePath")),
            ToolDef("list_plugins", "Discover ESM/ESL/ESP plugins with flags, masters, and missing-master warnings.",
                Props(new Dictionary<string, (string, string)>())),
            ToolDef("sort_load_order_loot", "Sort plugins using built-in LOOT topological sorter and master/YAML rules.",
                Props(new Dictionary<string, (string, string)>
                {
                    ["writeFiles"] = ("boolean", "If true, also writes plugins.txt and loadorder.txt.")
                })),
            ToolDef("deploy_mods", "Deploy winning mod files to Skyrim Data (hardlink/copy) and write plugin load order.",
                Props(new Dictionary<string, (string, string)>())),
            ToolDef("purge_mods", "Safely remove all Skylight-deployed files from Skyrim Data.",
                Props(new Dictionary<string, (string, string)>())),
            ToolDef("list_logs", "List discovered SKSE, Papyrus, Crash, and Skylight log files.",
                Props(new Dictionary<string, (string, string)>())),
            ToolDef("read_log", "Read and optionally filter lines from a Skyrim or Skylight log file.",
                Props(new Dictionary<string, (string, string)>
                {
                    ["file"] = ("string", "Log file name or full path."),
                    ["tailLines"] = ("integer", "Max lines from the end (default 200)."),
                    ["severity"] = ("string", "Filter by All, Error, Warning, or Info."),
                    ["search"] = ("string", "Case-insensitive substring filter.")
                }, "file")),
            ToolDef("get_startup_dialogs", "Read captured Skyrim/SKSE Windows startup popup dialogs, any currently open dialogs, and SKSE64 plugin loader errors.",
                Props(new Dictionary<string, (string, string)>())),
            ToolDef("nexus_search_mods", "Search Nexus Mods by keyword (uses Nexus v2 GraphQL; works with free or no API key).",
                Props(new Dictionary<string, (string, string)>
                {
                    ["query"] = ("string", "Search text for mod name (leave empty for top endorsed)."),
                    ["sortBy"] = ("string", "Sort by endorsements, downloads, updatedAt, or createdAt."),
                    ["count"] = ("integer", "Number of results (1-50, default 15).")
                })),
            ToolDef("nexus_get_mod", "Fetch mod metadata and downloadable files from Nexus Mods API (falls back to GraphQL v2 if no API key).",
                Props(new Dictionary<string, (string, string)>
                {
                    ["modId"] = ("integer", "Nexus Mods mod ID.")
                }, "modId")),
            ToolDef("nexus_download_mod", "Download and install a mod from Nexus Mods using either an nxm:// URI or modId+fileId.",
                Props(new Dictionary<string, (string, string)>
                {
                    ["nxmUri"] = ("string", "Optional nxm:// link."),
                    ["modId"] = ("integer", "Nexus mod ID if nxmUri is not given."),
                    ["fileId"] = ("integer", "Nexus file ID if nxmUri is not given.")
                })),
            ToolDef("queue_nexus_downloads", "Queue Nexus Mods files for Skylight's in-app Mini-Browser guided download & auto-install.",
                Props(new Dictionary<string, (string, string)>
                {
                    ["items"] = ("array", "Array of { modId, fileId, modName?, category?, colorHex?, fomodSelections?, notes? }.")
                }, "items")),
            ToolDef("list_download_queue", "List queued Nexus Mods downloads and their statuses.",
                Props(new Dictionary<string, (string, string)>())),
            ToolDef("clear_download_queue", "Clear completed/failed items (or all items) from the Nexus download queue.",
                Props(new Dictionary<string, (string, string)>
                {
                    ["all"] = ("boolean", "If true, clear all items instead of only completed/skipped.")
                })),
            ToolDef("get_hardware_info", "Inspect CPU, GPU, VRAM, RAM, display resolution, and Skyrim drive free space.",
                Props(new Dictionary<string, (string, string)>())),
            ToolDef("read_skyrim_ini", "Read parsed sections and keys from Skyrim.ini, SkyrimPrefs.ini, and SkyrimCustom.ini.",
                Props(new Dictionary<string, (string, string)>())),
            ToolDef("update_skyrim_ini", "Update or add a setting in Skyrim.ini, SkyrimPrefs.ini, or SkyrimCustom.ini.",
                Props(new Dictionary<string, (string, string)>
                {
                    ["fileName"] = ("string", "Skyrim.ini, SkyrimPrefs.ini, or SkyrimCustom.ini."),
                    ["section"] = ("string", "INI section name without brackets (e.g. Display)."),
                    ["key"] = ("string", "Setting key name."),
                    ["value"] = ("string", "Setting value.")
                }, "fileName", "section", "key", "value")),
            ToolDef("export_profile_json", "Export the current mod profile, priorities, and load order as JSON.",
                Props(new Dictionary<string, (string, string)>
                {
                    ["outputPath"] = ("string", "Optional file path to save the exported JSON.")
                })),
            ToolDef("import_profile_json", "Import a Skylight JSON profile from file path or raw JSON string.",
                Props(new Dictionary<string, (string, string)>
                {
                    ["filePath"] = ("string", "Path to JSON profile file."),
                    ["json"] = ("string", "Raw JSON profile string if filePath is omitted."),
                    ["replaceExisting"] = ("boolean", "Replace existing mods instead of merging.")
                })),
            ToolDef("import_from_vortex", "Import mods and load order from Vortex state backup JSON, vortex.deployment.json, or staging folder.",
                Props(new Dictionary<string, (string, string)>
                {
                    ["sourcePath"] = ("string", "Path to Vortex backup JSON, vortex.deployment.json, or staging folder."),
                    ["copyToStaging"] = ("boolean", "Copy files to Skylight staging instead of linking."),
                    ["replaceExisting"] = ("boolean", "Replace existing mods.")
                }, "sourcePath")),
            ToolDef("set_mod_category", "Assign a category name and optional hex color tag (#RRGGBB) to a mod.",
                Props(new Dictionary<string, (string, string)>
                {
                    ["mod"] = ("string", "Mod ID or exact mod name."),
                    ["category"] = ("string", "Category name."),
                    ["colorHex"] = ("string", "Optional hex color like #3B82F6.")
                }, "mod", "category")),
            ToolDef("list_config_checkpoints", "List Git configuration checkpoints (load order, mod list, categories, settings).",
                Props(new Dictionary<string, (string, string)>
                {
                    ["limit"] = ("integer", "Max checkpoints to return (default 50).")
                })),
            ToolDef("create_config_checkpoint", "Create a named Git checkpoint of the current game configuration (load order, mods, rules).",
                Props(new Dictionary<string, (string, string)>
                {
                    ["message"] = ("string", "Checkpoint description.")
                }, "message")),
            ToolDef("diff_config_checkpoint", "Show human-readable and raw Git diff for a configuration checkpoint.",
                Props(new Dictionary<string, (string, string)>
                {
                    ["commitHash"] = ("string", "Full or short Git commit hash.")
                }, "commitHash")),
            ToolDef("revert_config_checkpoint", "Revert game configuration (mods, priorities, load order) to a Git checkpoint.",
                Props(new Dictionary<string, (string, string)>
                {
                    ["commitHash"] = ("string", "Full or short Git commit hash.")
                }, "commitHash")),
            ToolDef("list_profiles", "List all Skylight mod/theme profiles and report which profile is active.",
                Props(new Dictionary<string, (string, string)>())),
            ToolDef("switch_profile", "Switch to an existing Skylight profile, restoring its mod states, priorities, plugin order, and theme.",
                Props(new Dictionary<string, (string, string)>
                {
                    ["profileName"] = ("string", "Name of the target profile.")
                }, "profileName")),
            ToolDef("create_profile", "Create a new Skylight profile with an optional theme and optionally clone the current setup.",
                Props(new Dictionary<string, (string, string)>
                {
                    ["profileName"] = ("string", "Unique name for the new profile."),
                    ["theme"] = ("string", "Optional theme ID (Midnight, Obsidian, Daylight, Dwemer, Nightingale)."),
                    ["copyCurrentSetup"] = ("boolean", "Clone active mods and load order (default true)."),
                    ["switchTo"] = ("boolean", "Immediately switch to the created profile (default true).")
                }, "profileName")),
            ToolDef("set_profile_theme", "Assign a UI theme ID to a specific profile.",
                Props(new Dictionary<string, (string, string)>
                {
                    ["profileName"] = ("string", "Profile name."),
                    ["theme"] = ("string", "Theme ID (Midnight, Obsidian, Daylight, Dwemer, Nightingale).")
                }, "profileName", "theme")),
            ToolDef("diagnose_setup", "Run a full health check across paths, missing staging folders, 254 ESM+ESP slot limits, missing masters, SKSE errors, legacy Vortex files, and pending deploy state.",
                Props(new Dictionary<string, (string, string)>()))
        };

        return new JsonObject { ["tools"] = tools };
    }

    private async Task<JsonObject> HandleToolsCallAsync(JsonObject? paramsObj, CancellationToken cancellationToken)
    {
        var toolName = paramsObj?["name"]?.GetValue<string>()
            ?? throw new InvalidOperationException("Missing tool name.");
        var args = paramsObj["arguments"] as JsonObject ?? new JsonObject();

        var state = await JsonProfileService.LoadWorkspaceAsync(_stateFilePath, cancellationToken);
        await LogService.AppendAppLogAsync(state.Settings, "MCP", $"Tool called: {toolName}", cancellationToken: cancellationToken);

        try
        {
            object payload = toolName switch
            {
                "list_mods" => HandleListMods(state, args),
                "set_mod_enabled" => await HandleSetModEnabledAsync(state, args, cancellationToken),
                "set_mod_priority" => await HandleSetModPriorityAsync(state, args, cancellationToken),
                "inspect_fomod_archive" => HandleInspectFomod(state, args),
                "install_mod_archive" => await HandleInstallArchiveAsync(state, args, cancellationToken),
                "analyze_conflicts" => HandleAnalyzeConflicts(state, args),
                "get_file_winner" => HandleGetFileWinner(state, args),
                "list_plugins" => _lootService.DiscoverPlugins(state.Settings, state.Mods, state.PluginOrder),
                "sort_load_order_loot" => await HandleSortLootAsync(state, args, cancellationToken),
                "deploy_mods" => await HandleDeployAsync(state, cancellationToken),
                "purge_mods" => new { purgedFiles = await _deploymentService.PurgeAsync(state.Settings, cancellationToken) },
                "list_logs" => _logService.DiscoverLogs(state.Settings),
                "read_log" => HandleReadLog(state, args),
                "get_startup_dialogs" => HandleGetStartupDialogs(state),
                "nexus_search_mods" => await HandleNexusSearchAsync(state, args, cancellationToken),
                "nexus_get_mod" => await HandleNexusGetModAsync(state, args, cancellationToken),
                "nexus_download_mod" => await HandleNexusDownloadAsync(state, args, cancellationToken),
                "queue_nexus_downloads" => await HandleQueueDownloadsAsync(state, args, cancellationToken),
                "list_download_queue" => state.DownloadQueue,
                "clear_download_queue" => await HandleClearQueueAsync(state, args, cancellationToken),
                "get_hardware_info" => await SystemOptimizationService.GetHardwareInfoAsync(state.Settings, cancellationToken),
                "read_skyrim_ini" => SystemOptimizationService.ReadSkyrimIniFiles(state.Settings),
                "update_skyrim_ini" => await HandleUpdateIniAsync(state, args, cancellationToken),
                "export_profile_json" => await HandleExportJsonAsync(state, args, cancellationToken),
                "import_profile_json" => await HandleImportJsonAsync(state, args, cancellationToken),
                "import_from_vortex" => await HandleImportVortexAsync(state, args, cancellationToken),
                "set_mod_category" => await HandleSetModCategoryAsync(state, args, cancellationToken),
                "list_config_checkpoints" => await HandleListCheckpointsAsync(state, args, cancellationToken),
                "create_config_checkpoint" => await HandleCreateCheckpointAsync(state, args, cancellationToken),
                "diff_config_checkpoint" => await HandleDiffCheckpointAsync(state, args, cancellationToken),
                "revert_config_checkpoint" => await HandleRevertCheckpointAsync(state, args, cancellationToken),
                "list_profiles" => HandleListProfiles(state),
                "switch_profile" => await HandleSwitchProfileAsync(state, args, cancellationToken),
                "create_profile" => await HandleCreateProfileAsync(state, args, cancellationToken),
                "set_profile_theme" => await HandleSetProfileThemeAsync(state, args, cancellationToken),
                "diagnose_setup" => await HandleDiagnoseSetupAsync(state, cancellationToken),
                _ => throw new InvalidOperationException($"Unknown tool: {toolName}")
            };

            return ToolTextResult(JsonSerializer.Serialize(payload, PrettyOut), isError: false);
        }
        catch (Exception ex)
        {
            await LogService.AppendAppLogAsync(state.Settings, "MCP", $"Tool '{toolName}' failed: {ex.Message}", "ERROR", cancellationToken);
            return ToolTextResult(ex.Message, isError: true);
        }
    }

    private static object HandleListMods(SkylightWorkspaceState state, JsonObject args)
    {
        bool enabledOnly = args["enabledOnly"]?.GetValue<bool>() ?? false;
        var mods = state.Mods
            .Where(m => !enabledOnly || m.Enabled)
            .OrderBy(m => m.Priority)
            .ToList();
        return new { count = mods.Count, mods };
    }

    private async Task<object> HandleSetModEnabledAsync(SkylightWorkspaceState state, JsonObject args, CancellationToken ct)
    {
        var key = RequireString(args, "mod");
        bool enabled = args["enabled"]?.GetValue<bool>() ?? throw new InvalidOperationException("Missing 'enabled'.");
        var mod = FindMod(state, key);
        mod.Enabled = enabled;
        await JsonProfileService.SaveWorkspaceAsync(state, _stateFilePath, ct);
        return mod;
    }

    private async Task<object> HandleSetModPriorityAsync(SkylightWorkspaceState state, JsonObject args, CancellationToken ct)
    {
        var key = RequireString(args, "mod");
        int targetPriority = args["priority"]?.GetValue<int>() ?? throw new InvalidOperationException("Missing 'priority'.");
        var mod = FindMod(state, key);

        var ordered = state.Mods.OrderBy(m => m.Priority).ToList();
        ordered.Remove(mod);
        int clamped = Math.Clamp(targetPriority, 0, ordered.Count);
        ordered.Insert(clamped, mod);
        for (int i = 0; i < ordered.Count; i++)
            ordered[i].Priority = i;

        state.Mods = ordered;
        await JsonProfileService.SaveWorkspaceAsync(state, _stateFilePath, ct);
        return new { mod.Id, mod.Name, mod.Priority };
    }

    private object HandleInspectFomod(SkylightWorkspaceState state, JsonObject args)
    {
        var archivePath = RequireString(args, "archivePath");
        using var prepared = ArchiveInstaller.PrepareArchive(archivePath, state.Settings.StagingPath);
        if (prepared.FomodPackage == null)
            return new { hasFomod = false, archivePath };

        var plugins = _lootService.DiscoverPlugins(state.Settings, state.Mods, state.PluginOrder);
        var env = new FomodEnvironmentContext(state.Settings, plugins);
        var recommended = FomodService.GetRecommendedSelections(prepared.FomodPackage, env);

        return new
        {
            hasFomod = true,
            prepared.FomodPackage.ModuleName,
            prepared.FomodPackage.Version,
            prepared.FomodPackage.Author,
            steps = prepared.FomodPackage.Steps.Select(s => new
            {
                s.Name,
                groups = s.Groups.Select(g => new
                {
                    g.Name,
                    type = g.Type.ToString(),
                    options = g.Plugins.Select(p => new
                    {
                        p.Id,
                        p.Name,
                        p.Description,
                        defaultType = p.DefaultType.ToString(),
                        recommended = recommended.Contains(p.Id)
                    })
                })
            })
        };
    }

    private async Task<object> HandleInstallArchiveAsync(SkylightWorkspaceState state, JsonObject args, CancellationToken ct)
    {
        var archivePath = RequireString(args, "archivePath");
        var modName = args["modName"]?.GetValue<string>();
        var plugins = _lootService.DiscoverPlugins(state.Settings, state.Mods, state.PluginOrder);
        var env = new FomodEnvironmentContext(state.Settings, plugins);

        using var prepared = ArchiveInstaller.PrepareArchive(archivePath, state.Settings.StagingPath);
        IReadOnlySet<string>? selectedIds = null;

        if (prepared.FomodPackage != null && args["fomodSelections"] is JsonArray arr && arr.Count > 0)
        {
            var wanted = arr.Select(n => n?.GetValue<string>() ?? string.Empty)
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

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
            selectedIds = resolved;
        }

        int nextPriority = state.Mods.Count > 0 ? state.Mods.Max(m => m.Priority) + 1 : 0;
        var mod = ArchiveInstaller.CommitPreparedInstall(
            prepared,
            state.Settings.StagingPath,
            nextPriority,
            selectedIds,
            env,
            modName);

        state.Mods.Add(mod);
        await JsonProfileService.SaveWorkspaceAsync(state, _stateFilePath, ct);
        return mod;
    }

    private static object HandleAnalyzeConflicts(SkylightWorkspaceState state, JsonObject args)
    {
        var graph = ConflictAnalyzer.Analyze(state.Mods);
        var filter = args["modFilter"]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(filter))
            return graph;

        var matchingIds = graph.Nodes
            .Where(n => n.ModId.Equals(filter, StringComparison.OrdinalIgnoreCase) ||
                        n.ModName.Contains(filter, StringComparison.OrdinalIgnoreCase))
            .Select(n => n.ModId)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        return new OverrideGraph
        {
            Nodes = graph.Nodes.Where(n => matchingIds.Contains(n.ModId)).ToList(),
            Edges = graph.Edges.Where(e => matchingIds.Contains(e.WinnerModId) || matchingIds.Contains(e.LoserModId)).ToList(),
            Conflicts = graph.Conflicts.Where(c => matchingIds.Contains(c.WinnerModId) || c.LoserModIds.Any(matchingIds.Contains)).ToList()
        };
    }

    private static object HandleGetFileWinner(SkylightWorkspaceState state, JsonObject args)
    {
        var rel = RequireString(args, "relativePath");
        var conflict = ConflictAnalyzer.GetFileWinner(state.Mods, rel);
        return conflict ?? (object)new { relativePath = rel, found = false };
    }

    private async Task<object> HandleSortLootAsync(SkylightWorkspaceState state, JsonObject args, CancellationToken ct)
    {
        var plugins = _lootService.DiscoverPlugins(state.Settings, state.Mods, state.PluginOrder);
        var sorted = _lootService.SortPlugins(plugins, state.LootCustomRules, state.Settings.LootMasterlistPath);
        state.PluginOrder = sorted.SortedPlugins.Select(p => new PluginLoadEntry
        {
            FileName = p.FileName,
            Enabled = p.Enabled,
            LoadOrder = p.LoadOrder
        }).ToList();

        await JsonProfileService.SaveWorkspaceAsync(state, _stateFilePath, ct);

        bool writeFiles = args["writeFiles"]?.GetValue<bool>() ?? false;
        if (writeFiles)
            await _deploymentService.WriteLoadOrderFilesAsync(state.Settings, sorted.SortedPlugins, ct);

        return sorted;
    }

    private async Task<object> HandleDeployAsync(SkylightWorkspaceState state, CancellationToken ct)
    {
        var plugins = await _lootService.DiscoverPluginsAsync(state.Settings, state.Mods, state.PluginOrder, ct);
        var result = await _deploymentService.DeployAsync(state.Settings, state.Mods, plugins, ct);
        GitCheckpointInfo? checkpoint = null;
        if (state.Settings.AutoGitCheckpointOnDeploy && await GitCheckpointService.IsGitAvailableAsync(ct))
        {
            var msg = $"Deploy: {state.Mods.Count} mods ({state.Mods.Count(m => m.Enabled)} enabled), {plugins.Count} plugins";
            checkpoint = await _gitService.CreateCheckpointAsync(state, plugins, msg, allowEmpty: false, ct);
        }
        return new { deployment = result, checkpoint };
    }

    private async Task<object> HandleSetModCategoryAsync(SkylightWorkspaceState state, JsonObject args, CancellationToken ct)
    {
        var key = RequireString(args, "mod");
        var category = RequireString(args, "category");
        var colorHex = args["colorHex"]?.GetValue<string>();
        var mod = FindMod(state, key);
        mod.Category = category;
        if (!string.IsNullOrWhiteSpace(colorHex))
            mod.ColorHex = colorHex;
        await JsonProfileService.SaveWorkspaceAsync(state, _stateFilePath, ct);
        return mod;
    }

    private async Task<object> HandleListCheckpointsAsync(SkylightWorkspaceState state, JsonObject args, CancellationToken ct)
    {
        int limit = args["limit"]?.GetValue<int>() ?? 50;
        return await _gitService.GetCheckpointsAsync(state.Settings, limit, ct);
    }

    private async Task<object> HandleCreateCheckpointAsync(SkylightWorkspaceState state, JsonObject args, CancellationToken ct)
    {
        var msg = RequireString(args, "message");
        var plugins = await _lootService.DiscoverPluginsAsync(state.Settings, state.Mods, state.PluginOrder, ct);
        return await _gitService.CreateCheckpointAsync(state, plugins, msg, allowEmpty: true, ct)
            ?? throw new InvalidOperationException("Failed to create Git checkpoint.");
    }

    private async Task<object> HandleDiffCheckpointAsync(SkylightWorkspaceState state, JsonObject args, CancellationToken ct)
    {
        var hash = RequireString(args, "commitHash");
        return await _gitService.GetCheckpointDiffAsync(state.Settings, hash, ct);
    }

    private async Task<object> HandleRevertCheckpointAsync(SkylightWorkspaceState state, JsonObject args, CancellationToken ct)
    {
        var hash = RequireString(args, "commitHash");
        var currentPlugins = await _lootService.DiscoverPluginsAsync(state.Settings, state.Mods, state.PluginOrder, ct);
        var cp = await _gitService.RevertToCheckpointAsync(state, hash, currentPlugins, ct);
        await JsonProfileService.SaveWorkspaceAsync(state, _stateFilePath, ct);
        var restoredPlugins = await _lootService.DiscoverPluginsAsync(state.Settings, state.Mods, state.PluginOrder, ct);
        await _deploymentService.WriteLoadOrderFilesAsync(state.Settings, restoredPlugins, ct);
        return new { revertedTo = hash, newCheckpoint = cp, modCount = state.Mods.Count };
    }

    private static object HandleGetStartupDialogs(SkylightWorkspaceState state) => new
    {
        activeDialogsOnScreen = StartupDiagnosticsService.ScanActiveStartupDialogs(),
        recordedDialogs = StartupDiagnosticsService.ReadStartupDialogs(state.Settings),
        skseStatus = StartupDiagnosticsService.AnalyzeSksePluginStatus(state.Settings)
    };

    private object HandleReadLog(SkylightWorkspaceState state, JsonObject args)
    {
        var file = RequireString(args, "file");
        var tail = args["tailLines"]?.GetValue<int>() ?? 200;
        var severity = args["severity"]?.GetValue<string>();
        var search = args["search"]?.GetValue<string>();

        string resolvedPath = file;
        if (!File.Exists(resolvedPath))
        {
            var match = _logService.DiscoverLogs(state.Settings)
                .FirstOrDefault(l => l.Name.Equals(file, StringComparison.OrdinalIgnoreCase));
            if (match != null)
                resolvedPath = match.FullPath;
        }

        if (!File.Exists(resolvedPath))
            throw new FileNotFoundException($"Log file not found: {file}");

        var lines = _logService.ReadLog(resolvedPath, tail, search, severity);
        return new { file = resolvedPath, lineCount = lines.Count, lines };
    }

    private static async Task<object> HandleNexusSearchAsync(SkylightWorkspaceState state, JsonObject args, CancellationToken ct)
    {
        var query = args["query"]?.GetValue<string>() ?? string.Empty;
        var sortBy = args["sortBy"]?.GetValue<string>() ?? "endorsements";
        int count = args["count"]?.GetValue<int>() ?? 15;

        using var client = new NexusModsClient();
        var (mods, total) = await client.SearchModsAsync(query, state.Settings.GameDomain, sortBy, count, 0, state.Settings.NexusApiKey, ct);
        return new { totalCount = total, returned = mods.Count, mods };
    }

    private static async Task<object> HandleNexusGetModAsync(SkylightWorkspaceState state, JsonObject args, CancellationToken ct)
    {
        long modId = args["modId"]?.GetValue<long>() ?? throw new InvalidOperationException("Missing 'modId'.");
        using var client = new NexusModsClient();

        if (!string.IsNullOrWhiteSpace(state.Settings.NexusApiKey))
        {
            var mod = await client.GetModInfoAsync(state.Settings.NexusApiKey, state.Settings.GameDomain, modId, ct);
            var files = await client.GetModFilesAsync(state.Settings.NexusApiKey, state.Settings.GameDomain, modId, ct);
            return new { mod, files };
        }

        var gFiles = await client.GetModFilesGraphQlAsync(modId, state.Settings.GameDomain, ct);
        return new { modId, note = "Fetched via Nexus GraphQL v2 (set NexusApiKey in Settings for full metadata).", files = gFiles };
    }

    private async Task<object> HandleQueueDownloadsAsync(SkylightWorkspaceState state, JsonObject args, CancellationToken ct)
    {
        var itemsArr = args["items"]?.AsArray() ?? throw new InvalidOperationException("Missing 'items' array.");
        var added = new List<QueuedNexusDownload>();

        foreach (var node in itemsArr)
        {
            if (node is not JsonObject obj)
                continue;

            long modId = obj["modId"]?.GetValue<long>() ?? throw new InvalidOperationException("Each queued item needs 'modId'.");
            long fileId = obj["fileId"]?.GetValue<long>() ?? 0;
            var modName = obj["modName"]?.GetValue<string>() ?? $"Mod #{modId}";
            var category = obj["category"]?.GetValue<string>();
            var colorHex = obj["colorHex"]?.GetValue<string>();
            var notes = obj["notes"]?.GetValue<string>();
            var fomodSelections = new List<string>();
            if (obj["fomodSelections"] is JsonArray fArr)
            {
                foreach (var fn in fArr)
                {
                    var s = fn?.GetValue<string>();
                    if (!string.IsNullOrWhiteSpace(s))
                        fomodSelections.Add(s);
                }
            }

            var existing = state.DownloadQueue.FirstOrDefault(q => q.ModId == modId && q.FileId == fileId && q.Status == "Pending");
            if (existing != null)
                continue;

            var qItem = new QueuedNexusDownload
            {
                GameDomain = state.Settings.GameDomain,
                ModId = modId,
                FileId = fileId,
                ModName = modName,
                Category = category,
                ColorHex = colorHex,
                FomodSelections = fomodSelections,
                Notes = notes,
                Status = "Pending"
            };
            state.DownloadQueue.Add(qItem);
            added.Add(qItem);
        }

        await JsonProfileService.SaveWorkspaceAsync(state, _stateFilePath, ct);
        return new { queuedCount = added.Count, totalQueue = state.DownloadQueue.Count, added };
    }

    private async Task<object> HandleClearQueueAsync(SkylightWorkspaceState state, JsonObject args, CancellationToken ct)
    {
        bool all = args["all"]?.GetValue<bool>() ?? false;
        int removed = all
            ? state.DownloadQueue.Count
            : state.DownloadQueue.RemoveAll(q => q.Status is "Completed" or "Skipped");
        if (all)
            state.DownloadQueue.Clear();

        await JsonProfileService.SaveWorkspaceAsync(state, _stateFilePath, ct);
        return new { removed, remaining = state.DownloadQueue.Count };
    }

    private static async Task<object> HandleUpdateIniAsync(SkylightWorkspaceState state, JsonObject args, CancellationToken ct)
    {
        var fileName = RequireString(args, "fileName");
        var section = RequireString(args, "section");
        var key = RequireString(args, "key");
        var value = RequireString(args, "value");
        var path = await SystemOptimizationService.UpdateSkyrimIniSettingAsync(state.Settings, fileName, section, key, value, ct);
        return new { updated = true, path, section, key, value };
    }

    private async Task<object> HandleNexusDownloadAsync(SkylightWorkspaceState state, JsonObject args, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(state.Settings.NexusApiKey))
            throw new InvalidOperationException("Nexus API key is not configured in Settings.");

        var nxmUri = args["nxmUri"]?.GetValue<string>();
        string domain = state.Settings.GameDomain;
        long modId;
        long fileId;
        string? key = null;
        long? expires = null;

        if (!string.IsNullOrWhiteSpace(nxmUri))
        {
            var parsed = NexusModsClient.ParseNxmUri(nxmUri)
                ?? throw new InvalidOperationException("Invalid nxm:// URI.");
            domain = parsed.GameDomain;
            modId = parsed.ModId;
            fileId = parsed.FileId;
            key = parsed.Key;
            expires = parsed.Expires;
        }
        else
        {
            modId = args["modId"]?.GetValue<long>() ?? throw new InvalidOperationException("Provide nxmUri or modId.");
            fileId = args["fileId"]?.GetValue<long>() ?? throw new InvalidOperationException("Provide nxmUri or fileId.");
        }

        using var client = new NexusModsClient();
        var info = await client.GetModInfoAsync(state.Settings.NexusApiKey, domain, modId, ct);
        var links = await client.GetDownloadLinksAsync(state.Settings.NexusApiKey, domain, modId, fileId, key, expires, ct);
        if (links.Count == 0)
            throw new InvalidOperationException("No download links returned by Nexus Mods.");

        var downloadedPath = await client.DownloadFileAsync(links[0].Uri, state.Settings.DownloadsPath, cancellationToken: ct);
        int nextPriority = state.Mods.Count > 0 ? state.Mods.Max(m => m.Priority) + 1 : 0;
        var installed = ArchiveInstaller.InstallArchive(downloadedPath, state.Settings.StagingPath, nextPriority, info.Name, modId, fileId);
        installed.Author ??= info.Author;
        if (!string.IsNullOrWhiteSpace(info.Version))
            installed.Version = info.Version;

        state.Mods.Add(installed);
        await JsonProfileService.SaveWorkspaceAsync(state, _stateFilePath, ct);
        return new { downloadedPath, installed };
    }

    private async Task<object> HandleExportJsonAsync(SkylightWorkspaceState state, JsonObject args, CancellationToken ct)
    {
        var plugins = _lootService.DiscoverPlugins(state.Settings, state.Mods, state.PluginOrder);
        var json = JsonProfileService.ExportProfileToJson(state, plugins);
        var outputPath = args["outputPath"]?.GetValue<string>();
        if (!string.IsNullOrWhiteSpace(outputPath))
        {
            await JsonProfileService.ExportProfileToFileAsync(state, outputPath, plugins, cancellationToken: ct);
            return new { exportedTo = outputPath, modCount = state.Mods.Count, pluginCount = plugins.Count };
        }

        return JsonNode.Parse(json)!;
    }

    private async Task<object> HandleImportJsonAsync(SkylightWorkspaceState state, JsonObject args, CancellationToken ct)
    {
        var filePath = args["filePath"]?.GetValue<string>();
        var rawJson = args["json"]?.GetValue<string>();
        bool replace = args["replaceExisting"]?.GetValue<bool>() ?? true;

        ModProfileDocument profile;
        if (!string.IsNullOrWhiteSpace(filePath))
            profile = await JsonProfileService.ImportProfileFromFileAsync(filePath, ct);
        else if (!string.IsNullOrWhiteSpace(rawJson))
            profile = JsonProfileService.ImportProfileFromJson(rawJson);
        else
            throw new InvalidOperationException("Provide either 'filePath' or 'json'.");

        var summary = JsonProfileService.ApplyImportedProfile(state, profile, replace);
        await JsonProfileService.SaveWorkspaceAsync(state, _stateFilePath, ct);
        return new
        {
            importedMods = summary.ImportedMods,
            importedPlugins = summary.ImportedPlugins,
            missingSourcePaths = summary.MissingSourcePaths
        };
    }

    private async Task<object> HandleImportVortexAsync(SkylightWorkspaceState state, JsonObject args, CancellationToken ct)
    {
        var sourcePath = RequireString(args, "sourcePath");
        bool copy = args["copyToStaging"]?.GetValue<bool>() ?? false;
        bool replace = args["replaceExisting"]?.GetValue<bool>() ?? false;

        var result = await VortexImporter.ImportIntoWorkspaceAsync(sourcePath, state, copy, replace, ct);
        await JsonProfileService.SaveWorkspaceAsync(state, _stateFilePath, ct);
        return new
        {
            result.SourceKind,
            result.SourcePath,
            importedMods = result.Mods.Count,
            importedPlugins = result.Plugins.Count,
            result.Warnings
        };
    }

    private static object HandleListProfiles(SkylightWorkspaceState state)
    {
        JsonProfileService.EnsureDefaultProfile(state);
        return new
        {
            activeProfile = state.ActiveProfileName,
            activeTheme = state.Settings.Theme,
            profiles = state.Profiles.Select(p => new
            {
                p.Name,
                p.Theme,
                isActive = p.Name.Equals(state.ActiveProfileName, StringComparison.OrdinalIgnoreCase),
                enabledMods = p.ModStates.Count(m => m.Enabled),
                totalModsTracked = p.ModStates.Count,
                pluginsTracked = p.PluginOrder.Count,
                p.UpdatedAtUtc
            }).ToList()
        };
    }

    private async Task<object> HandleSwitchProfileAsync(SkylightWorkspaceState state, JsonObject args, CancellationToken ct)
    {
        var name = RequireString(args, "profileName");
        var switched = JsonProfileService.SwitchProfile(state, name);
        await JsonProfileService.SaveWorkspaceAsync(state, _stateFilePath, ct);
        return new { activeProfile = state.ActiveProfileName, theme = switched.Theme, enabledMods = state.Mods.Count(m => m.Enabled) };
    }

    private async Task<object> HandleCreateProfileAsync(SkylightWorkspaceState state, JsonObject args, CancellationToken ct)
    {
        var name = RequireString(args, "profileName");
        var theme = args["theme"]?.GetValue<string>();
        bool copy = args["copyCurrentSetup"]?.GetValue<bool>() ?? true;
        bool switchTo = args["switchTo"]?.GetValue<bool>() ?? true;
        var created = JsonProfileService.CreateProfile(state, name, theme, copy, switchTo);
        await JsonProfileService.SaveWorkspaceAsync(state, _stateFilePath, ct);
        return new { created.Name, created.Theme, activeProfile = state.ActiveProfileName };
    }

    private async Task<object> HandleSetProfileThemeAsync(SkylightWorkspaceState state, JsonObject args, CancellationToken ct)
    {
        var name = RequireString(args, "profileName");
        var theme = RequireString(args, "theme");
        JsonProfileService.SetProfileTheme(state, name, theme);
        await JsonProfileService.SaveWorkspaceAsync(state, _stateFilePath, ct);
        return new { profile = name, theme, activeTheme = state.Settings.Theme };
    }

    private async Task<object> HandleDiagnoseSetupAsync(SkylightWorkspaceState state, CancellationToken ct)
    {
        var plugins = await _lootService.DiscoverPluginsAsync(state.Settings, state.Mods, state.PluginOrder, ct);
        var slots = LootService.ComputePluginSlots(plugins);
        var conflicts = await ConflictAnalyzer.AnalyzeAsync(state.Mods, includeDisabledNodes: false, ct);
        var skse = StartupDiagnosticsService.AnalyzeSksePluginStatus(state.Settings);
        var missingModDirs = state.Mods
            .Where(m => m.Enabled && (string.IsNullOrWhiteSpace(m.SourcePath) || !Directory.Exists(m.SourcePath)))
            .Select(m => new { m.Id, m.Name, m.SourcePath })
            .ToList();

        var missingMasterPlugins = plugins
            .Where(p => p.Enabled && p.MissingMasters.Count > 0)
            .Select(p => new { p.FileName, p.MissingMasters })
            .ToList();

        bool hasLegacyVortex = !string.IsNullOrWhiteSpace(state.Settings.GameDataPath) &&
                               File.Exists(Path.Combine(state.Settings.GameDataPath, "vortex.deployment.json"));
        bool deployPending = DeploymentService.HasPendingDeploymentChanges(state.Settings, state.Mods, plugins);

        var issues = new List<string>();
        if (string.IsNullOrWhiteSpace(state.Settings.GamePath) || !Directory.Exists(state.Settings.GamePath))
            issues.Add("Skyrim SE game folder is missing or does not exist.");
        if (missingModDirs.Count > 0)
            issues.Add($"{missingModDirs.Count} enabled mod(s) have missing staging folders on disk.");
        if (slots.IsOverRegularSlotLimit)
            issues.Add($"Active regular ESM+ESP count ({slots.RegularActiveCount}) exceeds Skyrim's 254 slot cap.");
        if (missingMasterPlugins.Count > 0)
            issues.Add($"{missingMasterPlugins.Count} active plugin(s) are missing required masters.");
        if (skse.FailedPlugins.Count > 0)
            issues.Add($"{skse.FailedPlugins.Count} SKSE DLL plugin failure(s) recorded in skse64.log.");
        if (hasLegacyVortex)
            issues.Add("Legacy Data\\vortex.deployment.json detected (will auto-clean on next Deploy).");

        return new
        {
            healthy = issues.Count == 0,
            issues,
            activeProfile = state.ActiveProfileName,
            deployPending,
            hasLegacyVortexManifest = hasLegacyVortex,
            paths = new
            {
                gamePathExists = !string.IsNullOrWhiteSpace(state.Settings.GamePath) && Directory.Exists(state.Settings.GamePath),
                stagingExists = !string.IsNullOrWhiteSpace(state.Settings.StagingPath) && Directory.Exists(state.Settings.StagingPath),
                appDataExists = !string.IsNullOrWhiteSpace(state.Settings.AppDataLocalPath) && Directory.Exists(state.Settings.AppDataLocalPath),
                lootConfigured = !string.IsNullOrWhiteSpace(state.Settings.LootExecutablePath) && File.Exists(state.Settings.LootExecutablePath)
            },
            pluginSlots = new
            {
                regularActive = slots.RegularActiveCount,
                regularLimit = 254,
                lightActive = slots.LightActiveCount,
                lightLimit = 4096,
                overLimit = slots.IsOverRegularSlotLimit || slots.IsOverLightSlotLimit,
                missingMasterPlugins
            },
            missingModDirs,
            conflictCount = conflicts.Conflicts.Count,
            skseFailedPlugins = skse.FailedPlugins
        };
    }

    private static JsonObject HandleResourcesList() => new()
    {
        ["resources"] = new JsonArray
        {
            ResourceDef("skylight://mods", "Mods List", "application/json", "Installed mods in priority order."),
            ResourceDef("skylight://conflicts", "Override Graph", "application/json", "File override graph and conflicts."),
            ResourceDef("skylight://plugins", "Plugin Load Order", "application/json", "Discovered ESM/ESL/ESP plugins."),
            ResourceDef("skylight://logs", "Discovered Logs", "application/json", "SKSE, Papyrus, Crash, and Skylight logs."),
            ResourceDef("skylight://profiles", "Profiles", "application/json", "Saved Skylight mod & theme profiles.")
        }
    };

    private async Task<JsonObject> HandleResourcesReadAsync(JsonObject? paramsObj, CancellationToken ct)
    {
        var uri = paramsObj?["uri"]?.GetValue<string>()
            ?? throw new InvalidOperationException("Missing resource uri.");

        var state = await JsonProfileService.LoadWorkspaceAsync(_stateFilePath, ct);
        string text = uri switch
        {
            "skylight://mods" => JsonSerializer.Serialize(state.Mods.OrderBy(m => m.Priority), PrettyOut),
            "skylight://conflicts" => JsonSerializer.Serialize(ConflictAnalyzer.Analyze(state.Mods), PrettyOut),
            "skylight://plugins" => JsonSerializer.Serialize(_lootService.DiscoverPlugins(state.Settings, state.Mods, state.PluginOrder), PrettyOut),
            "skylight://logs" => JsonSerializer.Serialize(_logService.DiscoverLogs(state.Settings), PrettyOut),
            "skylight://profiles" => JsonSerializer.Serialize(HandleListProfiles(state), PrettyOut),
            _ => throw new InvalidOperationException($"Unknown resource URI: {uri}")
        };

        return new JsonObject
        {
            ["contents"] = new JsonArray
            {
                new JsonObject
                {
                    ["uri"] = uri,
                    ["mimeType"] = "application/json",
                    ["text"] = text
                }
            }
        };
    }

    private static ModEntry FindMod(SkylightWorkspaceState state, string key) =>
        state.Mods.FirstOrDefault(m =>
            m.Id.Equals(key, StringComparison.OrdinalIgnoreCase) ||
            m.Name.Equals(key, StringComparison.OrdinalIgnoreCase))
        ?? throw new InvalidOperationException($"Mod not found: {key}");

    private static string RequireString(JsonObject args, string key) =>
        args[key]?.GetValue<string>() is { Length: > 0 } val
            ? val
            : throw new InvalidOperationException($"Missing required argument '{key}'.");

    private static JsonObject ToolTextResult(string text, bool isError) => new()
    {
        ["isError"] = isError,
        ["content"] = new JsonArray
        {
            new JsonObject
            {
                ["type"] = "text",
                ["text"] = text
            }
        }
    };

    private static JsonObject ToolDef(string name, string description, JsonObject inputSchema) => new()
    {
        ["name"] = name,
        ["description"] = description,
        ["inputSchema"] = inputSchema
    };

    private static JsonObject Props(Dictionary<string, (string Type, string Desc)> fields, params string[] required)
    {
        var properties = new JsonObject();
        foreach (var (k, v) in fields)
        {
            properties[k] = new JsonObject
            {
                ["type"] = v.Type,
                ["description"] = v.Desc
            };
        }

        var schema = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = properties
        };

        if (required.Length > 0)
        {
            var reqArr = new JsonArray();
            foreach (var r in required)
                reqArr.Add(r);
            schema["required"] = reqArr;
        }

        return schema;
    }

    private static JsonObject ResourceDef(string uri, string name, string mimeType, string description) => new()
    {
        ["uri"] = uri,
        ["name"] = name,
        ["mimeType"] = mimeType,
        ["description"] = description
    };

    private static string SerializeError(JsonNode? id, int code, string message) => new JsonObject
    {
        ["jsonrpc"] = "2.0",
        ["id"] = id,
        ["error"] = new JsonObject
        {
            ["code"] = code,
            ["message"] = message
        }
    }.ToJsonString(JsonOut);

    private sealed class McpMethodNotFoundException : Exception
    {
        public McpMethodNotFoundException(string message) : base(message) { }
    }
}
