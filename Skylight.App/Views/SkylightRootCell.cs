using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Goo;
using Goo.Widgets;
using Skylight.App.Services;
using Skylight.Core.Models;

namespace Skylight.App.Views;

public sealed class SkylightRootCell : Cell
{
    private readonly GooUiContext _ui;
    private bool _metricsHooked;

    public SkylightRootCell(GooUiContext ui)
    {
        _ui = ui;
    }

    protected override Blob Build()
    {
        var ui = _ui;
        var p = GooThemeService.Current;

        if (!_metricsHooked)
        {
            _metricsHooked = true;
            ui.RootChanged += Rebuild;
            ui.MainWindow.MetricsChanged += _ => ui.MainWindow.Post(Rebuild);
        }

        var ctrl = ui.Controller;
        double winW = ui.MainWindow.NativeWidth > 0 ? ui.MainWindow.NativeWidth : 1280;
        bool compact = ctrl.State.Settings.CompactSidebar || winW < 920;

        int pendingCount = ctrl.State.DownloadQueue.Count(q => q.Status is "Pending" or "Downloading" or "Installing");
        int failedCount = ctrl.State.DownloadQueue.Count(q => q.Status == "Failed");

        var navDefs = new (string Id, string Label, Blob Icon, string? Badge, string Tooltip)[]
        {
            ("mods", "Mods", SkylightIcons.Mods(p.TextPrimary), null, "Manage installed mods, priority load order, categories, and deploy"),
            ("graph", "Override Graph", SkylightIcons.Graph(p.TextPrimary), null, "Inspect mod file overrides in an interactive node graph or matrix"),
            ("plugins", "Plugins & LOOT", SkylightIcons.Plugins(p.TextPrimary), null, "Reorder .esm/.esl/.esp plugins, check masters, and run LOOT sorting"),
            ("checkpoints", "Checkpoints", SkylightIcons.History(p.TextPrimary), null, "Browse Git snapshots of your mod/plugin config and revert safely"),
            ("logs", "Logs & Crashes", SkylightIcons.Logs(p.TextPrimary), null, "Read SKSE64, Papyrus, CrashLogger, and Skylight diagnostic logs"),
            ("nexus", "Nexus Mods", SkylightIcons.Cloud(p.TextPrimary),
                pendingCount > 0 ? pendingCount.ToString() : (failedCount > 0 ? $"!{failedCount}" : null),
                "Search Nexus Mods, manage queued downloads, or install nxm:// links"),
            ("import", "Import / Export", SkylightIcons.ImportExport(p.TextPrimary), null, "Export/import JSON mod profiles or migrate setups from Vortex"),
            ("settings", "Settings & Themes", SkylightIcons.Settings(p.TextPrimary), null, "Configure game folders, per-profile themes, Nexus key, and MCP")
        };

        var navWidgets = new List<Blob>();
        foreach (var item in navDefs)
        {
            bool active = string.Equals(ui.ActiveNavId, item.Id, StringComparison.OrdinalIgnoreCase);
            var navRowChildren = new List<Blob>();

            if (active && !compact)
            {
                navRowChildren.Add(new Container
                {
                    DefaultStyle = new Style
                    {
                        Width = 3,
                        Height = 15,
                        BorderRadius = 2,
                        BackgroundColor = p.Accent,
                        FlexShrink = 0
                    }
                });
            }

            navRowChildren.Add(item.Icon);

            if (!compact)
            {
                navRowChildren.Add(new Text
                {
                    Content = item.Label,
                    FontSize = 13,
                    FontWeight = active ? 600 : 500,
                    Color = p.TextPrimary,
                    Flex = 1,
                    MinWidth = 0,
                    TextWrap = TextWrap.NoWrap,
                    TextMaxLines = 1,
                    TextTrimming = TextTrimming.Ellipsis
                });
            }

            if (!string.IsNullOrWhiteSpace(item.Badge))
            {
                navRowChildren.Add(new Container
                {
                    DefaultStyle = new Style
                    {
                        Padding = new Edges(1, 6),
                        BorderRadius = 9,
                        BackgroundColor = failedCount > 0 && pendingCount == 0 ? p.Loss : p.Accent,
                        FlexShrink = 0
                    },
                    Children =
                    [
                        new Text
                        {
                            Content = item.Badge,
                            FontSize = 10.5,
                            FontWeight = 700,
                            Color = p.OnAccent,
                            TextWrap = TextWrap.NoWrap,
                            TextMaxLines = 1
                        }
                    ]
                });
            }

            var capturedId = item.Id;
            var btn = new Container
            {
                DefaultStyle = new Style
                {
                    Width = Length.Percent(100),
                    Padding = compact ? new Edges(8, 0) : new Edges(7, 9),
                    BorderRadius = 6,
                    BackgroundColor = active ? p.Selection : Color.Transparent,
                    BorderColor = active ? p.Accent.WithAlpha(0.45) : Color.Transparent,
                    BorderWidth = 1,
                    Cursor = Cursor.Pointer
                },
                HoverStyle = active
                    ? null
                    : new Style { BackgroundColor = p.Hover },
                OnClick = (Action)(() => ui.NavigateTo(capturedId)),
                Children =
                [
                    new Row
                    {
                        Gap = compact ? 2 : 9,
                        Width = Length.Percent(100),
                        AlignItems = AlignItems.Center,
                        JustifyContent = compact ? JustifyContent.Center : JustifyContent.Start,
                        Children = navRowChildren
                    }
                ]
            };

            navWidgets.Add(SkylightUi.Tip(
                btn,
                item.Tooltip,
                PortalPlacement.Right,
                wrapperStyle: new Style { Width = Length.Percent(100) },
                delayMs: 320));
        }

        Blob quickLaunchCard = BuildQuickLaunchCard(ui, p, compact);
        Blob profileCard = BuildProfileCard(ui, p, compact);
        Blob railFooter = BuildRailFooter(ui, p, compact, pendingCount);

        Blob rail = new Container
        {
            DefaultStyle = new Style
            {
                Width = compact ? 68 : 228,
                Height = Length.Percent(100),
                BackgroundColor = p.Rail,
                BorderEndColor = p.Border,
                BorderEndWidth = 1,
                Padding = new Edges(10, 8)
            },
            Children =
            [
                new Column
                {
                    Gap = 8,
                    Width = Length.Percent(100),
                    Height = Length.Percent(100),
                    Children =
                    [
                        quickLaunchCard,
                        profileCard,
                        new Container
                        {
                            DefaultStyle = new Style { Flex = 1, MinHeight = 0, Width = Length.Percent(100), OverflowY = Overflow.Scroll },
                            Children =
                            [
                                new Column
                                {
                                    Gap = 3,
                                    Width = Length.Percent(100),
                                    Children = navWidgets
                                }
                            ]
                        },
                        railFooter
                    ]
                }
            ]
        };

        Blob activePage = ui.ActiveNavId switch
        {
            "graph" => Cell.Mount<GooUiContext, OverrideGraphView>(ui, "page-graph"),
            "plugins" => Cell.Mount<GooUiContext, PluginsView>(ui, "page-plugins"),
            "checkpoints" => Cell.Mount<GooUiContext, CheckpointsView>(ui, "page-checkpoints"),
            "logs" => Cell.Mount<GooUiContext, LogsView>(ui, "page-logs"),
            "nexus" => Cell.Mount<GooUiContext, NexusView>(ui, "page-nexus"),
            "import" => Cell.Mount<GooUiContext, ImportExportView>(ui, "page-import"),
            "settings" => Cell.Mount<GooUiContext, SettingsView>(ui, "page-settings"),
            _ => Cell.Mount<GooUiContext, ModsView>(ui, "page-mods")
        };

        Blob mainBody = new Row
        {
            Width = Length.Percent(100),
            Flex = 1,
            MinHeight = 0,
            Children =
            [
                rail,
                new Container
                {
                    DefaultStyle = new Style
                    {
                        Flex = 1,
                        MinWidth = 0,
                        Height = Length.Percent(100),
                        BackgroundColor = p.Surface
                    },
                    Children = [activePage]
                }
            ]
        };

        Blob bottomBar = BuildBottomActivityBar(ui, p);

        var rootLayers = new List<Blob>
        {
            new Column
            {
                Width = Length.Percent(100),
                Height = Length.Percent(100),
                Children = [mainBody, bottomBar]
            }
        };

        if (ui.Toasts.Count > 0)
        {
            rootLayers.Add(new ToastHost
            {
                Items = ui.Toasts,
                Placement = ToastPlacement.BottomRight,
                OnDismiss = (Action<string>)(id => ui.DismissToast(id))
            });
        }

        if (ui.LaunchConfigOpen)
            rootLayers.Add(Cell.Mount<GooUiContext, LaunchConfigModalCell>(ui, "modal-launch"));
        if (ui.CategoryEditorOpen)
            rootLayers.Add(Cell.Mount<GooUiContext, CategoryEditorModalCell>(ui, "modal-cats"));
        if (ui.ProfileManagerOpen)
            rootLayers.Add(Cell.Mount<GooUiContext, ProfileManagerModalCell>(ui, "modal-profiles"));
        if (ui.ColumnManagerOpen)
            rootLayers.Add(Cell.Mount<GooUiContext, ColumnVisibilityModalCell>(ui, "modal-cols"));
        if (ui.EditingModDetails != null)
            rootLayers.Add(Cell.Mount<GooUiContext, ModDetailsModalCell>(ui, "modal-mod-details"));
        if (ui.FomodModalOpen && ui.ActiveFomodPackage != null && ui.ActiveFomodEnv != null)
            rootLayers.Add(Cell.Mount<GooUiContext, FomodWizardModalCell>(ui, "modal-fomod"));

        if (ui.ConfirmOpen)
        {
            rootLayers.Add(new Dialog
            {
                Open = true,
                Preset = ui.ConfirmShowCancel ? DialogPreset.Confirm : DialogPreset.Custom,
                Tone = ui.ConfirmTone,
                Title = ui.ConfirmTitle,
                Content = new Text { Content = ui.ConfirmMessage, TextWrap = TextWrap.Wrap, Color = p.TextPrimary },
                ConfirmText = ui.ConfirmButtonText,
                CancelText = "Cancel",
                Footer = ui.ConfirmShowCancel
                    ? null
                    : new Row { Children = [SkylightUi.Spacer(), new ActionButton(ui.ConfirmButtonText, (Action)(() => ui.ResolveConfirm(true)), ButtonVariant.Primary)] },
                OnConfirm = (Action)(() => ui.ResolveConfirm(true)),
                OnCancel = (Action)(() => ui.ResolveConfirm(false)),
                OnOpenChange = (Action<bool>)(open => { if (!open) ui.ResolveConfirm(false); })
            });
        }

        return new Container
        {
            DefaultStyle = new Style { Width = Length.Percent(100), Height = Length.Percent(100), BackgroundColor = p.Surface },
            Children = rootLayers
        };
    }

    private static Blob BuildQuickLaunchCard(GooUiContext ui, SkylightThemePalette p, bool compact)
    {
        var pinned = ui.Controller.State.Settings.LaunchTargets
            .Where(t => t.ShowInQuickLaunch)
            .OrderByDescending(t => t.IsPrimary)
            .ToList();

        var children = new List<Blob>
        {
            new Row
            {
                Gap = 4,
                AlignItems = AlignItems.Center,
                Width = Length.Percent(100),
                Children = compact
                    ? [
                        SkylightUi.Tip(
                            new IconButton { Icon = SkylightIcons.Collapse(p.TextPrimary), Variant = ButtonVariant.Outline, Density = Density.Compact, AccessibilityName = "Expand Sidebar", OnClick = (Action)(() => _ = ToggleCompactAsync(ui)) },
                            "Expand navigation sidebar",
                            PortalPlacement.Right)
                      ]
                    : [
                        new Text { Content = "QUICK LAUNCH", FontSize = 10.5, FontWeight = 700, Color = p.TextSecondary, Flex = 1 },
                        SkylightUi.Tip(
                            new IconButton { Icon = SkylightIcons.Settings(p.TextPrimary, 14), Variant = ButtonVariant.Outline, Density = Density.Compact, AccessibilityName = "Configure Launch Targets", OnClick = (Action)(() => { ui.LaunchConfigOpen = true; ui.NotifyChanged(); }) },
                            "Configure executable launch buttons",
                            PortalPlacement.Right),
                        SkylightUi.Tip(
                            new IconButton { Icon = SkylightIcons.Collapse(p.TextPrimary, 14), Variant = ButtonVariant.Outline, Density = Density.Compact, AccessibilityName = "Collapse Sidebar", OnClick = (Action)(() => _ = ToggleCompactAsync(ui)) },
                            "Collapse sidebar to compact icons",
                            PortalPlacement.Right)
                      ]
            }
        };

        if (pinned.Count == 0)
        {
            children.Add(SkylightUi.Tip(
                new ActionButton(compact ? "+" : "Add .exe", (Action)(() => { ui.LaunchConfigOpen = true; ui.NotifyChanged(); }), ButtonVariant.Primary)
                {
                    Density = Density.Compact,
                    Style = new Style { Width = Length.Percent(100) }
                },
                "Add SKSE64, Skyrim SE, or modding tools to Quick Launch",
                PortalPlacement.Right,
                new Style { Width = Length.Percent(100) }));
        }
        else
        {
            var primary = pinned[0];
            children.Add(SkylightUi.Tip(
                new ActionButton(compact ? "" : $"Launch {primary.Name}", (Action)(() => _ = LaunchTargetAsync(ui, primary)), ButtonVariant.Primary)
                {
                    Leading = SkylightIcons.Play(p.OnAccent, 12),
                    Density = Density.Compact,
                    Disabled = ui.IsBusyDeployingOrLaunching,
                    Style = new Style { Width = Length.Percent(100) }
                },
                $"Auto-deploys active mods & plugins, then launches {primary.Name} ({(string.IsNullOrWhiteSpace(primary.ExecutablePath) ? "Path not set" : primary.ExecutablePath)})",
                PortalPlacement.Right,
                new Style { Width = Length.Percent(100) }));

            if (!compact && pinned.Count > 1)
            {
                var secondary = pinned.Skip(1).Select(t => SkylightUi.Tip(
                    new ActionButton(t.Name, (Action)(() => _ = LaunchTargetAsync(ui, t)), ButtonVariant.Outline)
                    {
                        Density = Density.Compact,
                        Disabled = ui.IsBusyDeployingOrLaunching
                    },
                    $"Launch {t.Name} ({(string.IsNullOrWhiteSpace(t.ExecutablePath) ? "Path not set" : t.ExecutablePath)})",
                    PortalPlacement.Right)).ToList();
                children.Add(new Row { Gap = 4, FlexWrap = FlexWrap.Wrap, Children = secondary });
            }
        }

        return new Container
        {
            DefaultStyle = GooThemeService.CardStyle(p, new Edges(8)),
            Width = Length.Percent(100),
            Children = [new Column { Gap = 6, Width = Length.Percent(100), Children = children }]
        };
    }

    private static Blob BuildProfileCard(GooUiContext ui, SkylightThemePalette p, bool compact)
    {
        var state = ui.Controller.State;
        var activeName = string.IsNullOrWhiteSpace(state.ActiveProfileName) ? "Default" : state.ActiveProfileName;

        if (compact)
        {
            return SkylightUi.Tip(
                new ActionButton(
                    "",
                    (Action)(() => { ui.ProfileManagerOpen = true; ui.NotifyChanged(); }),
                    ButtonVariant.Outline)
                {
                    Leading = SkylightIcons.Profile(p.Accent, 15),
                    Density = Density.Compact,
                    AccessibilityName = $"Active Profile: {activeName}",
                    Style = new Style { Width = Length.Percent(100) }
                },
                $"Active profile: {activeName} (theme: {p.DisplayName})\nClick to switch, create, or theme profiles",
                PortalPlacement.Right,
                new Style { Width = Length.Percent(100) });
        }

        var profileItems = state.Profiles
            .Select(pr =>
            {
                var prTheme = GooThemeService.Resolve(pr.Theme);
                return new SelectionItem(pr.Name, $"{pr.Name} • {prTheme.DisplayName}");
            })
            .ToList();

        if (profileItems.Count == 0)
            profileItems.Add(new SelectionItem(activeName, activeName));

        return new Container
        {
            DefaultStyle = GooThemeService.CardStyle(p, new Edges(8)),
            Width = Length.Percent(100),
            Children =
            [
                new Column
                {
                    Gap = 6,
                    Width = Length.Percent(100),
                    Children =
                    [
                        new Row
                        {
                            Gap = 4,
                            AlignItems = AlignItems.Center,
                            Width = Length.Percent(100),
                            Children =
                            [
                                new Text { Content = "PROFILE", FontSize = 10.5, FontWeight = 700, Color = p.TextSecondary, Flex = 1 },
                                SkylightUi.Tip(
                                    new IconButton
                                    {
                                        Icon = SkylightIcons.Plus(p.TextPrimary, 13),
                                        Variant = ButtonVariant.Outline,
                                        Density = Density.Compact,
                                        AccessibilityName = "New Profile",
                                        OnClick = (Action)(() => { ui.ProfileManagerOpen = true; ui.NotifyChanged(); })
                                    },
                                    "Create, rename, duplicate, or theme profiles",
                                    PortalPlacement.Right),
                                SkylightUi.Tip(
                                    new IconButton
                                    {
                                        Icon = SkylightIcons.Settings(p.TextPrimary, 13),
                                        Variant = ButtonVariant.Outline,
                                        Density = Density.Compact,
                                        AccessibilityName = "Manage Profiles",
                                        OnClick = (Action)(() => { ui.ProfileManagerOpen = true; ui.NotifyChanged(); })
                                    },
                                    "Manage profiles and assign a different theme to each profile",
                                    PortalPlacement.Right)
                            ]
                        },
                        SkylightUi.Tip(
                            new ComboBox
                            {
                                Items = profileItems,
                                SelectedId = activeName,
                                Density = Density.Compact,
                                Style = new Style { Width = Length.Percent(100) },
                                OnSelect = (Action<string>)(name => _ = SwitchProfileAsync(ui, name))
                            },
                            $"Quick-switch active mod profile & its assigned theme ({activeName})",
                            PortalPlacement.Right,
                            new Style { Width = Length.Percent(100) })
                    ]
                }
            ]
        };
    }

    private static Blob BuildRailFooter(GooUiContext ui, SkylightThemePalette p, bool compact, int pendingCount)
    {
        var items = new List<Blob>();

        if (pendingCount > 0)
        {
            items.Add(SkylightUi.Tip(
                new ActionButton(
                    compact ? pendingCount.ToString() : (pendingCount == 1 ? "1 mod in queue" : $"{pendingCount} mods in queue"),
                    (Action)(() => ui.NavigateTo("nexus")),
                    ButtonVariant.Primary)
                {
                    Density = Density.Compact,
                    Style = new Style { Width = Length.Percent(100) }
                },
                $"{pendingCount} Nexus mod download(s) waiting in queue — click to view",
                PortalPlacement.Right,
                new Style { Width = Length.Percent(100) }));
        }

        if (!compact)
        {
            var gamePath = ui.Controller.State.Settings.GamePath;
            bool detected = !string.IsNullOrWhiteSpace(gamePath) && Directory.Exists(gamePath);
            items.Add(SkylightUi.Tip(
                new Column
                {
                    Gap = 2,
                    Padding = new Edges(2, 4, 0, 4),
                    Children =
                    [
                        new Text { Content = detected ? "Skyrim SE: Detected" : "Skyrim SE: Set path", FontSize = 11, Color = p.TextSecondary },
                        new Text { Content = $"{ui.Controller.State.Mods.Count} mods • {ui.Controller.Graph.Conflicts.Count} conflicts", FontSize = 11, Color = p.TextSecondary, TextTrimming = TextTrimming.Ellipsis }
                    ]
                },
                detected ? $"Skyrim path: {gamePath}" : "Set your Skyrim Special Edition folder in Settings",
                PortalPlacement.Right,
                new Style { Width = Length.Percent(100) }));
        }

        return new Column { Gap = 6, Width = Length.Percent(100), Children = items };
    }

    private static Blob BuildBottomActivityBar(GooUiContext ui, SkylightThemePalette p)
    {
        Tone barTone;
        Color barColor;
        string pctLabel;
        double value;

        switch (ui.CurrentActivityKind)
        {
            case ActivityKind.Deploying:
                barTone = Tone.Warning;
                barColor = p.DeployOrange;
                value = ui.CurrentActivityPercent;
                pctLabel = $"{value:N0}%";
                break;
            case ActivityKind.Downloading:
                barTone = Tone.Info;
                barColor = p.DownloadBlue;
                value = ui.CurrentActivityPercent;
                pctLabel = $"{value:N0}%";
                break;
            default:
                barTone = Tone.Success;
                barColor = p.ReadyGreen;
                value = 100;
                pctLabel = "Ready";
                break;
        }

        return SkylightUi.Tip(
            new Container
            {
                DefaultStyle = new Style
                {
                    Width = Length.Percent(100),
                    BackgroundColor = p.Rail,
                    BorderColor = p.Border,
                    BorderWidth = new Edges(1, 0, 0, 0),
                    Padding = new Edges(7, 14, 9, 14)
                },
                Children =
                [
                    new Column
                    {
                        Gap = 5,
                        Width = Length.Percent(100),
                        Children =
                        [
                            new Row
                            {
                                Gap = 10,
                                Width = Length.Percent(100),
                                AlignItems = AlignItems.Center,
                                Children =
                                [
                                    new Text { Content = ui.CurrentActivityMessage, FontSize = 11.5, Color = p.TextPrimary, Flex = 1, MinWidth = 0, TextTrimming = TextTrimming.Ellipsis },
                                    new Text { Content = pctLabel, FontSize = 11, FontWeight = 600, Color = barColor }
                                ]
                            },
                            new ProgressBar
                            {
                                Value = value,
                                Tone = barTone,
                                FillStyle = new Style { BackgroundColor = barColor },
                                Style = new Style { Width = Length.Percent(100), Height = 8 }
                            }
                        ]
                    }
                ]
            },
            $"Status: {ui.CurrentActivityMessage} (Green = Ready, Orange = Deploying, Blue = Downloading)",
            PortalPlacement.Top,
            new Style { Width = Length.Percent(100) });
    }

    private static async Task SwitchProfileAsync(GooUiContext ui, string profileName)
    {
        if (string.Equals(ui.Controller.State.ActiveProfileName, profileName, StringComparison.OrdinalIgnoreCase))
            return;

        await ui.Controller.SwitchProfileAsync(profileName);
        GooThemeService.ApplyToWindow(ui.MainWindow, ui.Controller.State.Settings.Theme);
        ui.ShowToast("Profile switched", $"Active profile: '{profileName}'. Click Deploy when ready to apply to Data.", Tone.Info);
    }

    private static async Task ToggleCompactAsync(GooUiContext ui)
    {
        ui.Controller.State.Settings.CompactSidebar = !ui.Controller.State.Settings.CompactSidebar;
        await ui.Controller.SaveOnlyAsync();
    }

    private static async Task LaunchTargetAsync(GooUiContext ui, LaunchTarget target)
    {
        if (ui.IsBusyDeployingOrLaunching)
            return;

        if (string.IsNullOrWhiteSpace(target.ExecutablePath) || !File.Exists(target.ExecutablePath))
        {
            var ask = await ui.ShowConfirmAsync(
                "Locate Executable",
                $"Executable for '{target.Name}' was not found.\nBrowse for the .exe now?",
                "Browse...",
                Tone.Info);
            if (!ask)
                return;

            var exe = await ui.PickOpenFileAsync($"Locate {target.Name}", ui.Controller.State.Settings.GamePath, new FileDialogFilter("Executables (*.exe)", "*.exe"));
            if (string.IsNullOrWhiteSpace(exe))
                return;

            target.ExecutablePath = exe;
            target.WorkingDirectory ??= Path.GetDirectoryName(exe);
            await ui.Controller.SaveOnlyAsync();
        }

        ui.IsBusyDeployingOrLaunching = true;
        ui.NotifyChanged();
        try
        {
            var settings = ui.Controller.State.Settings;
            var exeName = Path.GetFileName(target.ExecutablePath);
            bool isExternalLoot = target.Id.Equals("loot", StringComparison.OrdinalIgnoreCase) ||
                                  exeName.Equals("LOOT.exe", StringComparison.OrdinalIgnoreCase);

            if (settings.AutoDeployOnLaunch &&
                !isExternalLoot &&
                !string.IsNullOrWhiteSpace(settings.GameDataPath) &&
                Directory.Exists(settings.GameDataPath))
            {
                var deployRes = await ui.Controller.DeployAsync();
                ui.ShowToast(
                    $"Launched {target.Name}",
                    $"Auto-deployed ({deployRes.DeployedFiles} updated, {deployRes.UnchangedFiles} synced, {deployRes.ElapsedMilliseconds} ms).",
                    Tone.Success);
            }

            await ui.Controller.LaunchTargetAsync(target);
        }
        catch (Exception ex)
        {
            await ui.ShowInfoAsync("Launch Error", ex.Message, Tone.Danger);
        }
        finally
        {
            ui.IsBusyDeployingOrLaunching = false;
            ui.NotifyChanged();
        }
    }
}
