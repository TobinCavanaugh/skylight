using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Goo;
using Goo.Widgets;
using Skylight.App.Services;
using Skylight.Core.Models;
using Skylight.Core.Services;

namespace Skylight.App.Views;

public sealed record PluginRow(
    PluginEntry Plugin,
    string? SlotLabel,
    bool Enabled,
    bool CanToggle,
    string FileName,
    string TypeBadge,
    string ModName,
    IReadOnlyList<string> Masters,
    IReadOnlyList<string> MissingMasters,
    string StatusText);

public sealed class PluginsView : PageCell
{
    private string _filter = string.Empty;
    private string _viewFilter = "all";
    private string? _selectedPlugin;
    private HashSet<string> _selectedPlugins = new(StringComparer.OrdinalIgnoreCase);
    private string? _lootSummary;
    private bool _contextMenuOpen;
    private Point _contextMenuPoint;
    private PluginEntry? _contextPlugin;
    private long _lastRowContextTickMs;
    private readonly ElementHandle _gridViewportHandle = new();

    protected override void Mounted()
    {
        base.Mounted();
        Props.ViewShortcutPressed += HandleShortcut;
    }

    protected override void Unmounting()
    {
        Props.ViewShortcutPressed -= HandleShortcut;
        base.Unmounting();
    }

    protected override Blob Build()
    {
        var ui = Props;
        var ctrl = ui.Controller;
        var p = GooThemeService.Current;
        var slots = LootService.ComputePluginSlots(ctrl.Plugins);

        var ordered = ctrl.Plugins.OrderBy(pl => pl.LoadOrder).ToList();

        int activeCount = ordered.Count(pl => pl.Enabled);
        int missingCount = ordered.Count(pl => pl.Enabled && pl.MissingMasters.Count > 0);
        int heavyCount = ordered.Count(pl => pl.Enabled && !pl.IsLight);
        int lightCount = ordered.Count(pl => pl.Enabled && pl.IsLight);

        var allFiltered = ordered.Where(pl =>
            (_viewFilter != "enabled" || pl.Enabled) &&
            (_viewFilter != "issues" || (pl.Enabled && pl.MissingMasters.Count > 0)) &&
            (string.IsNullOrWhiteSpace(_filter) ||
             pl.FileName.Contains(_filter, StringComparison.OrdinalIgnoreCase) ||
             (pl.ModName?.Contains(_filter, StringComparison.OrdinalIgnoreCase) ?? false) ||
             pl.TypeBadge.Contains(_filter, StringComparison.OrdinalIgnoreCase) ||
             pl.Masters.Any(m => m.Contains(_filter, StringComparison.OrdinalIgnoreCase)) ||
             pl.MissingMasters.Any(m => m.Contains(_filter, StringComparison.OrdinalIgnoreCase))));

        var rows = allFiltered
            .Select(pl => new PluginRow(
                Plugin: pl,
                SlotLabel: pl.Enabled && slots.SlotLabels.TryGetValue(pl.FileName, out var slotLabel) && slotLabel != "-" ? slotLabel : null,
                Enabled: pl.Enabled,
                CanToggle: !pl.IsBaseGame,
                FileName: pl.FileName,
                TypeBadge: pl.TypeBadge,
                ModName: string.IsNullOrWhiteSpace(pl.ModName) ? "Base / Unmanaged" : pl.ModName,
                Masters: pl.Masters,
                MissingMasters: pl.MissingMasters,
                StatusText: pl.IsBaseGame
                    ? "Base Game"
                    : (!pl.Enabled
                        ? "Disabled"
                        : (pl.MissingMasters.Count > 0 ? $"Missing: {pl.MissingMasters[0]}" : "OK"))))
            .ToList();

        _selectedPlugins.RemoveWhere(id => !ctrl.Plugins.Any(pl => pl.FileName.Equals(id, StringComparison.OrdinalIgnoreCase)));

        double winW = ui.MainWindow.NativeWidth > 0 ? ui.MainWindow.NativeWidth : 1280;
        bool narrow = winW < 980;
        bool ultraNarrow = winW < 820;

        var columns = new List<DataGridColumn<PluginRow>>
        {
            new()
            {
                Id = "idx",
                Header = "Slot",
                HeaderContent = HeaderCell("Slot", p),
                Width = 74,
                MinWidth = 60,
                Resizable = false,
                Value = r => r.SlotLabel ?? "—",
                Cell = r => RowCell(r, r.SlotLabel == null
                    ? new Text { Content = "—", FontFamily = "Consolas", FontSize = 12, Color = p.TextSecondary.WithAlpha(0.6), TextWrap = TextWrap.NoWrap, TextMaxLines = 1 }
                    : new Container
                    {
                        DefaultStyle = new Style
                        {
                            Padding = new Edges(2, 7),
                            BackgroundColor = p.Header,
                            BorderColor = r.SlotLabel == "OVER!" ? p.Loss : p.Border,
                            BorderWidth = 1,
                            BorderRadius = p.Radius(6),
                            FlexShrink = 0
                        },
                        Children =
                        [
                            new Text
                            {
                                Content = r.SlotLabel,
                                FontFamily = "Consolas",
                                FontSize = 11,
                                FontWeight = 700,
                                Color = r.SlotLabel == "OVER!" ? p.Loss : p.TextPrimary,
                                TextWrap = TextWrap.NoWrap,
                                TextMaxLines = 1
                            }
                        ]
                    })
            },
            new()
            {
                Id = "on",
                Header = "On",
                HeaderContent = HeaderCell("On", p, center: true),
                Width = 42,
                MinWidth = 42,
                MaxWidth = 42,
                Resizable = false,
                Alignment = TextAlign.Center,
                Value = r => r.Enabled ? "1" : "0",
                Cell = r => RowCell(
                    r,
                    SkylightUi.Tip(
                        new Checkbox
                        {
                            AccessibilityName = $"Enable {r.Plugin.FileName}",
                            Value = r.Enabled,
                            Disabled = !r.CanToggle,
                            Density = Density.Compact,
                            OnChange = (Action<bool>)(v => TogglePluginFast(r.Plugin, v))
                        },
                        !r.CanToggle
                            ? $"{r.FileName} is a base Skyrim master and always stays active"
                            : (r.Enabled ? $"Disable plugin '{r.FileName}'" : $"Enable plugin '{r.FileName}'")),
                    center: true)
            },
            new()
            {
                Id = "plugin",
                Header = "Plugin",
                HeaderContent = HeaderCell("Plugin", p),
                Flex = 2.0,
                MinWidth = 150,
                Resizable = true,
                Value = r => r.FileName,
                Cell = r => RowCell(r, new Text
                {
                    Content = r.FileName,
                    FontSize = 13,
                    Color = r.Enabled ? p.TextPrimary : p.TextSecondary,
                    TextWrap = TextWrap.NoWrap,
                    TextMaxLines = 1,
                    TextTrimming = TextTrimming.Ellipsis
                })
            }
        };

        if (!ultraNarrow)
        {
            columns.Add(new()
            {
                Id = "flags",
                Header = "Flags",
                HeaderContent = HeaderCell("Flags", p),
                Width = 78,
                MinWidth = 68,
                Resizable = false,
                Value = r => r.TypeBadge,
                Cell = r =>
                {
                    var (bg, fg) = r.TypeBadge switch
                    {
                        "ESM" => (GooThemeService.ParseHex("#8B5CF6", p.Accent).WithAlpha(0.18), GooThemeService.ParseHex("#A78BFA", p.Accent)),
                        var t when t.Contains("ESL", StringComparison.OrdinalIgnoreCase) => (p.Win.WithAlpha(0.16), p.Win),
                        _ => (p.Header, p.TextSecondary)
                    };
                    return RowCell(r, new Container
                    {
                        DefaultStyle = new Style
                        {
                            Padding = new Edges(2, 6),
                            BackgroundColor = bg,
                            BorderRadius = p.Radius(5),
                            FlexShrink = 0
                        },
                        Children =
                        [
                            new Text { Content = r.TypeBadge, FontSize = 9.5, FontWeight = 700, Color = fg, TextWrap = TextWrap.NoWrap, TextMaxLines = 1 }
                        ]
                    });
                }
            });
        }

        if (!ultraNarrow)
        {
            columns.Add(new()
            {
                Id = "mod",
                Header = "Owning Mod",
                HeaderContent = HeaderCell("Owning Mod", p),
                Flex = 1.3,
                MinWidth = 100,
                Resizable = true,
                Value = r => r.ModName,
                Cell = r => RowCell(r, new Text
                {
                    Content = r.ModName,
                    FontSize = 12,
                    Color = p.TextSecondary,
                    TextWrap = TextWrap.NoWrap,
                    TextMaxLines = 1,
                    TextTrimming = TextTrimming.Ellipsis
                })
            });
        }

        if (!narrow)
        {
            columns.Add(new()
            {
                Id = "masters",
                Header = "Masters",
                HeaderContent = HeaderCell("Masters", p),
                Flex = 1.4,
                MinWidth = 110,
                Resizable = true,
                Value = r => string.Join(", ", r.Masters.Concat(r.MissingMasters)),
                Cell = r =>
                {
                    if (r.Masters.Count == 0 && r.MissingMasters.Count == 0)
                        return RowCell(r, new Text { Content = "—", FontSize = 12, Color = p.TextSecondary.WithAlpha(0.6), TextWrap = TextWrap.NoWrap, TextMaxLines = 1 });

                    var chips = new List<Blob>();
                    // Problems first; a missing master is also listed in Masters, so don't show it twice.
                    var present = r.Masters.Except(r.MissingMasters, StringComparer.OrdinalIgnoreCase).ToList();
                    foreach (var m in r.MissingMasters.Take(2))
                        chips.Add(MasterChip(p, ShortMaster(m), $"Missing master: {m}", missing: true));
                    int room = Math.Max(0, 2 - chips.Count);
                    foreach (var m in present.Take(room))
                        chips.Add(MasterChip(p, ShortMaster(m), m, missing: false));
                    int hidden = r.Masters.Union(r.MissingMasters, StringComparer.OrdinalIgnoreCase).Count() - chips.Count;
                    if (hidden > 0)
                        chips.Add(MasterChip(p, $"+{hidden}", string.Join(", ", r.Masters), missing: false));

                    return RowCell(r, new Row
                    {
                        Gap = 4,
                        AlignItems = AlignItems.Center,
                        Children = chips
                    });
                }
            });
        }

        columns.Add(new()
        {
            Id = "status",
            Header = "Status",
            HeaderContent = HeaderCell("Status", p),
            Width = 132,
            MinWidth = 96,
            Resizable = true,
            Value = r => r.StatusText,
            Cell = r =>
            {
                Color fg;
                string weight;
                if (r.Plugin.IsBaseGame) { fg = p.TextSecondary; weight = "Base Game"; }
                else if (!r.Enabled) { fg = p.TextSecondary; weight = "Disabled"; }
                else if (r.MissingMasters.Count > 0) { fg = p.Loss; weight = r.StatusText; }
                else { fg = p.Win; weight = "OK"; }

                return RowCell(r, new Text
                {
                    Content = weight,
                    FontSize = 11.5,
                    FontWeight = r.MissingMasters.Count > 0 && r.Enabled ? 700 : 500,
                    Color = fg,
                    TextWrap = TextWrap.NoWrap,
                    TextMaxLines = 1,
                    TextTrimming = TextTrimming.Ellipsis
                });
            }
        });

        string slotText = $"{slots.RegularActiveCount}/254 ESP+ESM • {slots.LightActiveCount} ESL";
        if (slots.IsOverRegularSlotLimit)
            slotText += " • OVER 254 LIMIT!";

        string selectedDetail = _selectedPlugins.Count > 0
            ? $"{_selectedPlugins.Count} plugin(s) selected"
            : (_lootSummary ?? (missingCount > 0
                ? $"{SkylightUi.Count(missingCount, "plugin")} missing masters"
                : "All master dependencies satisfied."));

        var rootChildren = new List<Blob>
        {
            SkylightUi.PageHeader(
                p,
                "Plugins & LOOT",
                "Load order, missing masters and LOOT sorting. Regular plugins use slots 00 to FD, light plugins share FE.",
                slotText,
                SkylightUi.Tip(
                    new ActionButton("Sort LOOT", (Action)(() => _ = SortLootAsync()), ButtonVariant.Primary)
                    {
                        Leading = SkylightIcons.Bolt(p.OnAccent, 13),
                        Density = Density.Compact
                    },
                    "Sort plugins using LOOT rules and ESM/ESL/ESP master dependencies"),
                SkylightUi.Tip(
                    new ActionButton("LOOT.exe", (Action)(() => _ = LaunchExternalLootAsync()), ButtonVariant.Outline)
                    {
                        Leading = SkylightIcons.External(p.TextPrimary, 13),
                        Density = Density.Compact
                    },
                    "Launch external LOOT desktop application if configured in Settings"),
                SkylightUi.Tip(
                    new ActionButton("Write plugins.txt", (Action)(() => _ = WritePluginsAsync()), ButtonVariant.Outline)
                    {
                        Leading = SkylightIcons.Logs(p.TextPrimary, 13),
                        Density = Density.Compact
                    },
                    "Write active plugin load order directly to AppData plugins.txt & loadorder.txt")),

            BuildStatStrip(p, ordered.Count, activeCount, heavyCount, lightCount, missingCount, slots),

            new Container
            {
                DefaultStyle = GooThemeService.ToolbarStyle(p),
                Width = Length.Percent(100),
                Children =
                [
                    new Row
                    {
                        Gap = 8,
                        AlignItems = AlignItems.Center,
                        FlexWrap = FlexWrap.Wrap,
                        Width = Length.Percent(100),
                        Children =
                        [
                            SkylightUi.Tip(
                                new TextField
                                {
                                    AccessibilityName = "Filter plugins",
                                    Value = _filter,
                                    Placeholder = "Filter plugins, owners or masters…",
                                    Clearable = true,
                                    Density = Density.Compact,
                                    Style = new Style { Width = Length.Percent(100) },
                                    OnChange = (Action<string>)(v => { _filter = v; Rebuild(); })
                                },
                                "Filter plugins by filename, owning mod, flags, or required masters",
                                wrapperStyle: new Style { Flex = 1, MinWidth = 140, MaxWidth = narrow ? null : 360 }),
                            BuildSegmented(p, missingCount),
                            SkylightUi.Spacer(),
                            .. (narrow ? Array.Empty<Blob>() : new Blob[]
                            {
                                new Text
                                {
                                    Content = "Locked slots: base game & Creation Club",
                                    FontSize = 11,
                                    Color = p.TextSecondary,
                                    TextWrap = TextWrap.NoWrap,
                                    TextMaxLines = 1
                                }
                            })
                        ]
                    }
                ]
            },

            _selectedPlugins.Count > 0
                ? BuildBatchBar(ui, p)
                : new Container { DefaultStyle = new Style { Display = Display.None } },

            new Container
            {
                DefaultStyle = new Style { Flex = 1, MinHeight = 160, Width = Length.Percent(100) },
                OnPointerDown = (Action<PointerEvent>)(pe =>
                {
                    if (pe.Button != PointerButton.Secondary || pe.Position.Y <= 34)
                        return;
                    if (Math.Abs(Environment.TickCount64 - _lastRowContextTickMs) < 35)
                        return;
                    double scrollY = _gridViewportHandle.IsMounted ? _gridViewportHandle.ScrollOffset.Y : 0;
                    int idx = (int)Math.Floor((pe.Position.Y - 32.0 + scrollY) / 34.0);
                    if (idx >= 0 && idx < rows.Count)
                        OpenContextForRow(rows[idx], pe.WindowPosition);
                }),
                Children = rows.Count == 0
                    ? new Blob[]
                    {
                        ctrl.Plugins.Count == 0
                        ? new EmptyState
                        {
                            Title = "No plugins found.",
                            Description = "Set your Skyrim SE folder in Settings & Themes, or install a mod that includes plugins.",
                            Action = new ActionButton("Open Settings", (Action)(() => ui.NavigateTo("settings")), ButtonVariant.Outline) { Density = Density.Compact }
                        }
                        : new EmptyState
                        {
                            Title = "No plugins match this filter.",
                            Description = "Try a different search or clear the filter.",
                            Action = new ActionButton("Clear filters", (Action)(() =>
                            {
                                _filter = string.Empty;
                                _viewFilter = "all";
                                Rebuild();
                            }), ButtonVariant.Outline) { Density = Density.Compact }
                        }
                    }
                    : new Blob[]
                    {
                        new DataGrid<PluginRow>
                        {
                            ViewportHandle = _gridViewportHandle,
                            HeaderHeight = 32,
                            Columns = columns,
                            Rows = rows,
                            RowKey = r => r.FileName,
                            SelectedId = _selectedPlugin,
                            SelectedIds = _selectedPlugins.ToList(),
                            SelectionMode = SelectionMode.Multiple,
                            FitColumnsToViewport = true,
                            ShowRowHover = true,
                            RowHeight = 34,
                            Density = Density.Compact,
                            CellStyle = new Style { Padding = new Edges(4, 6) },
                            Style = new Style { Width = Length.Percent(100), Height = Length.Percent(100) },
                            OnSelect = (Action<string?>)(id =>
                            {
                                _selectedPlugin = id;
                                if (!string.IsNullOrWhiteSpace(id) && !_selectedPlugins.Contains(id))
                                    _selectedPlugins = new HashSet<string>(new[] { id }, StringComparer.OrdinalIgnoreCase);
                                Rebuild();
                            }),
                            OnSelectionChange = (Action<IReadOnlyList<string>>)(ids =>
                            {
                                _selectedPlugins = new HashSet<string>(ids, StringComparer.OrdinalIgnoreCase);
                                _selectedPlugin = ids.Count > 0 ? ids[^1] : null;
                                Rebuild();
                            }),
                            OnSelectAll = (Action)SelectAllVisible
                        }
                    }
            },

            new Row
            {
                Gap = 12,
                Width = Length.Percent(100),
                AlignItems = AlignItems.Center,
                Children =
                [
                    new Text
                    {
                        Content = $"{ordered.Count} plugins ({activeCount} active — {heavyCount} ESP+ESM, {lightCount} ESL)" +
                                  (missingCount > 0 ? $" · {SkylightUi.Count(missingCount, "plugin")} missing masters" : string.Empty),
                        FontSize = 11.5,
                        Color = (missingCount > 0 || slots.IsOverRegularSlotLimit) ? p.Loss : p.TextSecondary,
                        Flex = 1,
                        MinWidth = 0,
                        TextTrimming = TextTrimming.Ellipsis
                    },
                    new Text
                    {
                        Content = selectedDetail,
                        FontSize = 11.5,
                        Color = p.TextSecondary,
                        MaxWidth = 420,
                        TextTrimming = TextTrimming.Ellipsis
                    }
                ]
            }
        };

        if (_contextPlugin != null)
        {
            var cp = _contextPlugin;
            var items = new List<MenuItem>();
            if (!cp.IsBaseGame)
            {
                items.Add(new MenuItem
                {
                    Id = "toggle-plugin",
                    Label = cp.Enabled ? "Disable Plugin" : "Enable Plugin",
                    Shortcut = "Space",
                    OnClick = (Action)(() => TogglePluginFast(cp, !cp.Enabled))
                });
                items.Add(new MenuItem { Id = "up-plugin", Label = "Move Up", Shortcut = "Ctrl+Up", OnClick = (Action)(() => _ = MovePluginAsync(cp, -1)) });
                items.Add(new MenuItem { Id = "down-plugin", Label = "Move Down", Shortcut = "Ctrl+Down", OnClick = (Action)(() => _ = MovePluginAsync(cp, +1)) });
                items.Add(MenuItem.Divider("sep-top"));
                items.Add(new MenuItem { Id = "top-plugin", Label = "Move to Top", OnClick = (Action)(() => _ = MovePluginToEdgeAsync(cp, toTop: true)) });
                items.Add(new MenuItem { Id = "bottom-plugin", Label = "Move to Bottom", OnClick = (Action)(() => _ = MovePluginToEdgeAsync(cp, toTop: false)) });
            }
            if (!string.IsNullOrWhiteSpace(cp.ModName) && cp.ModName != "Base / Unmanaged")
            {
                items.Add(new MenuItem
                {
                    Id = "inspect-owning-mod",
                    Label = $"Inspect '{cp.ModName}' in Graph",
                    OnClick = (Action)(() => ui.InspectModInGraph(cp.ModName))
                });
            }
            if (items.Count > 0)
            {
                rootChildren.Add(new Menu
                {
                    Open = _contextMenuOpen,
                    WindowPoint = _contextMenuPoint,
                    Items = items,
                    Style = new Style { Width = 250, MinWidth = 200, MaxWidth = 280, Padding = new Edges(4) },
                    ItemStyle = new Style { Height = 28, Padding = new Edges(4, 10), FontSize = 12.5 },
                    OnOpenChange = (Action<bool>)(open => { _contextMenuOpen = open; Rebuild(); })
                });
            }
        }

        return new Column
        {
            Width = Length.Percent(100),
            Height = Length.Percent(100),
            Padding = new Edges(16, 16, 10, 16),
            Gap = 10,
            Children = rootChildren
        };
    }

    private static Blob BuildStatStrip(
        SkylightThemePalette p,
        int totalPlugins,
        int active,
        int heavy,
        int light,
        int missingCount,
        PluginSlotSummary slots)
    {
        double slotPct = Math.Min(100, heavy / 254.0 * 100.0);
        double lightPct = Math.Min(100, light / 4096.0 * 100.0);
        bool overLimit = slots.IsOverRegularSlotLimit;

        Blob Card(string label, string value, string sub, double meterPct, Color meterColor, bool? goodOrWarn = null, Color? valueColor = null)
        {
            var children = new List<Blob>
            {
                new Row
                {
                    Gap = 8,
                    Width = Length.Percent(100),
                    AlignItems = AlignItems.Center,
                    Children =
                    [
                        new Text { Content = label, FontSize = 11, FontWeight = 600, Color = p.TextSecondary, TextWrap = TextWrap.NoWrap, TextMaxLines = 1 },
                        SkylightUi.Spacer(),
                        new Text { Content = value, FontSize = 15, FontWeight = 700, Color = valueColor ?? p.TextPrimary, TextWrap = TextWrap.NoWrap, TextMaxLines = 1 }
                    ]
                }
            };
            if (meterPct >= 0)
            {
                children.Add(new Container
                {
                    DefaultStyle = new Style { Height = 5, Width = Length.Percent(100), BackgroundColor = p.SubtleBorder, BorderRadius = p.Radius(3), Overflow = Overflow.Hidden },
                    Children =
                    [
                        new Container
                        {
                            DefaultStyle = new Style { Height = Length.Percent(100), Width = Length.Percent(Math.Max(meterPct, 0)), BackgroundColor = meterColor, BorderRadius = p.Radius(3) }
                        }
                    ]
                });
            }
            children.Add(new Text { Content = sub, FontSize = 11, Color = p.TextSecondary, TextWrap = TextWrap.Wrap, TextMaxLines = 2, TextTrimming = TextTrimming.Ellipsis });

            var border = goodOrWarn == true ? p.Warning.WithAlpha(0.45) : p.Border;
            return new Container
            {
                DefaultStyle = new Style
                {
                    Flex = 1,
                    MinWidth = 0,
                    BackgroundColor = p.Card,
                    BorderColor = border,
                    BorderWidth = 1,
                    BorderRadius = p.Radius(10),
                    Padding = new Edges(9, 12)
                },
                Children = [new Column { Gap = 6, Width = Length.Percent(100), Children = children }]
            };
        }

        return new Row
        {
            Gap = 10,
            Width = Length.Percent(100),
            AlignItems = AlignItems.Stretch,
            Children =
            [
                Card(
                    "Load slots",
                    $"{heavy}/254",
                    $"ESP + ESM plugins enabled · {Math.Max(0, 254 - heavy)} slots free",
                    slotPct,
                    overLimit ? p.Loss : p.Accent,
                    goodOrWarn: overLimit,
                    valueColor: overLimit ? p.Loss : p.TextPrimary),
                Card(
                    "Light plugins",
                    light.ToString(),
                    "ESL-flagged · FE 000 – FE FFF",
                    Math.Max(2, lightPct),
                    p.Win),
                Card(
                    "Master checks",
                    missingCount > 0 ? $"{missingCount} issue{(missingCount == 1 ? string.Empty : "s")}" : "All OK",
                    missingCount > 0
                        ? "Click a plugin row to see its missing master"
                        : "Every enabled plugin has its masters",
                    -1,
                    p.Win,
                    goodOrWarn: missingCount > 0,
                    valueColor: missingCount > 0 ? p.Warning : p.Win)
            ]
        };
    }

    private Blob BuildSegmented(SkylightThemePalette p, int missingCount)
    {
        var items = new List<(string Id, string Label)>
        {
            ("all", "All"),
            ("enabled", "Enabled"),
            ("issues", missingCount > 0 ? $"Issues  {missingCount}" : "Issues")
        };

        var buttons = new List<Blob>();
        foreach (var (id, label) in items)
        {
            bool active = _viewFilter == id;
            var captured = id;
            buttons.Add(SkylightUi.Press(new Container
            {
                DefaultStyle = new Style
                {
                    Height = 26,
                    Padding = new Edges(0, 10),
                    BorderRadius = p.Radius(7),
                    BackgroundColor = active ? p.Header : Color.Transparent,
                    Cursor = Cursor.Pointer,
                    AlignItems = AlignItems.Center,
                    JustifyContent = JustifyContent.Center
                },
                HoverStyle = active ? null : new Style { BackgroundColor = p.Hover },
                OnClick = (Action)(() => { _viewFilter = captured; Rebuild(); }),
                Children =
                [
                    new Text
                    {
                        Content = label,
                        FontSize = 11.5,
                        FontWeight = active ? 600 : 500,
                        Color = active ? p.TextPrimary : (id == "issues" && missingCount > 0 ? p.Loss : p.TextSecondary),
                        TextWrap = TextWrap.NoWrap,
                        TextMaxLines = 1
                    }
                ]
            }, label, active));
        }

        return new Container
        {
            DefaultStyle = new Style
            {
                Padding = 3,
                BackgroundColor = p.Input,
                BorderColor = p.Border,
                BorderWidth = 1,
                BorderRadius = p.Radius(9)
            },
            Children = [new Row { Gap = 2, AlignItems = AlignItems.Center, Children = buttons }]
        };
    }

    private Blob BuildBatchBar(GooUiContext ui, SkylightThemePalette p)
    {
        int count = _selectedPlugins.Count;
        return new Container
        {
            DefaultStyle = new Style
            {
                BackgroundColor = p.Accent.WithAlpha(0.12),
                BorderColor = p.Accent.WithAlpha(0.4),
                BorderWidth = 1,
                BorderRadius = p.Radius(10),
                Padding = new Edges(6, 8),
                Width = Length.Percent(100)
            },
            Children =
            [
                new Row
                {
                    Gap = 6,
                    AlignItems = AlignItems.Center,
                    FlexWrap = FlexWrap.Wrap,
                    Width = Length.Percent(100),
                    Children =
                    [
                        new Text { Content = $"{count} selected", FontSize = 12, FontWeight = 700, Color = p.AccentText, Padding = new Edges(0, 4, 0, 6), TextWrap = TextWrap.NoWrap, TextMaxLines = 1 },
                        new ActionButton("Enable", (Action)(() => SetSelectedEnabled(true)), ButtonVariant.Subtle) { Density = Density.Compact },
                        new ActionButton("Disable", (Action)(() => SetSelectedEnabled(false)), ButtonVariant.Subtle) { Density = Density.Compact },
                        SkylightUi.Divider(p),
                        new ActionButton("Up", (Action)(() => _ = MoveSelectionAsync(-1, null)), ButtonVariant.Subtle) { Leading = SkylightIcons.ArrowUp(p.TextPrimary, 13), Density = Density.Compact },
                        new ActionButton("Down", (Action)(() => _ = MoveSelectionAsync(+1, null)), ButtonVariant.Subtle) { Leading = SkylightIcons.ArrowDown(p.TextPrimary, 13), Density = Density.Compact },
                        SkylightUi.Tip(
                            new IconButton
                            {
                                Icon = SkylightIcons.ArrowUp(p.TextPrimary, 13),
                                Variant = ButtonVariant.Outline,
                                Density = Density.Compact,
                                AccessibilityName = "Move to top",
                                OnClick = (Action)(() => _ = MoveSelectionAsync(0, true))
                            },
                            "Move selected plugins to the top"),
                        SkylightUi.Tip(
                            new IconButton
                            {
                                Icon = SkylightIcons.ArrowDown(p.TextPrimary, 13),
                                Variant = ButtonVariant.Outline,
                                Density = Density.Compact,
                                AccessibilityName = "Move to bottom",
                                OnClick = (Action)(() => _ = MoveSelectionAsync(0, false))
                            },
                            "Move selected plugins to the bottom"),
                        SkylightUi.Spacer(),
                        SkylightUi.Tip(
                            new IconButton
                            {
                                Icon = SkylightIcons.Remove(p.TextSecondary, 13),
                                Variant = ButtonVariant.Ghost,
                                Density = Density.Compact,
                                AccessibilityName = "Clear selection",
                                OnClick = (Action)(() =>
                                {
                                    _selectedPlugins.Clear();
                                    _selectedPlugin = null;
                                    Rebuild();
                                })
                            },
                            "Clear selection")
                    ]
                }
            ]
        };
    }

    private static Blob MasterChip(SkylightThemePalette p, string text, string tooltip, bool missing)
    {
        return SkylightUi.Tip(
            new Container
            {
                DefaultStyle = new Style
                {
                    Padding = new Edges(1, 5),
                    BackgroundColor = missing ? p.Loss.WithAlpha(0.16) : p.Header,
                    BorderColor = missing ? Color.Transparent : p.SubtleBorder,
                    BorderWidth = 1,
                    BorderRadius = p.Radius(5),
                    FlexShrink = 0
                },
                Children =
                [
                    new Text
                    {
                        Content = text,
                        FontSize = 11,
                        FontWeight = missing ? 700 : 500,
                        Color = missing ? p.Loss : p.TextSecondary,
                        TextWrap = TextWrap.NoWrap,
                        TextMaxLines = 1
                    }
                ]
            },
            tooltip);
    }

    private static string ShortMaster(string name)
    {
        var trimmed = name;
        foreach (var ext in new[] { ".esm", ".esl", ".esp" })
        {
            if (trimmed.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
            {
                trimmed = trimmed[..^ext.Length];
                break;
            }
        }
        return trimmed.Length > 13 ? trimmed[..12] + "…" : trimmed;
    }

    private static Blob HeaderCell(string text, SkylightThemePalette p, bool center = false) => new Text
    {
        Content = text,
        FontSize = 11,
        FontWeight = 600,
        Color = p.TextSecondary,
        TextWrap = TextWrap.NoWrap,
        TextMaxLines = 1
    };

    private Blob RowCell(PluginRow r, Blob content, bool center = false) => new Container
    {
        DefaultStyle = new Style
        {
            Width = Length.Percent(100),
            Height = Length.Percent(100),
            BackgroundColor = Color.Black.WithAlpha(0.002),
            FlexDirection = FlexDirection.Row, AlignItems = AlignItems.Center,
            JustifyContent = center ? JustifyContent.Center : JustifyContent.Start
        },
        OnPointerDown = (Action<PointerEvent>)(pe =>
        {
            if (pe.Button == PointerButton.Secondary)
                OpenContextForRow(r, pe.WindowPosition);
        }),
        Children = [content]
    };

    private void SelectAllVisible()
    {
        var visible = Props.Controller.Plugins
            .OrderBy(pl => pl.LoadOrder)
            .Where(pl =>
                (_viewFilter != "enabled" || pl.Enabled) &&
                (_viewFilter != "issues" || (pl.Enabled && pl.MissingMasters.Count > 0)) &&
                (string.IsNullOrWhiteSpace(_filter) ||
                 pl.FileName.Contains(_filter, StringComparison.OrdinalIgnoreCase) ||
                 (pl.ModName?.Contains(_filter, StringComparison.OrdinalIgnoreCase) ?? false) ||
                 pl.Masters.Any(m => m.Contains(_filter, StringComparison.OrdinalIgnoreCase)) ||
                 pl.MissingMasters.Any(m => m.Contains(_filter, StringComparison.OrdinalIgnoreCase))))
            .Select(pl => pl.FileName)
            .ToList();

        bool allSelected = visible.Count > 0 && visible.All(id => _selectedPlugins.Contains(id));
        if (allSelected)
            _selectedPlugins.Clear();
        else
            _selectedPlugins = new HashSet<string>(visible, StringComparer.OrdinalIgnoreCase);
        Rebuild();
    }

    private void SetSelectedEnabled(bool enabled)
    {
        int changed = 0;
        foreach (var pl in Props.Controller.Plugins)
        {
            if (!pl.IsBaseGame && _selectedPlugins.Contains(pl.FileName))
            {
                pl.Enabled = enabled;
                changed++;
            }
        }
        _lootSummary = $"{(enabled ? "Enabled" : "Disabled")} {changed} plugin(s).";
        Rebuild();
        if (changed > 0)
            _ = Props.Controller.ScheduleFastToggleSaveAsync(refreshPlugins: false);
    }

    private void OpenContextForRow(PluginRow row, Point windowPoint)
    {
        _lastRowContextTickMs = Environment.TickCount64;
        _selectedPlugin = row.FileName;
        _contextPlugin = row.Plugin;
        _contextMenuPoint = windowPoint;
        _contextMenuOpen = true;
        Rebuild();
    }

    private bool HandleShortcut(Key key, KeyModifiers modifiers, bool editingText)
    {
        if (!string.Equals(Props.ActiveNavId, "plugins", StringComparison.OrdinalIgnoreCase))
            return false;

        if (key == Key.Escape && _contextMenuOpen)
        {
            _contextMenuOpen = false;
            Rebuild();
            return true;
        }

        if (editingText)
            return false;

        var sel = Props.Controller.Plugins.FirstOrDefault(p => p.FileName.Equals(_selectedPlugin, StringComparison.OrdinalIgnoreCase));
        if (sel == null)
            return false;

        if (key == Key.Space && !modifiers.HasCtrl && !sel.IsBaseGame)
        {
            TogglePluginFast(sel, !sel.Enabled);
            return true;
        }
        if (modifiers.HasCtrl && key == Key.Up)
        {
            _ = MovePluginAsync(sel, -1);
            return true;
        }
        if (modifiers.HasCtrl && key == Key.Down)
        {
            _ = MovePluginAsync(sel, +1);
            return true;
        }
        return false;
    }

    private void TogglePluginFast(PluginEntry plugin, bool enabled)
    {
        plugin.Enabled = enabled;
        _lootSummary = $"{(enabled ? "Enabled" : "Disabled")} '{plugin.FileName}'.";
        Rebuild();
        _ = Props.Controller.ScheduleFastToggleSaveAsync(refreshPlugins: false);
    }

    private async Task MovePluginAsync(PluginEntry? plugin, int delta)
    {
        if (plugin == null || plugin.IsBaseGame)
            return;

        var ordered = Props.Controller.Plugins.OrderBy(p => p.LoadOrder).ToList();
        int idx = ordered.FindIndex(p => p.FileName.Equals(plugin.FileName, StringComparison.OrdinalIgnoreCase));
        if (idx < 0)
            return;

        int next = Math.Clamp(idx + delta, 0, ordered.Count - 1);
        if (next == idx || ordered[next].IsBaseGame)
            return;

        ordered.RemoveAt(idx);
        ordered.Insert(next, plugin);
        for (int i = 0; i < ordered.Count; i++)
            ordered[i].LoadOrder = i;

        Props.Controller.Plugins.Clear();
        Props.Controller.Plugins.AddRange(ordered);
        await Props.Controller.SaveAndRefreshAsync();
    }

    private async Task MovePluginToEdgeAsync(PluginEntry plugin, bool toTop)
    {
        if (plugin.IsBaseGame)
            return;
        var ordered = Props.Controller.Plugins.OrderBy(p => p.LoadOrder).ToList();
        if (!ordered.Remove(plugin))
            return;
        int firstUnlocked = ordered.FindIndex(p => !p.IsBaseGame);
        int insertAt = toTop ? (firstUnlocked < 0 ? ordered.Count : firstUnlocked) : ordered.Count;
        ordered.Insert(insertAt, plugin);
        for (int i = 0; i < ordered.Count; i++)
            ordered[i].LoadOrder = i;
        Props.Controller.Plugins.Clear();
        Props.Controller.Plugins.AddRange(ordered);
        await Props.Controller.SaveAndRefreshAsync();
    }

    private async Task MoveSelectionAsync(int delta, bool? toEdge)
    {
        if (_selectedPlugins.Count == 0)
            return;

        var ordered = Props.Controller.Plugins.OrderBy(p => p.LoadOrder).ToList();
        bool IsSelected(PluginEntry pl) => !pl.IsBaseGame && _selectedPlugins.Contains(pl.FileName);

        if (toEdge.HasValue)
        {
            if (toEdge.Value)
            {
                var locked = ordered.Where(p => p.IsBaseGame).ToList();
                var moving = ordered.Where(IsSelected).ToList();
                var staying = ordered.Where(p => !p.IsBaseGame && !IsSelected(p)).ToList();
                ordered = locked.Concat(moving).Concat(staying).ToList();
            }
            else
            {
                var locked = ordered.Where(p => p.IsBaseGame).ToList();
                var staying = ordered.Where(p => !p.IsBaseGame && !IsSelected(p)).ToList();
                var moving = ordered.Where(IsSelected).ToList();
                ordered = locked.Concat(staying).Concat(moving).ToList();
            }
        }
        else if (delta < 0)
        {
            for (int i = 1; i < ordered.Count; i++)
            {
                if (IsSelected(ordered[i]) && !IsSelected(ordered[i - 1]) && !ordered[i - 1].IsBaseGame)
                    (ordered[i - 1], ordered[i]) = (ordered[i], ordered[i - 1]);
            }
        }
        else
        {
            for (int i = ordered.Count - 2; i >= 0; i--)
            {
                if (IsSelected(ordered[i]) && !IsSelected(ordered[i + 1]))
                    (ordered[i + 1], ordered[i]) = (ordered[i], ordered[i + 1]);
            }
        }

        for (int i = 0; i < ordered.Count; i++)
            ordered[i].LoadOrder = i;
        Props.Controller.Plugins.Clear();
        Props.Controller.Plugins.AddRange(ordered);
        await Props.Controller.SaveAndRefreshAsync();
    }

    private async Task SortLootAsync()
    {
        var result = await Props.Controller.SortWithLootAsync();
        _lootSummary = $"LOOT sort complete: {result.SortedPlugins.Count} plugins sorted, {result.AppliedRules.Count} dependency rules applied." +
            (result.Warnings.Count > 0 ? " Warnings: " + string.Join(" | ", result.Warnings.Take(3)) : "");
        Props.ShowToast("LOOT sort complete", $"{result.SortedPlugins.Count} plugins sorted.", Tone.Success);
        Rebuild();
    }

    private async Task LaunchExternalLootAsync()
    {
        bool ok = await Props.Controller.LaunchExternalLootAsync(autoSort: false);
        if (!ok)
            await Props.ShowInfoAsync("LOOT Not Found", "Configure LOOT.exe path in Settings, or use built-in 'Sort LOOT'.", Tone.Warning);
    }

    private async Task WritePluginsAsync()
    {
        await Props.Controller.SaveAndRefreshAsync();
        _lootSummary = "Load order saved to Skylight state (written to AppData on Deploy).";
        Props.ShowToast("Saved plugins order", "Click Deploy to write plugins.txt to AppData.", Tone.Info);
        Rebuild();
    }
}
