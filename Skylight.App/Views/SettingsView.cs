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

public sealed class SettingsView : PageCell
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
    private string _themeStatus = string.Empty;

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

        // Theme cards (loaded from themes/*.json)
        var themeCards = new List<Blob>();
        foreach (var theme in GooThemeService.Themes)
        {
            bool selected = string.Equals(theme.Id, GooThemeService.Current.Id, StringComparison.OrdinalIgnoreCase);
            var capturedId = theme.Id;
            var previewRadius = p.Radius(4);
            themeCards.Add(SkylightUi.Tip(
                SkylightUi.Press(new Container
                {
                    DefaultStyle = new Style
                    {
                        Width = 166,
                        Padding = new Edges(8, 9),
                        BackgroundColor = theme.Card,
                        BorderColor = selected ? theme.Accent : theme.Border,
                        BorderWidth = selected ? 2 : 1,
                        BorderRadius = p.Radius(9),
                        Cursor = Cursor.Pointer
                    },
                    HoverStyle = new Style { BorderColor = selected ? theme.Accent : Color.Lerp(theme.Accent, theme.Border, 0.5) },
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
                                    Height = 52,
                                    Width = Length.Percent(100),
                                    BackgroundColor = theme.Surface,
                                    BorderColor = theme.Border,
                                    BorderWidth = 1,
                                    BorderRadius = previewRadius,
                                    Children =
                                    [
                                        new Column
                                        {
                                            Width = 34,
                                            Height = Length.Percent(100),
                                            BackgroundColor = theme.Rail,
                                            Padding = new Edges(6, 4),
                                            Gap = 4,
                                            Children =
                                            [
                                                new Container { DefaultStyle = new Style { Width = 12, Height = 4, BorderRadius = previewRadius, BackgroundColor = theme.Accent } },
                                                new Container { DefaultStyle = new Style { Width = 20, Height = 3, BorderRadius = previewRadius, BackgroundColor = theme.TextSecondary.WithAlpha(0.55) } },
                                                new Container { DefaultStyle = new Style { Width = 16, Height = 3, BorderRadius = previewRadius, BackgroundColor = theme.TextSecondary.WithAlpha(0.4) } }
                                            ]
                                        },
                                        new Column
                                        {
                                            Flex = 1,
                                            Padding = new Edges(6, 6),
                                            Gap = 4,
                                            Children =
                                            [
                                                new Container { DefaultStyle = new Style { Width = 60, Height = 4, BorderRadius = previewRadius, BackgroundColor = theme.TextPrimary.WithAlpha(0.85) } },
                                                new Container
                                                {
                                                    DefaultStyle = new Style
                                                    {
                                                        Flex = 1,
                                                        BackgroundColor = theme.Card,
                                                        BorderColor = theme.Border,
                                                        BorderWidth = 1,
                                                        BorderRadius = previewRadius,
                                                        FlexDirection = FlexDirection.Row, AlignItems = AlignItems.Center,
                                                        Padding = new Edges(0, 5)
                                                    },
                                                    Children = [new Container { DefaultStyle = new Style { Width = 26, Height = 5, BorderRadius = previewRadius, BackgroundColor = theme.Accent } }]
                                                }
                                            ]
                                        }
                                    ]
                                },
                                new Text { Content = theme.DisplayName, FontSize = 12.5, FontWeight = 600, Color = theme.TextPrimary, TextWrap = TextWrap.NoWrap, TextMaxLines = 1, TextTrimming = TextTrimming.Ellipsis },
                                new Text { Content = (theme.IsLight ? "Light" : "Dark") + " \u2022 " + theme.Subtitle, FontSize = 11, Color = theme.TextSecondary, TextWrap = TextWrap.Wrap, TextMaxLines = 2, TextTrimming = TextTrimming.Ellipsis }
                            ]
                        }
                    ]
                }, $"{theme.DisplayName} theme", selected),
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
                            new Column
                            {
                                Gap = 10,
                                Width = Length.Percent(100),
                                Children =
                                [
                                    new Row { Gap = 8, FlexWrap = FlexWrap.Wrap, Children = themeCards },
                                    new Container { DefaultStyle = new Style { Height = 1, BackgroundColor = p.SubtleBorder, Width = Length.Percent(100) } },
                                    new Row
                                    {
                                        Gap = 8,
                                        AlignItems = AlignItems.Center,
                                        FlexWrap = FlexWrap.Wrap,
                                        Width = Length.Percent(100),
                                        Children =
                                        [
                                            new Checkbox
                                            {
                                                Value = s.DisableRounding,
                                                Label = "Disable rounding (square corners)",
                                                Density = Density.Compact,
                                                OnChange = (Action<bool>)(v => _ = ToggleRoundingAsync(v))
                                            },
                                            SkylightUi.Divider(p),
                                            SkylightUi.Tip(
                                                new ActionButton("Open Themes Folder", (Action)OpenThemesFolder, ButtonVariant.Outline)
                                                {
                                                    Leading = SkylightIcons.Folder(p.TextPrimary, 13),
                                                    Density = Density.Compact
                                                },
                                                $"Open {GooThemeService.ThemesDirectory} in Explorer. Each theme is a JSON file."),
                                            SkylightUi.Tip(
                                                new ActionButton("Reload Themes", (Action)ReloadThemes, ButtonVariant.Outline)
                                                {
                                                    Leading = SkylightIcons.Refresh(p.TextPrimary, 13),
                                                    Density = Density.Compact
                                                },
                                                "Re-read all *.json theme files from the themes folder"),
                                            new Text
                                            {
                                                Content = string.IsNullOrEmpty(_themeStatus) ? DefaultThemeStatus() : _themeStatus,
                                                FontSize = 11.5,
                                                Color = GooThemeService.LastLoadErrors.Count > 0 ? p.Warning : p.TextSecondary,
                                                Flex = 1,
                                                MinWidth = 180,
                                                TextWrap = TextWrap.Wrap
                                            }
                                        ]
                                    },
                                    new Text
                                    {
                                        Content = "Themes live as JSON files in the themes folder. Copy a file, change its colors, cornerRadius, or set \"rounding\": \"none\", then click Reload Themes. Set cornerRadius to 0 or turn on Disable rounding to remove all corner rounding.",
                                        FontSize = 11.5,
                                        Color = p.TextSecondary,
                                        TextWrap = TextWrap.Wrap
                                    }
                                ]
                            },
                            headerAction: new Row
                            {
                                Gap = 10,
                                AlignItems = AlignItems.Center,
                                FlexWrap = FlexWrap.Wrap,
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
                                        SkylightUi.Tip(new ActionButton("Browse", (Action)(() => _ = BrowseLootAsync()), ButtonVariant.Outline) { Density = Density.Compact }, "Optional path to LOOT.exe for external load-order sorting"))
                                ]
                            },
                            maxWidth: 960),

                        SkylightUi.PanelCard(
                            p,
                            "Deployment",
                            "How files are written to Skyrim Data",
                            new Column
                            {
                                Gap = 8,
                                Width = Length.Percent(100),
                                Children =
                                [
                                    new Row
                                    {
                                        Gap = 10,
                                        AlignItems = AlignItems.Center,
                                        FlexWrap = FlexWrap.Wrap,
                                        Width = Length.Percent(100),
                                        Children =
                                        [
                                            new Container
                                            {
                                                DefaultStyle = new Style
                                                {
                                                    Padding = 3,
                                                    BackgroundColor = p.Input,
                                                    BorderColor = p.Border,
                                                    BorderWidth = 1,
                                                    BorderRadius = p.Radius(9)
                                                },
                                                Children =
                                                [
                                                    new Row
                                                    {
                                                        Gap = 2,
                                                        AlignItems = AlignItems.Center,
                                                        Children =
                                                        [
                                                            DeployMethodButton(p, "hardlink", "Hardlink", _deployMethod),
                                                            DeployMethodButton(p, "copy", "Copy", _deployMethod)
                                                        ]
                                                    }
                                                ]
                                            },
                                            new Text
                                            {
                                                Content = _deployMethod == "hardlink"
                                                    ? "Instant, zero extra disk space. Needs Staging and Skyrim on the same drive."
                                                    : "Copies every file into Skyrim Data. Works across drives but is slower and uses disk space.",
                                                FontSize = 11.5,
                                                Color = p.TextSecondary,
                                                Flex = 1,
                                                MinWidth = 200,
                                                TextWrap = TextWrap.Wrap
                                            }
                                        ]
                                    },
                                    new Row
                                    {
                                        Gap = 8,
                                        AlignItems = AlignItems.Center,
                                        FlexWrap = FlexWrap.Wrap,
                                        Width = Length.Percent(100),
                                        Children =
                                        [
                                            SkylightUi.Tip(
                                                new Checkbox
                                                {
                                                    Value = s.AutoGitCheckpointOnDeploy,
                                                    Label = "Create a Git checkpoint on every Deploy",
                                                    Density = Density.Compact,
                                                    OnChange = (Action<bool>)(v => _ = ToggleAutoCheckpointAsync(v))
                                                },
                                                "Roll back a broken load order in one click"),
                                            SkylightUi.Tip(
                                                new Checkbox
                                                {
                                                    Value = s.AutoDeployOnLaunch,
                                                    Label = "Auto-deploy before launching SKSE64",
                                                    Density = Density.Compact,
                                                    OnChange = (Action<bool>)(v => _ = ToggleAutoDeployOnLaunchAsync(v))
                                                },
                                                "Applies pending toggles and priorities before launch"),
                                            SkylightUi.Tip(
                                                new ActionButton("Launch Executables...", (Action)(() => { ui.LaunchConfigOpen = true; ui.NotifyChanged(); }), ButtonVariant.Outline) { Density = Density.Compact },
                                                "Add, remove, reorder, and customize Quick Launch .exe targets")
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
                                                AccessibilityName = "Nexus API key",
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
                            "Lets an AI assistant read conflicts and logs and manage your load order.",
                            new Column
                            {
                                Gap = 8,
                                Width = Length.Percent(100),
                                Children =
                                [
                                    new TextArea
                                    {
                                        AccessibilityName = "MCP client config",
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
                AccessibilityName = label,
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

    private Blob DeployMethodButton(SkylightThemePalette p, string id, string label, string current)
    {
        bool active = string.Equals(id, current, StringComparison.OrdinalIgnoreCase);
        var captured = id;
        return SkylightUi.Press(new Container
        {
            DefaultStyle = new Style
            {
                Height = 28,
                Padding = new Edges(0, 12),
                BorderRadius = p.Radius(7),
                BackgroundColor = active ? p.Header : Color.Transparent,
                Cursor = Cursor.Pointer,
                AlignItems = AlignItems.Center,
                JustifyContent = JustifyContent.Center
            },
            HoverStyle = active ? null : new Style { BackgroundColor = p.Hover },
            OnClick = (Action)(() => { _deployMethod = captured; Rebuild(); }),
            Children =
            [
                new Text { Content = label, FontSize = 12, FontWeight = active ? 600 : 500, Color = active ? p.TextPrimary : p.TextSecondary, TextWrap = TextWrap.NoWrap, TextMaxLines = 1 }
            ]
        }, label, active);
    }

    private async Task ToggleAutoCheckpointAsync(bool enabled)
    {
        Props.Controller.State.Settings.AutoGitCheckpointOnDeploy = enabled;
        await Props.Controller.SaveOnlyAsync();
    }

    private static string DefaultThemeStatus()
    {
        int count = GooThemeService.Themes.Count;
        int files = GooThemeService.LastLoadedFileCount;
        if (GooThemeService.LastLoadErrors.Count > 0)
            return $"{count} themes loaded ({files} JSON files). {GooThemeService.LastLoadErrors.Count} file(s) had errors: {string.Join("; ", GooThemeService.LastLoadErrors.Take(2))}";
        return $"{count} themes loaded from {files} JSON file(s) in {GooThemeService.ThemesDirectory}";
    }

    private async Task SelectThemeAsync(string themeId)
    {
        GooThemeService.ApplyToWindow(Props.MainWindow, themeId, Props.Controller.State.Settings.DisableRounding);
        await Props.Controller.SetProfileThemeAsync(Props.Controller.State.ActiveProfileName, themeId);
    }

    private async Task ToggleRoundingAsync(bool disabled)
    {
        var s = Props.Controller.State.Settings;
        s.DisableRounding = disabled;
        GooThemeService.ApplyToWindow(Props.MainWindow, s.Theme, disabled);
        await Props.Controller.SaveOnlyAsync();
        Props.ShowToast(disabled ? "Rounding disabled" : "Rounding enabled", disabled ? "All corners are square." : "Theme corner radius applied.", Tone.Info);
    }

    private void ReloadThemes()
    {
        GooThemeService.ReloadThemes();
        var s = Props.Controller.State.Settings;
        if (!GooThemeService.Themes.Any(t => string.Equals(t.Id, s.Theme, StringComparison.OrdinalIgnoreCase)))
        {
            s.Theme = GooThemeService.DefaultThemeId;
            _ = Props.Controller.SaveOnlyAsync();
        }
        GooThemeService.ApplyToWindow(Props.MainWindow, s.Theme, s.DisableRounding);
        _themeStatus = string.Empty;
        Rebuild();
        Props.ShowToast(
            GooThemeService.LastLoadErrors.Count > 0 ? "Themes reloaded with warnings" : "Themes reloaded",
            DefaultThemeStatus(),
            GooThemeService.LastLoadErrors.Count > 0 ? Tone.Warning : Tone.Success);
    }

    private void OpenThemesFolder()
    {
        try
        {
            GooThemeService.SeedThemesFolder();
            Process.Start(new ProcessStartInfo { FileName = GooThemeService.ThemesDirectory, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _themeStatus = $"Could not open themes folder: {ex.Message}";
            Rebuild();
        }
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
            Path.GetFullPath(Path.Combine(baseDir, @"..\..\..\..\Skylight.Mcp\bin\Release\net10.0\Skylight.Mcp.exe")),
            Path.GetFullPath(Path.Combine(baseDir, @"..\..\..\..\Skylight.Mcp\bin\Debug\net10.0\Skylight.Mcp.exe"))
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
