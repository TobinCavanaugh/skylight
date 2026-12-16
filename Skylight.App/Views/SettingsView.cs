using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Goo;
using Goo.Widgets;
using Skylight.App.Services;
using Skylight.Core.Models;
using Skylight.Core.Services;

namespace Skylight.App.Views;

public sealed class SettingsView : Cell<GooUiContext>
{
    private bool _initialized;
    private string _gamePath = string.Empty;
    private string _stagingPath = string.Empty;
    private string _downloadsPath = string.Empty;
    private string _appDataPath = string.Empty;
    private string _myGamesPath = string.Empty;
    private string _lootExe = string.Empty;
    private string _deployMethod = "hardlink";
    private string _nexusKey = string.Empty;
    private string _nexusStatus = string.Empty;
    private string _mcpStatus = "Ready.";

    protected override Blob Build()
    {
        var ui = Props;
        var s = ui.Controller.State.Settings;
        var p = GooThemeService.Current;

        if (!_initialized)
        {
            _initialized = true;
            _gamePath = s.GamePath;
            _stagingPath = s.StagingPath;
            _downloadsPath = s.DownloadsPath;
            _appDataPath = s.AppDataLocalPath;
            _myGamesPath = s.MyGamesPath;
            _lootExe = s.LootExecutablePath ?? string.Empty;
            _deployMethod = s.DeploymentMethod == DeploymentMethod.Hardlink ? "hardlink" : "copy";
            _nexusKey = s.NexusApiKey ?? string.Empty;
        }

        // Theme cards
        var themeCards = new List<Blob>();
        foreach (var theme in GooThemeService.BuiltInThemes)
        {
            bool selected = string.Equals(theme.Id, GooThemeService.Current.Id, StringComparison.OrdinalIgnoreCase);
            var capturedId = theme.Id;
            themeCards.Add(SkylightUi.Tip(
                new Container
                {
                    DefaultStyle = new Style
                    {
                        Width = 166,
                        Padding = new Edges(9, 10),
                        BackgroundColor = theme.Card,
                        BorderColor = selected ? theme.Accent : theme.Border,
                        BorderWidth = selected ? 2 : 1,
                        BorderRadius = 8,
                        Cursor = Cursor.Pointer
                    },
                    OnClick = (Action)(() => _ = SelectThemeAsync(capturedId)),
                    Children =
                    [
                        new Column
                        {
                            Gap = 6,
                            Children =
                            [
                                new Row
                                {
                                    Height = 24,
                                    Width = Length.Percent(100),
                                    Children =
                                    [
                                        new Container { DefaultStyle = new Style { Flex = 1, Height = 24, BackgroundColor = theme.Surface, BorderTopLeftRadius = 4, BorderBottomLeftRadius = 4 } },
                                        new Container { DefaultStyle = new Style { Flex = 1, Height = 24, BackgroundColor = theme.Card } },
                                        new Container { DefaultStyle = new Style { Width = 14, Height = 24, BackgroundColor = theme.Accent, BorderTopRightRadius = 4, BorderBottomRightRadius = 4 } }
                                    ]
                                },
                                new Text { Content = theme.DisplayName, FontSize = 12.5, FontWeight = 600, Color = theme.TextPrimary },
                                new Text { Content = theme.IsLight ? "Light theme" : "Dark theme", FontSize = 11, Color = theme.TextSecondary }
                            ]
                        }
                    ]
                },
                $"Apply {theme.DisplayName} theme to profile '{ui.Controller.State.ActiveProfileName}'"));
        }

        var mcpSnippet = BuildMcpSnippet();

        return new Container
        {
            DefaultStyle = new Style
            {
                Width = Length.Percent(100),
                Height = Length.Percent(100),
                OverflowY = Overflow.Scroll,
                Padding = new Edges(16, 16, 14, 16)
            },
            Children =
            [
                new Column
                {
                    Gap = 12,
                    MaxWidth = 960,
                    Width = Length.Percent(100),
                    Children =
                    [
                        SkylightUi.PageHeader(
                            p,
                            "Settings, Themes & MCP",
                            "Customize per-profile appearance, Skyrim paths, Nexus Mods integration, and MCP config.",
                            $"Profile: {ui.Controller.State.ActiveProfileName}",
                            SkylightUi.Tip(
                                new ActionButton("Save Settings", (Action)(() => _ = SaveSettingsAsync()), ButtonVariant.Primary),
                                "Save Skyrim folders, deploy method, and API key settings")),

                        SkylightUi.PanelCard(
                            p,
                            $"Appearance & Color Theme ({ui.Controller.State.ActiveProfileName})",
                            "Applies immediately and saves to the active profile so each profile can have its own look.",
                            new Row { Gap = 8, FlexWrap = FlexWrap.Wrap, Children = themeCards },
                            headerAction: new Row
                            {
                                Gap = 10,
                                AlignItems = AlignItems.Center,
                                Children =
                                [
                                    SkylightUi.Tip(
                                        new ActionButton("Manage Profiles...", (Action)(() => { ui.ProfileManagerOpen = true; ui.NotifyChanged(); }), ButtonVariant.Outline) { Density = Density.Compact },
                                        "Create profiles and customize themes per profile"),
                                    SkylightUi.Tip(
                                        new Checkbox
                                        {
                                            Value = s.CompactSidebar,
                                            Label = "Always compact rail",
                                            Density = Density.Compact,
                                            OnChange = (Action<bool>)(v => _ = ToggleCompactRailAsync(v))
                                        },
                                        "Keep the left navigation rail collapsed to icons at all window sizes")
                                ]
                            },
                            maxWidth: 960),

                        SkylightUi.PanelCard(
                            p,
                            "Skyrim & Tool Paths",
                            null,
                            new Column
                            {
                                Gap = 8,
                                Width = Length.Percent(100),
                                Children =
                                [
                                    PathRow(p, "Skyrim SE Folder", _gamePath, v => { _gamePath = v; Rebuild(); },
                                        SkylightUi.Tip(new ActionButton("Detect", (Action)AutoDetectGame, ButtonVariant.Outline) { Density = Density.Compact }, "Auto-detect Skyrim Special Edition installation from Steam / Registry"),
                                        SkylightUi.Tip(new ActionButton("Browse", (Action)(() => _ = BrowseFolderAsync("Select Skyrim SE Folder", v => _gamePath = v)), ButtonVariant.Outline) { Density = Density.Compact }, "Select the folder containing SkyrimSE.exe")),
                                    PathRow(p, "Mod Staging", _stagingPath, v => { _stagingPath = v; Rebuild(); },
                                        SkylightUi.Tip(new ActionButton("Browse", (Action)(() => _ = BrowseFolderAsync("Select Staging Folder", v => _stagingPath = v)), ButtonVariant.Outline) { Density = Density.Compact }, "Folder where Skylight extracts installed mod archives")),
                                    PathRow(p, "Downloads", _downloadsPath, v => { _downloadsPath = v; Rebuild(); },
                                        SkylightUi.Tip(new ActionButton("Browse", (Action)(() => _ = BrowseFolderAsync("Select Downloads Folder", v => _downloadsPath = v)), ButtonVariant.Outline) { Density = Density.Compact }, "Folder where Nexus archives and local installers are stored")),
                                    PathRow(p, "AppData (plugins)", _appDataPath, v => { _appDataPath = v; Rebuild(); },
                                        SkylightUi.Tip(new ActionButton("Browse", (Action)(() => _ = BrowseFolderAsync("Select AppData Local Folder", v => _appDataPath = v)), ButtonVariant.Outline) { Density = Density.Compact }, "Skyrim AppData directory where plugins.txt and loadorder.txt are written")),
                                    PathRow(p, "My Games (SKSE)", _myGamesPath, v => { _myGamesPath = v; Rebuild(); },
                                        SkylightUi.Tip(new ActionButton("Browse", (Action)(() => _ = BrowseFolderAsync("Select My Games Folder", v => _myGamesPath = v)), ButtonVariant.Outline) { Density = Density.Compact }, "Documents\\My Games\\Skyrim Special Edition folder containing INIs and SKSE logs")),
                                    PathRow(p, "LOOT Executable", _lootExe, v => { _lootExe = v; Rebuild(); },
                                        SkylightUi.Tip(new ActionButton("Browse", (Action)(() => _ = BrowseLootAsync()), ButtonVariant.Outline) { Density = Density.Compact }, "Optional path to LOOT.exe for external load-order sorting")),
                                    new Row
                                    {
                                        Gap = 8,
                                        AlignItems = AlignItems.Center,
                                        FlexWrap = FlexWrap.Wrap,
                                        Width = Length.Percent(100),
                                        Children =
                                        [
                                            new Text { Content = "Deploy Method", FontSize = 12.5, Color = p.TextSecondary, DefaultStyle = new Style { Width = 135 } },
                                            SkylightUi.Tip(
                                                new ComboBox
                                                {
                                                    SelectedId = _deployMethod,
                                                    Density = Density.Compact,
                                                    Style = new Style { Width = 220 },
                                                    Items = [new("hardlink", "Hardlink (Instant, Zero-Copy)"), new("copy", "Copy (Cross-Drive)")],
                                                    OnSelect = (Action<string>)(id => { _deployMethod = id; Rebuild(); })
                                                },
                                                "Hardlink requires Staging & Skyrim Data on the same drive and deploys near-instantly with zero extra disk usage"),
                                            SkylightUi.Tip(
                                                new ActionButton("Launch Executables...", (Action)(() => { ui.LaunchConfigOpen = true; ui.NotifyChanged(); }), ButtonVariant.Outline) { Density = Density.Compact },
                                                "Add, remove, reorder, and customize Quick Launch .exe targets"),
                                            SkylightUi.Tip(
                                                new Checkbox
                                                {
                                                    Value = s.AutoDeployOnLaunch,
                                                    Label = "Auto-deploy on game launch",
                                                    Density = Density.Compact,
                                                    OnChange = (Action<bool>)(v => _ = ToggleAutoDeployOnLaunchAsync(v))
                                                },
                                                "Automatically deploy active mods and plugins.txt right before launching SKSE64 / Skyrim SE")
                                        ]
                                    }
                                ]
                            },
                            maxWidth: 960),

                        SkylightUi.PanelCard(
                            p,
                            "Nexus Mods Integration",
                            null,
                            new Column
                            {
                                Gap = 8,
                                Width = Length.Percent(100),
                                Children =
                                [
                                    new Row
                                    {
                                        Gap = 8,
                                        AlignItems = AlignItems.Center,
                                        Width = Length.Percent(100),
                                        Children =
                                        [
                                            new Text { Content = "API Key", FontSize = 12.5, Color = p.TextSecondary, DefaultStyle = new Style { Width = 64 } },
                                            new TextField
                                            {
                                                Value = _nexusKey,
                                                Password = true,
                                                RevealPassword = true,
                                                Placeholder = "Paste your Nexus Mods Personal API Key",
                                                Density = Density.Compact,
                                                Style = new Style { Flex = 1, MinWidth = 140 },
                                                OnChange = (Action<string>)(v => { _nexusKey = v; Rebuild(); })
                                            },
                                            SkylightUi.Tip(
                                                new ActionButton("Validate & Save", (Action)(() => _ = ValidateNexusKeyAsync()), ButtonVariant.Primary) { Density = Density.Compact },
                                                "Verify your Nexus Personal API key against the Nexus Mods API and save it")
                                        ]
                                    },
                                    new Row
                                    {
                                        Gap = 10,
                                        AlignItems = AlignItems.Center,
                                        FlexWrap = FlexWrap.Wrap,
                                        Children =
                                        [
                                            SkylightUi.Tip(
                                                new ActionButton("Register nxm:// Protocol", (Action)RegisterNxm, ButtonVariant.Outline) { Density = Density.Compact },
                                                "Associate Mod Manager Download (nxm://) browser links with Skylight"),
                                            new Text { Content = _nexusStatus, FontSize = 12, Color = p.TextSecondary, TextWrap = TextWrap.Wrap }
                                        ]
                                    }
                                ]
                            },
                            maxWidth: 960),

                        SkylightUi.PanelCard(
                            p,
                            "MCP Server (Model Context Protocol)",
                            "Connect AI assistants to inspect conflicts, sort LOOT, optimize INIs, and read SKSE logs.",
                            new Column
                            {
                                Gap = 8,
                                Width = Length.Percent(100),
                                Children =
                                [
                                    new TextArea
                                    {
                                        Value = mcpSnippet,
                                        ReadOnly = true,
                                        Style = new Style { Width = Length.Percent(100), Height = 135 },
                                        EditorStyle = GooThemeService.ConsoleBoxStyle(p)
                                    },
                                    new Text { Content = _mcpStatus, FontSize = 12, Color = p.TextSecondary, TextWrap = TextWrap.Wrap }
                                ]
                            },
                            headerAction: new Row
                            {
                                Gap = 6,
                                Children =
                                [
                                    SkylightUi.Tip(
                                        new ActionButton("Copy JSON", (Action)(() =>
                                        {
                                            ui.CopyToClipboard(mcpSnippet);
                                            _mcpStatus = "MCP JSON configuration copied to clipboard.";
                                            Rebuild();
                                        }), ButtonVariant.Outline) { Density = Density.Compact },
                                        "Copy this mcpServers JSON block to paste into your AI client config"),
                                    SkylightUi.Tip(
                                        new ActionButton("Test MCP", (Action)(() => _ = TestMcpAsync()), ButtonVariant.Primary) { Density = Density.Compact },
                                        "Run a live JSON-RPC initialize + tools/list smoke check against Skylight.Mcp.exe")
                                ]
                            },
                            maxWidth: 960)
                    ]
                }
            ]
        };
    }

    private static Blob PathRow(SkylightThemePalette p, string label, string value, Action<string> onChange, params Blob[] buttons)
    {
        var rowChildren = new List<Blob>
        {
            new Text { Content = label, FontSize = 12.5, Color = p.TextSecondary, DefaultStyle = new Style { Width = 135 } },
            new TextField
            {
                Value = value,
                Density = Density.Compact,
                Style = new Style { Flex = 1, MinWidth = 140 },
                OnChange = onChange
            }
        };
        rowChildren.AddRange(buttons);

        return new Row
        {
            Gap = 6,
            AlignItems = AlignItems.Center,
            Width = Length.Percent(100),
            Children = rowChildren
        };
    }

    private async Task SelectThemeAsync(string themeId)
    {
        GooThemeService.ApplyToWindow(Props.MainWindow, themeId);
        await Props.Controller.SetProfileThemeAsync(Props.Controller.State.ActiveProfileName, themeId);
    }

    private async Task ToggleCompactRailAsync(bool compact)
    {
        Props.Controller.State.Settings.CompactSidebar = compact;
        await Props.Controller.SaveOnlyAsync();
    }

    private async Task ToggleAutoDeployOnLaunchAsync(bool autoDeploy)
    {
        Props.Controller.State.Settings.AutoDeployOnLaunch = autoDeploy;
        await Props.Controller.SaveOnlyAsync();
    }

    private async Task SaveSettingsAsync()
    {
        var s = Props.Controller.State.Settings;
        s.GamePath = _gamePath.Trim();
        s.StagingPath = _stagingPath.Trim();
        s.DownloadsPath = _downloadsPath.Trim();
        s.AppDataLocalPath = _appDataPath.Trim();
        s.MyGamesPath = _myGamesPath.Trim();
        s.LootExecutablePath = string.IsNullOrWhiteSpace(_lootExe) ? null : _lootExe.Trim();
        s.DeploymentMethod = _deployMethod == "hardlink" ? DeploymentMethod.Hardlink : DeploymentMethod.Copy;
        s.NexusApiKey = string.IsNullOrWhiteSpace(_nexusKey) ? null : _nexusKey.Trim();

        await Props.Controller.EnsureDirectoriesAsync();
        await Props.Controller.SaveAndRefreshAsync();
        Props.ShowToast("Settings saved", "Skyrim paths & preferences updated.", Tone.Success);
    }

    private void AutoDetectGame()
    {
        var detected = PathDetector.DetectSkyrimPath();
        if (!string.IsNullOrWhiteSpace(detected))
        {
            _gamePath = detected;
            Rebuild();
        }
        else
        {
            Props.ShowToast("Auto-detect", "Could not locate Skyrim Special Edition.", Tone.Warning);
        }
    }

    private async Task BrowseFolderAsync(string title, Action<string> assign)
    {
        var dir = await Props.PickFolderAsync(title, _gamePath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            assign(dir);
            Props.MainWindow.Post(Rebuild);
        }
    }

    private async Task BrowseLootAsync()
    {
        var exe = await Props.PickOpenFileAsync("Select LOOT.exe", Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), new FileDialogFilter("Executable (*.exe)", "*.exe"));
        if (!string.IsNullOrWhiteSpace(exe))
        {
            _lootExe = exe;
            Props.MainWindow.Post(Rebuild);
        }
    }

    private async Task ValidateNexusKeyAsync()
    {
        var key = _nexusKey.Trim();
        if (string.IsNullOrWhiteSpace(key))
        {
            _nexusStatus = "Enter an API key first.";
            Rebuild();
            return;
        }

        try
        {
            using var client = new NexusModsClient();
            var (valid, user, premium) = await client.ValidateApiKeyAsync(key);
            if (valid)
            {
                Props.Controller.State.Settings.NexusApiKey = key;
                await Props.Controller.SaveOnlyAsync();
                _nexusStatus = $"Saved & authenticated as {user} ({(premium ? "Premium" : "Standard")}).";
            }
            else
            {
                _nexusStatus = "API key rejected by Nexus Mods.";
            }
        }
        catch (Exception ex)
        {
            _nexusStatus = $"Validation error: {ex.Message}";
        }
        Props.MainWindow.Post(Rebuild);
    }

    private void RegisterNxm()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exe))
                return;
            AppController.RegisterNxmProtocolHandler(exe);
            _nexusStatus = "Registered nxm:// handler for current Windows user.";
        }
        catch (Exception ex)
        {
            _nexusStatus = $"Registration failed: {ex.Message}";
        }
        Rebuild();
    }

    private static string? ResolveMcpExe()
    {
        var baseDir = AppContext.BaseDirectory;
        string[] candidates =
        {
            Path.Combine(baseDir, "Skylight.Mcp.exe"),
            Path.GetFullPath(Path.Combine(baseDir, @"..\..\..\..\Skylight.Mcp\bin\Release\net8.0\Skylight.Mcp.exe")),
            Path.GetFullPath(Path.Combine(baseDir, @"..\..\..\..\Skylight.Mcp\bin\Debug\net8.0\Skylight.Mcp.exe"))
        };
        foreach (var c in candidates)
        {
            if (File.Exists(c))
                return c;
        }
        return null;
    }

    private static string BuildMcpSnippet()
    {
        var mcpPath = ResolveMcpExe() ?? "Skylight.Mcp.exe";
        var configObj = new JsonObject
        {
            ["mcpServers"] = new JsonObject
            {
                ["skylight"] = new JsonObject
                {
                    ["command"] = mcpPath,
                    ["args"] = new JsonArray("--state", PathDetector.DefaultStateFilePath)
                }
            }
        };
        return configObj.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    private async Task TestMcpAsync()
    {
        var mcpExe = ResolveMcpExe();
        if (mcpExe == null)
        {
            _mcpStatus = "Skylight.Mcp.exe not found yet. Build the solution first.";
            Rebuild();
            return;
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = mcpExe,
                Arguments = $"--state \"{PathDetector.DefaultStateFilePath}\"",
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var proc = Process.Start(psi)!;
            await proc.StandardInput.WriteLineAsync("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{}}");
            await proc.StandardInput.WriteLineAsync("{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/list\",\"params\":{}}");
            proc.StandardInput.Close();

            await proc.StandardOutput.ReadLineAsync();
            var toolsLine = await proc.StandardOutput.ReadLineAsync();
            await proc.WaitForExitAsync();

            var toolsDoc = JsonNode.Parse(toolsLine ?? "{}")?["result"]?["tools"]?.AsArray();
            _mcpStatus = $"MCP server verified! Response from {Path.GetFileName(mcpExe)}: {toolsDoc?.Count ?? 0} tools exposed.";
        }
        catch (Exception ex)
        {
            _mcpStatus = $"MCP test failed: {ex.Message}";
        }
        Props.MainWindow.Post(Rebuild);
    }
}
