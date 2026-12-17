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
        bool compact = ctrl.State.Settings.CompactSidebar || winW < 1024;

        int pendingDownloads = ctrl.State.DownloadQueue.Count(q => q.Status is "Pending" or "Downloading" or "Installing");
        int failedDownloads = ctrl.State.DownloadQueue.Count(q => q.Status == "Failed");
        int missingMasters = ctrl.Plugins.Count(pl => pl.Enabled && pl.MissingMasters.Count > 0);
        int conflicts = ctrl.Graph.Conflicts.Count;

        var rail = BuildRail(ui, p, compact, pendingDownloads, failedDownloads, missingMasters, conflicts, winW);
        var topBar = BuildTopBar(ui, p, compact, winW);
        var bottomBar = BuildBottomActivityBar(ui, p, conflicts);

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
            Height = Length.Percent(100),
            Children =
            [
                rail,
                new Column
                {
                    Flex = 1,
                    MinWidth = 0,
                    Height = Length.Percent(100),
                    BackgroundColor = p.Surface,
                    Children =
                    [
                        topBar,
                        new Container
                        {
                            DefaultStyle = new Style { Flex = 1, MinHeight = 0, Width = Length.Percent(100), BackgroundColor = p.Surface },
                            Children = [activePage]
                        },
                        bottomBar
                    ]
                }
            ]
        };

        var rootLayers = new List<Blob> { mainBody };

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
        if (ui.InstallLinkModalOpen)
            rootLayers.Add(Cell.Mount<GooUiContext, InstallLinkModalCell>(ui, "modal-install-link"));
        if (ui.MiniBrowserModalOpen && ui.MiniBrowserTarget != null)
            rootLayers.Add(Cell.Mount<GooUiContext, MiniBrowserModalCell>(ui, "modal-mini-browser"));

        if (ui.ConfirmOpen)
            rootLayers.Add(SkylightUi.ConfirmDialog(ui, p));

        return new Container
        {
            DefaultStyle = new Style { Width = Length.Percent(100), Height = Length.Percent(100), BackgroundColor = p.Surface },
            Children = rootLayers
        };
    }

    /* ======================================================================
       Sidebar
       ====================================================================== */

    private static Blob BuildRail(
        GooUiContext ui,
        SkylightThemePalette p,
        bool compact,
        int pendingDownloads,
        int failedDownloads,
        int missingMasters,
        int conflicts,
        double winW)
    {
        var ctrl = ui.Controller;
        var settings = ctrl.State.Settings;

        var primary = settings.LaunchTargets
            .Where(t => t.ShowInQuickLaunch)
            .OrderByDescending(t => t.IsPrimary)
            .FirstOrDefault() ?? settings.LaunchTargets.FirstOrDefault();

        Blob launchButton = SkylightUi.Tip(
            SkylightUi.Press(new Container
            {
                DefaultStyle = new Style
                {
                    Width = 34,
                    Height = 34,
                    BorderRadius = p.Radius(10),
                    BackgroundColor = p.Accent,
                    AlignItems = AlignItems.Center,
                    JustifyContent = JustifyContent.Center,
                    FlexShrink = 0,
                    Cursor = Cursor.Pointer,
                    Opacity = ui.IsBusyDeployingOrLaunching ? 0.55 : 1
                },
                HoverStyle = new Style { BackgroundColor = Color.Lerp(p.Accent, Color.White, 0.12) },
                OnClick = (Action)(() =>
                {
                    if (primary != null)
                        _ = LaunchTargetAsync(ui, primary);
                    else
                    {
                        ui.LaunchConfigOpen = true;
                        ui.NotifyChanged();
                    }
                }),
                Children = [SkylightIcons.Play(p.OnAccent, 17)]
            }, primary != null ? $"Launch {primary.Name}" : "Configure launch buttons"),
            primary != null ? $"Launch {primary.Name} (auto-deploys pending changes first)" : "Configure launch buttons",
            PortalPlacement.Right);

        var brandChildren = new List<Blob> { launchButton };
        if (!compact)
        {
            brandChildren.Add(new Column
            {
                Gap = 0,
                MinWidth = 0,
                Flex = 1,
                Children =
                [
                    new Text { Content = "Skylight", FontSize = 15, FontWeight = 700, Color = p.TextPrimary, TextWrap = TextWrap.NoWrap, TextMaxLines = 1 },
                    new Text { Content = "Mod manager", FontSize = 11, Color = p.TextSecondary, TextWrap = TextWrap.NoWrap, TextMaxLines = 1 }
                ]
            });
        }

        Blob brand = new Row
        {
            Gap = 9,
            AlignItems = AlignItems.Center,
            Width = Length.Percent(100),
            Padding = compact ? new Edges(2, 0, 6, 0) : new Edges(2, 6, 6, 6),
            JustifyContent = compact ? JustifyContent.Center : JustifyContent.Start,
            Children = brandChildren
        };

        var navChildren = new List<Blob>
        {
            BuildNavGroup(p, compact, "Library",
            [
                BuildNavItem(ui, p, compact, "mods", "Mods", SkylightIcons.Mods, null, null,
                    "Manage installed mods, priority load order, categories, and deploy"),
                BuildNavItem(ui, p, compact, "graph", "Override Graph", SkylightIcons.Graph,
                    conflicts > 0 ? conflicts.ToString() : null, "warn",
                    "Inspect mod file overrides in an interactive node graph or matrix"),
                BuildNavItem(ui, p, compact, "plugins", "Plugins & LOOT", SkylightIcons.Plugins,
                    missingMasters > 0 ? $"!{missingMasters}" : null, "loss",
                    missingMasters > 0
                        ? $"{SkylightUi.Count(missingMasters, "plugin is", "plugins are")} missing a required master"
                        : "Reorder .esm/.esl/.esp plugins, check masters, and run LOOT sorting")
            ]),
            BuildNavGroup(p, compact, "Tools",
            [
                BuildNavItem(ui, p, compact, "checkpoints", "Checkpoints", SkylightIcons.History, null, null,
                    "Browse Git snapshots of your mod/plugin config and revert safely"),
                BuildNavItem(ui, p, compact, "logs", "Logs & Crashes", SkylightIcons.Logs, null, null,
                    "Read SKSE64, Papyrus, CrashLogger, and Skylight diagnostic logs"),
                BuildNavItem(ui, p, compact, "nexus", "Nexus Mods", SkylightIcons.Cloud,
                    pendingDownloads > 0 ? pendingDownloads.ToString() : (failedDownloads > 0 ? $"!{failedDownloads}" : null),
                    failedDownloads > 0 && pendingDownloads == 0 ? "loss" : null,
                    "Search Nexus Mods, manage queued downloads, or install nxm:// links")
            ]),
            BuildNavGroup(p, compact, "System",
            [
                BuildNavItem(ui, p, compact, "import", "Import / Export", SkylightIcons.ImportExport, null, null,
                    "Export/import JSON mod profiles or migrate setups from Vortex")
            ])
        };

        Blob settingsItem = BuildNavItem(ui, p, compact, "settings", "Settings & Themes", SkylightIcons.Settings, null, null,
            "Configure game folders, themes, Nexus key, and MCP");

        Blob collapseButton = SkylightUi.Tip(
            SkylightUi.Press(new Container
            {
                DefaultStyle = new Style
                {
                    Width = Length.Percent(100),
                    Height = 30,
                    BorderRadius = p.Radius(6),
                    AlignItems = AlignItems.Center,
                    JustifyContent = JustifyContent.Center,
                    Cursor = Cursor.Pointer
                },
                HoverStyle = new Style { BackgroundColor = p.Hover },
                OnClick = (Action)(() => _ = ToggleCompactAsync(ui)),
                Children =
                [
                    new Row
                    {
                        Gap = 6,
                        AlignItems = AlignItems.Center,
                        JustifyContent = JustifyContent.Center,
                        Children = compact
                            ? [SkylightIcons.Collapse(p.TextSecondary, 15)]
                            : [
                                SkylightIcons.Collapse(p.TextSecondary, 14),
                                new Text { Content = "Collapse", FontSize = 11.5, FontWeight = 600, Color = p.TextSecondary, TextWrap = TextWrap.NoWrap, TextMaxLines = 1 }
                              ]
                    }
                ]
            }, compact ? "Expand sidebar" : "Collapse sidebar"),
            compact ? "Expand navigation sidebar" : "Collapse sidebar to icons",
            PortalPlacement.Right,
            new Style { Width = Length.Percent(100) });

        return new Container
        {
            DefaultStyle = new Style
            {
                Width = compact ? 64 : 232,
                Height = Length.Percent(100),
                BackgroundColor = p.Rail,
                BorderEndColor = p.Border,
                BorderEndWidth = 1,
                Padding = compact ? new Edges(14, 8, 10, 8) : new Edges(14, 10, 10, 10),
                FlexShrink = 0
            },
            Children =
            [
                new Column
                {
                    Gap = 10,
                    Width = Length.Percent(100),
                    Height = Length.Percent(100),
                    Children =
                    [
                        brand,
                        new Container
                        {
                            DefaultStyle = new Style { Flex = 1, MinHeight = 0, Width = Length.Percent(100), OverflowY = Overflow.Scroll },
                            Children =
                            [
                                new Column { Gap = 14, Width = Length.Percent(100), Children = navChildren }
                            ]
                        },
                        new Column
                        {
                            Gap = 6,
                            Width = Length.Percent(100),
                            Children =
                            [
                                settingsItem,
                                new Container { DefaultStyle = new Style { Height = 1, BackgroundColor = p.SubtleBorder, Width = Length.Percent(100), Margin = new Edges(4, 0) } },
                                collapseButton
                            ]
                        }
                    ]
                }
            ]
        };
    }

    private static Blob BuildNavGroup(SkylightThemePalette p, bool compact, string label, Blob[] items)
    {
        var children = new List<Blob>();
        if (!compact)
        {
            children.Add(new Text
            {
                Content = label,
                FontSize = 11.5,
                FontWeight = 600,
                Color = p.TextSecondary,
                Padding = new Edges(0, 9, 4, 9),
                TextWrap = TextWrap.NoWrap,
                TextMaxLines = 1
            });
        }
        children.AddRange(items);
        return new Column { Gap = 2, Width = Length.Percent(100), Children = children };
    }

    private static Blob BuildNavItem(
        GooUiContext ui,
        SkylightThemePalette p,
        bool compact,
        string id,
        string label,
        Func<Color, double, Blob> iconFactory,
        string? badge,
        string? badgeTone,
        string tooltip)
    {
        bool active = string.Equals(ui.ActiveNavId, id, StringComparison.OrdinalIgnoreCase);
        var rowChildren = new List<Blob>();

        if (active && !compact)
        {
            rowChildren.Add(new Container
            {
                DefaultStyle = new Style { Width = 3, Height = 15, BorderRadius = p.Radius(2), BackgroundColor = p.Accent, FlexShrink = 0 }
            });
        }

        rowChildren.Add(iconFactory(active ? p.TextPrimary : p.TextSecondary, 16));

        if (!compact)
        {
            rowChildren.Add(new Text
            {
                Content = label,
                FontSize = 12.5,
                FontWeight = active ? 600 : 500,
                Color = p.TextPrimary,
                Flex = 1,
                MinWidth = 0,
                TextWrap = TextWrap.NoWrap,
                TextMaxLines = 1,
                TextTrimming = TextTrimming.Ellipsis
            });
        }

        if (!string.IsNullOrWhiteSpace(badge))
        {
            var bg = badgeTone == "loss" ? p.Loss.WithAlpha(0.18) : (badgeTone == "warn" ? p.Warning.WithAlpha(0.18) : p.Accent.WithAlpha(0.18));
            var fg = badgeTone == "loss" ? p.Loss : (badgeTone == "warn" ? p.Warning : p.AccentText);
            rowChildren.Add(new Container
            {
                DefaultStyle = new Style
                {
                    Padding = new Edges(1, 6),
                    BorderRadius = p.Radius(9),
                    BackgroundColor = bg,
                    FlexShrink = 0
                },
                Children =
                [
                    new Text { Content = badge, FontSize = 11, FontWeight = 700, Color = fg, TextWrap = TextWrap.NoWrap, TextMaxLines = 1 }
                ]
            });
        }

        var btn = SkylightUi.Press(new Container
        {
            DefaultStyle = new Style
            {
                Width = Length.Percent(100),
                Height = compact ? 36 : 34,
                Padding = compact ? new Edges(0) : new Edges(0, 9),
                BorderRadius = p.Radius(7),
                BackgroundColor = active ? p.Selection : Color.Transparent,
                BorderColor = active ? p.Accent.WithAlpha(0.45) : Color.Transparent,
                BorderWidth = 1,
                Cursor = Cursor.Pointer,
                FlexDirection = FlexDirection.Row, AlignItems = AlignItems.Center,
                JustifyContent = compact ? JustifyContent.Center : JustifyContent.Start
            },
            HoverStyle = active ? null : new Style { BackgroundColor = p.Hover },
            OnClick = (Action)(() => ui.NavigateTo(id)),
            Children =
            [
                new Row
                {
                    Gap = compact ? 0 : 10,
                    Width = Length.Percent(100),
                    AlignItems = AlignItems.Center,
                    JustifyContent = compact ? JustifyContent.Center : JustifyContent.Start,
                    Children = rowChildren
                }
            ]
        }, string.IsNullOrWhiteSpace(badge) ? label : $"{label}, {badge}", active);

        return SkylightUi.Tip(
            btn,
            tooltip,
            compact ? PortalPlacement.Right : PortalPlacement.Top,
            new Style { Width = Length.Percent(100) },
            320);
    }

    /* ======================================================================
       Top bar
       ====================================================================== */

    private static Blob BuildTopBar(GooUiContext ui, SkylightThemePalette p, bool compact, double winW)
    {
        var ctrl = ui.Controller;
        var settings = ctrl.State.Settings;

        var tools = settings.LaunchTargets
            .Where(t => t.ShowInQuickLaunch && !t.IsPrimary)
            .OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var leftChildren = new List<Blob>();
        foreach (var t in tools)
        {
            var target = t;
            Blob icon = target.IconName switch
            {
                "Rocket" => SkylightIcons.Play(p.TextSecondary, 15),
                "Window" => SkylightIcons.Window(p.TextSecondary, 15),
                "Pencil" => SkylightIcons.Pencil(p.TextSecondary, 15),
                "Box" => SkylightIcons.Box(p.TextSecondary, 15),
                "Git" => SkylightIcons.Git(p.TextSecondary, 15),
                _ => SkylightIcons.Play(p.TextSecondary, 14)
            };
            leftChildren.Add(SkylightUi.Tip(
                new IconButton
                {
                    Icon = icon,
                    Variant = ButtonVariant.Outline,
                    Density = Density.Compact,
                    Disabled = ui.IsBusyDeployingOrLaunching,
                    AccessibilityName = $"Launch {target.Name}",
                    OnClick = (Action)(() => _ = LaunchTargetAsync(ui, target))
                },
                $"Launch {target.Name} ({(string.IsNullOrWhiteSpace(target.ExecutablePath) ? "path not set" : target.ExecutablePath)})",
                PortalPlacement.Bottom));
        }

        leftChildren.Add(SkylightUi.Tip(
            new IconButton
            {
                Icon = SkylightIcons.Settings(p.TextSecondary, 15),
                Variant = ButtonVariant.Outline,
                Density = Density.Compact,
                AccessibilityName = "Configure launch options",
                OnClick = (Action)(() => { ui.LaunchConfigOpen = true; ui.NotifyChanged(); })
            },
            "Configure launch options (executables, arguments, pin order)",
            PortalPlacement.Bottom));

        var rightChildren = new List<Blob>();

        if (ctrl.HasPendingDeploymentChanges)
        {
            rightChildren.Add(SkylightUi.Tip(
                new Container
                {
                    DefaultStyle = new Style
                    {
                        Padding = new Edges(3, 9),
                        BorderRadius = p.Radius(12),
                        BackgroundColor = p.Warning.WithAlpha(0.18),
                        FlexDirection = FlexDirection.Row, AlignItems = AlignItems.Center
                    },
                    Children =
                    [
                        new Row
                        {
                            Gap = 5,
                            AlignItems = AlignItems.Center,
                            Children =
                            [
                                SkylightIcons.Clock(p.Warning, 13),
                                new Text { Content = "Unapplied changes", FontSize = 11, FontWeight = 600, Color = p.Warning, TextWrap = TextWrap.NoWrap, TextMaxLines = 1 }
                            ]
                        }
                    ]
                },
                "These changes deploy automatically when you launch the game",
                PortalPlacement.Bottom));
        }

        rightChildren.Add(SkylightUi.Tip(
            new ActionButton(
                ui.IsBusyDeployingOrLaunching ? "Deploying..." : "Manually Deploy",
                (Action)(() => _ = DeployFromTopBarAsync(ui)),
                ButtonVariant.Primary)
            {
                Leading = SkylightIcons.Bolt(p.OnAccent, 13),
                Density = Density.Compact,
                Disabled = ui.IsBusyDeployingOrLaunching
            },
            "Mods also deploy automatically when you launch the game. Use this only to deploy now.",
            PortalPlacement.Bottom));

        rightChildren.Add(SkylightUi.Tip(
            new ActionButton("Purge", (Action)(() => _ = PurgeFromTopBarAsync(ui)), ButtonVariant.Ghost)
            {
                Leading = SkylightIcons.Purge(p.TextSecondary, 14),
                Density = Density.Compact,
                Disabled = ui.IsBusyDeployingOrLaunching
            },
            "Remove Skylight-deployed files from Skyrim Data",
            PortalPlacement.Bottom));

        rightChildren.Add(SkylightUi.Divider(p));

        var profileItems = ctrl.State.Profiles
            .Select(pr => new SelectionItem(pr.Name, pr.Name))
            .ToList();
        var activeProfile = string.IsNullOrWhiteSpace(ctrl.State.ActiveProfileName) ? "Default" : ctrl.State.ActiveProfileName;
        if (profileItems.Count == 0)
            profileItems.Add(new SelectionItem(activeProfile, activeProfile));

        rightChildren.Add(SkylightUi.Tip(
            new ComboBox
            {
                AccessibilityName = "Profile",
                Items = profileItems,
                SelectedId = activeProfile,
                Density = Density.Compact,
                Style = new Style { Width = compact ? 132 : 170 },
                OnSelect = (Action<string>)(name => _ = SwitchProfileAsync(ui, name))
            },
            "Switch profile. Each profile keeps its own mod list and theme.",
            PortalPlacement.Bottom));

        rightChildren.Add(SkylightUi.Tip(
            new IconButton
            {
                Icon = SkylightIcons.Palette(p.TextSecondary, 15),
                Variant = ButtonVariant.Outline,
                Density = Density.Compact,
                AccessibilityName = "Cycle theme",
                OnClick = (Action)(() => _ = CycleThemeAsync(ui))
            },
            $"Cycle theme (current: {p.DisplayName})",
            PortalPlacement.Bottom));

        return new Container
        {
            DefaultStyle = new Style
            {
                Height = 54,
                Width = Length.Percent(100),
                BackgroundColor = p.Rail,
                BorderColor = p.Border,
                BorderWidth = new Edges(0, 0, 1, 0),
                Padding = new Edges(0, 16, 0, 18),
                FlexShrink = 0,
                FlexDirection = FlexDirection.Row, AlignItems = AlignItems.Center
            },
            Children =
            [
                new Row
                {
                    Width = Length.Percent(100),
                    Height = Length.Percent(100),
                    AlignItems = AlignItems.Center,
                    Gap = 10,
                    Children =
                    [
                        new Row
                        {
                            Gap = 5,
                            AlignItems = AlignItems.Center,
                            Flex = 1,
                            MinWidth = 0,
                            Children = leftChildren
                        },
                        new Row
                        {
                            Gap = 8,
                            AlignItems = AlignItems.Center,
                            Children = rightChildren
                        }
                    ]
                }
            ]
        };
    }

    /* ======================================================================
       Status bar
       ====================================================================== */

    private static Blob BuildBottomActivityBar(GooUiContext ui, SkylightThemePalette p, int conflicts)
    {
        Tone barTone;
        Color barColor;

        switch (ui.CurrentActivityKind)
        {
            case ActivityKind.Deploying:
                barTone = Tone.Warning;
                barColor = p.DeployOrange;
                break;
            case ActivityKind.Downloading:
                barTone = Tone.Info;
                barColor = p.DownloadBlue;
                break;
            default:
                barTone = Tone.Success;
                barColor = p.ReadyGreen;
                break;
        }

        int enabled = ui.Controller.State.Mods.Count(m => m.Enabled);

        Blob bar = new Container
        {
            DefaultStyle = new Style
            {
                Width = Length.Percent(100),
                BackgroundColor = p.Rail,
                BorderColor = p.Border,
                BorderWidth = new Edges(1, 0, 0, 0),
                FlexShrink = 0
            },
            Children =
            [
                new Column
                {
                    Gap = 0,
                    Width = Length.Percent(100),
                    Children =
                    [
                        ui.CurrentActivityKind == ActivityKind.Idle
                        ? new Container { DefaultStyle = new Style { Width = Length.Percent(100), Height = 3 } }
                        : new ProgressBar
                        {
                            Value = ui.CurrentActivityPercent,
                            Tone = barTone,
                            FillStyle = new Style { BackgroundColor = barColor },
                            Style = new Style { Width = Length.Percent(100), Height = 3 }
                        },
                        new Row
                        {
                            Gap = 8,
                            Width = Length.Percent(100),
                            Height = 31,
                            Padding = new Edges(0, 16),
                            AlignItems = AlignItems.Center,
                            Children =
                            [
                                new Container { DefaultStyle = new Style { Width = 7, Height = 7, BorderRadius = p.Radius(4), BackgroundColor = barColor, FlexShrink = 0 } },
                                new Text
                                {
                                    Content = ui.CurrentActivityMessage,
                                    FontSize = 11.5,
                                    Color = p.TextPrimary,
                                    Flex = 1,
                                    MinWidth = 0,
                                    TextWrap = TextWrap.NoWrap,
                                    TextMaxLines = 1,
                                    TextTrimming = TextTrimming.Ellipsis
                                },
                                new Text { Content = $"{enabled} active", FontSize = 11.5, Color = p.TextSecondary, TextWrap = TextWrap.NoWrap, TextMaxLines = 1 },
                                new Text { Content = "·", FontSize = 11.5, Color = p.TextSecondary, TextWrap = TextWrap.NoWrap, TextMaxLines = 1 },
                                new Text { Content = SkylightUi.Count(conflicts, "conflict"), FontSize = 11.5, Color = p.TextSecondary, TextWrap = TextWrap.NoWrap, TextMaxLines = 1 },
                                new Text { Content = "·", FontSize = 11.5, Color = p.TextSecondary, TextWrap = TextWrap.NoWrap, TextMaxLines = 1 },
                                new Text { Content = SkylightUi.Count(ui.Controller.Checkpoints.Count, "checkpoint"), FontSize = 11.5, Color = p.TextSecondary, TextWrap = TextWrap.NoWrap, TextMaxLines = 1 },
                                new Text { Content = "Skylight 2.0", FontSize = 11, Color = p.TextSecondary.WithAlpha(0.7), TextWrap = TextWrap.NoWrap, TextMaxLines = 1 }
                            ]
                        }
                    ]
                }
            ]
        };

        return bar;
    }

    /* ======================================================================
       Actions
       ====================================================================== */

    private static async Task DeployFromTopBarAsync(GooUiContext ui)
    {
        if (ui.IsBusyDeployingOrLaunching || string.IsNullOrWhiteSpace(ui.Controller.State.Settings.GamePath))
        {
            if (string.IsNullOrWhiteSpace(ui.Controller.State.Settings.GamePath))
                await ui.ShowInfoAsync("Skyrim Path Missing", "Set your Skyrim Special Edition folder in Settings & Themes first.", Tone.Warning);
            return;
        }

        ui.IsBusyDeployingOrLaunching = true;
        ui.NotifyChanged();
        try
        {
            var result = await ui.Controller.DeployAsync();
            ui.ShowToast("Deployment complete",
                $"{result.DeployedFiles} updated • {result.UnchangedFiles} unchanged • {result.ElapsedMilliseconds} ms",
                Tone.Success);
        }
        catch (Exception ex)
        {
            await ui.ShowInfoAsync("Deployment Failed", ex.Message, Tone.Danger);
        }
        finally
        {
            ui.IsBusyDeployingOrLaunching = false;
            ui.NotifyChanged();
        }
    }

    private static async Task PurgeFromTopBarAsync(GooUiContext ui)
    {
        if (ui.IsBusyDeployingOrLaunching)
            return;

        if (!await ui.ShowConfirmAsync(
                "Purge deployed files?",
                "Skylight will remove the files it deployed to Skyrim Data.\nUnmanaged game files are not touched. Mods deploy again automatically on launch.",
                "Purge files",
                Tone.Warning))
            return;

        ui.IsBusyDeployingOrLaunching = true;
        ui.NotifyChanged();
        try
        {
            int removed = await ui.Controller.PurgeAsync();
            ui.ShowToast("Purge complete", $"Removed {removed} deployed files from Skyrim Data.", Tone.Info);
        }
        catch (Exception ex)
        {
            await ui.ShowInfoAsync("Purge Failed", ex.Message, Tone.Danger);
        }
        finally
        {
            ui.IsBusyDeployingOrLaunching = false;
            ui.NotifyChanged();
        }
    }

    private static async Task CycleThemeAsync(GooUiContext ui)
    {
        var settings = ui.Controller.State.Settings;
        var next = GooThemeService.CycleNext(ui.MainWindow, settings.DisableRounding);
        await ui.Controller.SetProfileThemeAsync(ui.Controller.State.ActiveProfileName, next.Id);
        ui.ShowToast("Theme applied", next.DisplayName, Tone.Success);
    }

    private static async Task SwitchProfileAsync(GooUiContext ui, string profileName)
    {
        if (string.Equals(ui.Controller.State.ActiveProfileName, profileName, StringComparison.OrdinalIgnoreCase))
            return;

        await ui.Controller.SwitchProfileAsync(profileName);
        var settings = ui.Controller.State.Settings;
        GooThemeService.ApplyToWindow(ui.MainWindow, settings.Theme, settings.DisableRounding);
        ui.ShowToast("Profile switched", $"Active profile: '{profileName}'. Changes deploy automatically when you launch the game.", Tone.Info);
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
