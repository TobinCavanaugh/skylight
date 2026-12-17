using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Goo;
using Goo.Widgets;
using Skylight.App.Services;
using Skylight.Core.Models;

namespace Skylight.App.Views;

public sealed record ModRow(
    ModEntry Mod,
    int Priority,
    bool Enabled,
    string Name,
    string Version,
    string Category,
    string ColorHex,
    int FileCount,
    int Wins,
    int Losses,
    string PluginsSummary,
    string ImportedFrom);

public sealed class ModsView : PageCell
{
    private string _search = string.Empty;
    private readonly HashSet<string> _categoryFilters = new(StringComparer.OrdinalIgnoreCase);
    private string _sortBy = "priority";
    private bool _catMenuOpen;
    private readonly ElementHandle _catDropHandle = new();
    private string? _selectedModId;
    private HashSet<string> _selectedModIds = new(StringComparer.OrdinalIgnoreCase);
    private List<ModRow> _visibleRows = new();
    private string _statusText = "Ready.";
    private bool _busy;

    private bool _contextMenuOpen;
    private Point _contextMenuPoint;
    private ModEntry? _contextMod;
    private long _lastRowContextTickMs;
    private readonly ElementHandle _gridViewportHandle = new();
    private Dictionary<string, double>? _columnWidths;
    private bool _userResizedColumns;
    private string? _detailsModId;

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
        _columnWidths ??= ctrl.State.Settings.ModColumnWidths is { Count: > 0 } savedW
            ? new Dictionary<string, double>(savedW, StringComparer.Ordinal)
            : new Dictionary<string, double>(StringComparer.Ordinal);
        var nodesById = ctrl.Graph.Nodes.ToDictionary(n => n.ModId, StringComparer.OrdinalIgnoreCase);

        var catOrder = ctrl.State.Settings.Categories
            .GroupBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().SortOrder, StringComparer.OrdinalIgnoreCase);

        var filtered = ctrl.State.Mods
            .Where(m => _categoryFilters.Count == 0 || _categoryFilters.Contains(m.Category))
            .Where(m => string.IsNullOrWhiteSpace(_search) ||
                        m.Name.Contains(_search, StringComparison.OrdinalIgnoreCase) ||
                        m.Category.Contains(_search, StringComparison.OrdinalIgnoreCase) ||
                        m.Plugins.Any(pl => pl.Contains(_search, StringComparison.OrdinalIgnoreCase)))
            .Select(m =>
            {
                nodesById.TryGetValue(m.Id, out var node);
                return new ModRow(
                    Mod: m,
                    Priority: m.Priority,
                    Enabled: m.Enabled,
                    Name: m.Name,
                    Version: m.Version,
                    Category: m.Category,
                    ColorHex: ctrl.ResolveModColorHex(m),
                    FileCount: m.FileCount,
                    Wins: node?.WinsAgainstCount ?? 0,
                    Losses: node?.LosesToCount ?? 0,
                    PluginsSummary: m.Plugins.Count > 0 ? string.Join(", ", m.Plugins) : "-",
                    ImportedFrom: string.IsNullOrWhiteSpace(m.ImportedFrom) ? "Local" : m.ImportedFrom!);
            });

        var rows = _sortBy switch
        {
            "category" => filtered.OrderBy(r => catOrder.TryGetValue(r.Category, out var idx) ? idx : int.MaxValue)
                                  .ThenBy(r => r.ColorHex, StringComparer.OrdinalIgnoreCase)
                                  .ThenBy(r => r.Category, StringComparer.OrdinalIgnoreCase)
                                  .ThenBy(r => r.Priority).ToList(),
            "name" => filtered.OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList(),
            "enabled" => filtered.OrderByDescending(r => r.Enabled).ThenBy(r => r.Priority).ToList(),
            "overrides" => filtered.OrderByDescending(r => r.Wins + r.Losses).ThenBy(r => r.Priority).ToList(),
            _ => filtered.OrderBy(r => r.Priority).ToList()
        };

        _visibleRows = rows;
        var hiddenCols = ctrl.State.Settings.HiddenModColumns;
        bool IsColVisible(string id) => !hiddenCols.Contains(id, StringComparer.OrdinalIgnoreCase);

        var selectedMod = rows.FirstOrDefault(r => r.Mod.Id == _selectedModId)?.Mod
            ?? rows.FirstOrDefault(r => _selectedModIds.Contains(r.Mod.Id))?.Mod;
        int enabledCount = ctrl.State.Mods.Count(m => m.Enabled);
        double winW = ui.MainWindow.NativeWidth > 0 ? ui.MainWindow.NativeWidth : 1280;
        bool narrow = winW < 920;
        bool ultraNarrow = winW < 760;
        bool compactRail = ctrl.State.Settings.CompactSidebar || winW < 1024;
        double contentWidth = winW - (compactRail ? 64 : 232) - 48;
        bool narrowToolbar = contentWidth < 900;

        var sortItems = new List<SelectionItem>
        {
            new("priority", "Sort: Priority"),
            new("category", "Sort: Color / Category"),
            new("name", "Sort: Name (A-Z)"),
            new("enabled", "Sort: Enabled First"),
            new("overrides", "Sort: Most Overrides")
        };

        var columns = new List<DataGridColumn<ModRow>>();

        if (IsColVisible("prio"))
        {
            columns.Add(new()
            {
                Id = "prio",
                Header = "#",
                HeaderContent = HeaderCell("#", p),
                Width = 64,
                MinWidth = 48,
                Resizable = true,
                Value = r => r.Priority.ToString(),
                Cell = r => RowCell(r, SkylightUi.Tip(
                    new Row
                    {
                        Gap = 7,
                        AlignItems = AlignItems.Center,
                        Children =
                        [
                            new Container
                            {
                                DefaultStyle = new Style
                                {
                                    Width = 4,
                                    Height = 18,
                                    BorderRadius = p.Radius(2),
                                    BackgroundColor = GooThemeService.ParseHex(r.ColorHex, p.Accent)
                                }
                            },
                            new Text { Content = r.Priority.ToString(), FontSize = 12.5, FontWeight = 600, Color = p.TextPrimary, TextWrap = TextWrap.NoWrap, TextMaxLines = 1 }
                        ]
                    },
                    $"Load priority #{r.Priority} (higher number wins file conflicts)"))
            });
        }

        columns.Add(new()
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
                        AccessibilityName = $"Enable {r.Name}",
                        Value = r.Enabled,
                        Density = Density.Compact,
                        OnChange = (Action<bool>)(v => ToggleModFast(r.Mod, v))
                    },
                    r.Enabled ? $"Disable '{r.Name}'" : $"Enable '{r.Name}'"),
                center: true)
        });

        columns.Add(new()
        {
            Id = "name",
            Header = "Mod Name",
            HeaderContent = HeaderCell("Mod Name", p),
            Flex = 2.0,
            MinWidth = 130,
            Resizable = true,
            Value = r => r.Name,
            Cell = r => RowCell(
                r,
                SkylightUi.Tip(
                    new Text
                    {
                        Content = r.Name,
                        FontSize = 13,
                        Color = r.Enabled ? p.TextPrimary : p.TextSecondary,
                        TextWrap = TextWrap.NoWrap,
                        TextMaxLines = 1,
                        TextTrimming = TextTrimming.Ellipsis
                    },
                    $"{r.Name} (v{r.Version}) — Right-click > View Details, double-click for Override Graph",
                    wrapperStyle: new Style { Width = Length.Percent(100) }))
        });

        if (!ultraNarrow && IsColVisible("ver"))
        {
            columns.Add(new()
            {
                Id = "ver",
                Header = "Ver",
                HeaderContent = HeaderCell("Ver", p),
                Width = 72,
                MinWidth = 52,
                Resizable = true,
                Value = r => r.Version,
                Cell = r => RowCell(r, new Text
                {
                    Content = r.Version,
                    FontSize = 12,
                    Color = p.TextSecondary,
                    TextWrap = TextWrap.NoWrap,
                    TextMaxLines = 1,
                    TextTrimming = TextTrimming.Ellipsis
                })
            });
        }

        if (IsColVisible("cat"))
        {
            columns.Add(new()
            {
                Id = "cat",
                Header = "Category",
                HeaderContent = HeaderCell("Category", p),
                Width = 152,
                MinWidth = 90,
                Resizable = true,
                Value = r => r.Category,
                Cell = r =>
                {
                    var catCol = GooThemeService.ParseHex(r.ColorHex, p.Accent);
                    var pill = new Container
                    {
                        DefaultStyle = new Style
                        {
                            Height = 20,
                            MaxWidth = Length.Percent(100),
                            BackgroundColor = catCol.WithAlpha(0.16),
                            BorderColor = catCol.WithAlpha(0.45),
                            BorderWidth = 1,
                            BorderRadius = p.Radius(10),
                            Padding = new Edges(0, 8),
                            Overflow = Overflow.Hidden,
                            AlignItems = AlignItems.Center,
                            JustifyContent = JustifyContent.Center
                        },
                        Children =
                        [
                            new Row
                            {
                                Gap = 5,
                                Height = Length.Percent(100),
                                MaxWidth = Length.Percent(100),
                                AlignItems = AlignItems.Center,
                                Children =
                                [
                                    new Text
                                    {
                                        Content = r.Category,
                                        FontSize = 11,
                                        FontWeight = 500,
                                        Color = p.TextPrimary,
                                        FlexShrink = 1,
                                        MinWidth = 0,
                                        TextWrap = TextWrap.NoWrap,
                                        TextMaxLines = 1,
                                        TextTrimming = TextTrimming.Ellipsis
                                    }
                                ]
                            }
                        ]
                    };

                    return RowCell(
                        r,
                        SkylightUi.Tip(
                            pill,
                            $"Category: {r.Category} (right-click row to change category/color)",
                            wrapperStyle: new Style
                            {
                                Width = Length.Percent(100),
                                Height = Length.Percent(100),
                                FlexDirection = FlexDirection.Row, AlignItems = AlignItems.Center,
                                JustifyContent = JustifyContent.Start
                            }));
                }
            });
        }

        if (!ultraNarrow && IsColVisible("files"))
        {
            columns.Add(new()
            {
                Id = "files",
                Header = "Files",
                HeaderContent = HeaderCell("Files", p),
                Width = 60,
                MinWidth = 48,
                Resizable = true,
                Value = r => r.FileCount.ToString(),
                Cell = r => RowCell(r, new Text
                {
                    Content = r.FileCount.ToString(),
                    FontSize = 12,
                    Color = p.TextSecondary,
                    TextWrap = TextWrap.NoWrap,
                    TextMaxLines = 1
                })
            });
        }

        if (IsColVisible("over"))
        {
            columns.Add(new()
            {
                Id = "over",
                Header = "Overrides",
                HeaderContent = HeaderCell("Overrides", p),
                Width = 116,
                MinWidth = 80,
                Resizable = true,
                Value = r => $"{r.Wins}/{r.Losses}",
                Cell = r =>
                {
                    if (r.Wins == 0 && r.Losses == 0)
                        return RowCell(r, new Text { Content = "Clean", FontSize = 12, Color = p.TextSecondary, TextWrap = TextWrap.NoWrap, TextMaxLines = 1 });

                    var badges = new List<Blob>();
                    if (r.Wins > 0)
                        badges.Add(new Text { Content = $"+{r.Wins}", FontSize = 11.5, FontWeight = 600, Color = p.Win, TextWrap = TextWrap.NoWrap, TextMaxLines = 1 });
                    if (r.Losses > 0)
                        badges.Add(new Text { Content = $"−{r.Losses}", FontSize = 11.5, FontWeight = 600, Color = p.Loss, TextWrap = TextWrap.NoWrap, TextMaxLines = 1 });

                    double total = r.Wins + r.Losses;
                    double winPct = total > 0 ? r.Wins / total * 100.0 : 0;
                    double lossPct = total > 0 ? r.Losses / total * 100.0 : 0;
                    var bar = new Container
                    {
                        DefaultStyle = new Style { Width = 44, Height = 5, BorderRadius = p.Radius(3), BackgroundColor = p.SubtleBorder, Overflow = Overflow.Hidden, FlexShrink = 0 },
                        Children =
                        [
                            new Row
                            {
                                Width = Length.Percent(100),
                                Height = Length.Percent(100),
                                Children =
                                [
                                    new Container { DefaultStyle = new Style { Width = Length.Percent(winPct), Height = Length.Percent(100), BackgroundColor = p.Win } },
                                    new Container { DefaultStyle = new Style { Width = Length.Percent(lossPct), Height = Length.Percent(100), BackgroundColor = p.Loss } }
                                ]
                            }
                        ]
                    };
                    return RowCell(
                        r,
                        SkylightUi.Tip(
                            new Row { Gap = 6, AlignItems = AlignItems.Center, Children = [bar, .. badges] },
                            $"Wins {SkylightUi.Count(r.Wins, "file")}, loses {SkylightUi.Count(r.Losses, "file")}. Double-click the row to open it in the graph."));
                }
            });
        }

        if (!narrow && IsColVisible("plugins"))
        {
            columns.Add(new()
            {
                Id = "plugins",
                Header = "Plugins",
                HeaderContent = HeaderCell("Plugins", p),
                Width = 125,
                MinWidth = 72,
                Resizable = true,
                Value = r => r.PluginsSummary,
                Cell = r => RowCell(r, new Text
                {
                    Content = r.PluginsSummary,
                    FontSize = 12,
                    Color = p.TextSecondary,
                    TextWrap = TextWrap.NoWrap,
                    TextMaxLines = 1,
                    TextTrimming = TextTrimming.Ellipsis
                })
            });
        }

        if (!narrow && IsColVisible("source"))
        {
            columns.Add(new()
            {
                Id = "source",
                Header = "Source",
                HeaderContent = HeaderCell("Source", p),
                Width = 110,
                MinWidth = 72,
                Resizable = true,
                Value = r => r.ImportedFrom,
                Cell = r => RowCell(r, new Text
                {
                    Content = r.ImportedFrom,
                    FontSize = 12,
                    Color = p.TextSecondary,
                    TextWrap = TextWrap.NoWrap,
                    TextMaxLines = 1,
                    TextTrimming = TextTrimming.Ellipsis
                })
            });
        }

        var selectedCount = _selectedModIds.Count;
        var selectedDetail = selectedCount > 1
            ? $"{selectedCount} mods selected (Ctrl+T / Space toggle • Ctrl+O off • Ctrl+Shift+O on • Esc clear)"
            : selectedMod == null
                ? ctrl.State.Mods.Count == 0 ? string.Empty : "Space toggle • Ctrl+↑/↓ reorder • Ctrl+A select all • Ctrl+D deploy"
                : $"{selectedMod.SourcePath} ({selectedMod.TotalBytes / 1024.0:N0} KB){(string.IsNullOrWhiteSpace(selectedMod.Notes) ? "" : $" | {selectedMod.Notes}")}";

        var summaryLine = _statusText == "Ready."
            ? (rows.Count == ctrl.State.Mods.Count ? string.Empty : $"Showing {rows.Count} of {SkylightUi.Count(ctrl.State.Mods.Count, "mod")}")
            : _statusText;

        var rootChildren = new List<Blob>
        {
            SkylightUi.PageHeader(
                p,
                "Mods",
                "Lower rows win conflicts. Right-click a row for actions.",
                ctrl.State.Mods.Count == 0 ? null : $"{enabledCount} of {ctrl.State.Mods.Count} active",
                SkylightUi.Tip(
                    new ActionButton("Install Mod", (Action)(() => ui.OpenInstallLinkModal()), ButtonVariant.Primary)
                    {
                        Leading = SkylightIcons.Download(p.OnAccent, 13),
                        Density = Density.Compact
                    },
                    "Install from a Nexus Mods link, nxm:// link, or a downloaded archive"),
                SkylightUi.Tip(
                    new ActionButton("Add Folder", (Action)(() => _ = AddFolderAsync()), ButtonVariant.Outline)
                    {
                        Leading = SkylightIcons.Folder(p.TextPrimary, 13),
                        Density = Density.Compact
                    },
                    "Register an already-extracted mod folder into the staging list"),
                SkylightUi.Tip(
                    new ActionButton("Categories", (Action)(() => { ui.CategoryEditorOpen = true; ui.NotifyChanged(); }), ButtonVariant.Outline)
                    {
                        Leading = SkylightIcons.Tag(p.TextPrimary, 13),
                        Density = Density.Compact
                    },
                    "Edit category names, colors, and category sort order")),

            // Unified single-tier wrapping toolbar
            new Container
            {
                DefaultStyle = ctrl.State.Mods.Count == 0 ? new Style { Display = Display.None } : GooThemeService.ToolbarStyle(p),
                Width = Length.Percent(100),
                Children =
                [
                    new Row
                    {
                        Gap = 8,
                        AlignItems = AlignItems.Center,
                        FlexWrap = FlexWrap.Wrap,
                        Width = Length.Percent(100),
                        Children = BuildToolbarChildren(ui, p, sortItems, narrowToolbar, selectedMod)
                    }
                ]
            },

            _selectedModIds.Count > 0 ? BuildBatchBar(ui, p) : new Container { DefaultStyle = new Style { Display = Display.None } },

            new Container
            {
                DefaultStyle = new Style { Flex = 1, MinHeight = 160, Width = Length.Percent(100) },
                OnPointerDown = (Action<PointerEvent>)(pe =>
                {
                    if (pe.Button != PointerButton.Secondary)
                        return;

                    if (pe.Position.Y <= 34)
                    {
                        ui.ColumnManagerOpen = true;
                        ui.NotifyChanged();
                        return;
                    }

                    // Fallback across cell padding & open gaps anywhere in the row
                    if (Math.Abs(Environment.TickCount64 - _lastRowContextTickMs) < 35)
                        return;

                    double scrollY = _gridViewportHandle.IsMounted ? _gridViewportHandle.ScrollOffset.Y : 0;
                    double bodyY = pe.Position.Y - 32.0 + scrollY;
                    int idx = (int)Math.Floor(bodyY / 36.0);
                    if (idx >= 0 && idx < rows.Count)
                        OpenContextMenuForRow(rows[idx], pe.WindowPosition);
                }),
                Children = rows.Count == 0
                    ? new Blob[]
                    {
                        ctrl.State.Mods.Count == 0
                        ? new EmptyState
                        {
                            Title = "No mods yet.",
                            Description = "Install one from a Nexus link or archive, or bring your setup over from Vortex.",
                            Action = new Row
                            {
                                Gap = 8,
                                Children =
                                [
                                    new ActionButton("Install Mod", (Action)(() => ui.OpenInstallLinkModal()), ButtonVariant.Primary) { Density = Density.Compact },
                                    new ActionButton("Import from Vortex", (Action)(() => ui.NavigateTo("import")), ButtonVariant.Outline) { Density = Density.Compact }
                                ]
                            }
                        }
                        : new EmptyState
                        {
                            Title = "No mods match your filter.",
                            Description = "Try a different search or clear the category filter.",
                            Action = new ActionButton("Clear filters", (Action)(() =>
                            {
                                _search = string.Empty;
                                _categoryFilters.Clear();
                                Rebuild();
                            }), ButtonVariant.Outline) { Density = Density.Compact }
                        }
                    }
                    : new Blob[]
                    {
                    new DataGrid<ModRow>
                    {
                        ViewportHandle = _gridViewportHandle,
                        HeaderHeight = 32,
                        Columns = columns,
                        Rows = rows,
                        RowKey = r => r.Mod.Id,
                        SelectedId = _selectedModId,
                        SelectedIds = _selectedModIds.ToList(),
                        SelectionMode = SelectionMode.Multiple,
                        ColumnWidths = _columnWidths.Count > 0 ? _columnWidths : null,
                        FitColumnsToViewport = true,
                        OnColumnWidthsChange = (Action<IReadOnlyDictionary<string, double>>)(w =>
                        {
                            _userResizedColumns = true;
                            _columnWidths = new Dictionary<string, double>(w, StringComparer.Ordinal);
                            Rebuild();
                        }),
                        OnColumnWidthsCommit = (Action<IReadOnlyDictionary<string, double>>)(w =>
                        {
                            if (_userResizedColumns)
                                _ = SaveColumnWidthsAsync(w);
                        }),
                        ShowRowHover = true,
                        RowHeight = 36,
                        Density = Density.Compact,
                        CellStyle = new Style { Padding = new Edges(3, 6) },
                        Style = new Style { Width = Length.Percent(100), Height = Length.Percent(100) },
                        OnSelect = (Action<string?>)(id =>
                        {
                            _selectedModId = id;
                            if (!string.IsNullOrWhiteSpace(id) && !_selectedModIds.Contains(id))
                                _selectedModIds = new HashSet<string>(new[] { id }, StringComparer.OrdinalIgnoreCase);
                            Rebuild();
                        }),
                        OnSelectionChange = (Action<IReadOnlyList<string>>)(ids =>
                        {
                            _selectedModIds = new HashSet<string>(ids, StringComparer.OrdinalIgnoreCase);
                            _selectedModId = ids.Count > 0 ? ids[^1] : null;
                            Rebuild();
                        }),
                        OnSelectAll = (Action)SelectAllVisible,
                        OnRowInvoke = (Action<string>)(modId =>
                        {
                            _selectedModId = modId;
                            var hit = rows.FirstOrDefault(r => r.Mod.Id == modId);
                            if (hit != null)
                                ui.InspectModInGraph(hit.Mod.Name);
                        })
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
                    new Text { Content = summaryLine, FontSize = 11.5, Color = p.TextSecondary, Flex = 1, MinWidth = 0, TextWrap = TextWrap.NoWrap, TextMaxLines = 1, TextTrimming = TextTrimming.Ellipsis },
                    new Text { Content = selectedDetail, FontSize = 11.5, Color = p.TextSecondary, MaxWidth = 460, TextWrap = TextWrap.NoWrap, TextMaxLines = 1, TextTrimming = TextTrimming.Ellipsis }
                ]
            }
        };

        if (_contextMod != null)
        {
            var cmMod = _contextMod;
            var menuItems = BuildContextMenuItems(cmMod);
            rootChildren.Add(new Menu
            {
                Open = _contextMenuOpen,
                WindowPoint = _contextMenuPoint,
                Items = menuItems,
                Style = new Style
                {
                    Width = 264,
                    MinWidth = 220,
                    MaxWidth = 280,
                    Padding = new Edges(4)
                },
                ItemStyle = new Style
                {
                    Height = 28,
                    Padding = new Edges(4, 10),
                    FontSize = 12.5
                },
                OnOpenChange = (Action<bool>)(open => { _contextMenuOpen = open; Rebuild(); })
            });
        }

        var page = new Column
        {
            Width = Length.Percent(100),
            Height = Length.Percent(100),
            Padding = new Edges(16, 16, 10, 16),
            Gap = 10,
            Children = rootChildren
        };

        var detailsMod = _detailsModId == null ? null : ctrl.State.Mods.FirstOrDefault(m => m.Id == _detailsModId);
        if (detailsMod == null)
        {
            if (_detailsModId != null)
                _detailsModId = null;
            return page;
        }

        return new Container
        {
            DefaultStyle = new Style { Width = Length.Percent(100), Height = Length.Percent(100) },
            Children =
            [
                page,
                new Container
                {
                    DefaultStyle = new Style { Position = PositionType.Absolute, Inset = 0, BackgroundColor = Color.Black.WithAlpha(0.30), Cursor = Cursor.Pointer },
                    OnClick = (Action)(() => { _detailsModId = null; Rebuild(); })
                },
                BuildDetailsDrawer(ui, p, detailsMod)
            ]
        };
    }

    private Blob BuildDetailsDrawer(GooUiContext ui, SkylightThemePalette p, ModEntry mod)
    {
        var ctrl = ui.Controller;
        var node = ctrl.Graph.Nodes.FirstOrDefault(n => n.ModId.Equals(mod.Id, StringComparison.OrdinalIgnoreCase));
        int priority = mod.Priority;
        int wins = node?.WinsAgainstCount ?? 0;
        int losses = node?.LosesToCount ?? 0;
        int fileCount = mod.FileCount > 0 ? mod.FileCount : node?.TotalFiles ?? 0;
        var color = GooThemeService.ParseHex(ctrl.ResolveModColorHex(mod), p.Accent);

        var winFiles = ctrl.Graph.Conflicts
            .Where(c => c.WinnerModId.Equals(mod.Id, StringComparison.OrdinalIgnoreCase))
            .Take(25)
            .Select(c => c.RelativePath)
            .ToList();
        var lossFiles = ctrl.Graph.Conflicts
            .Where(c => c.LoserModIds.Contains(mod.Id, StringComparer.OrdinalIgnoreCase) ||
                        (c.AllModIdsInOrder.Contains(mod.Id, StringComparer.OrdinalIgnoreCase) && !c.WinnerModId.Equals(mod.Id, StringComparison.OrdinalIgnoreCase)))
            .Take(25)
            .Select(c => c.RelativePath)
            .ToList();

        Blob MetaCell(string label, string value, Color? valueColor = null) => new Container
        {
            DefaultStyle = new Style { Flex = 1, MinWidth = 0, BackgroundColor = p.Input, BorderColor = p.SubtleBorder, BorderWidth = 1, BorderRadius = p.Radius(7), Padding = new Edges(6, 9) },
            Children =
            [
                new Column
                {
                    Gap = 2,
                    Children =
                    [
                        new Text { Content = label, FontSize = 11, FontWeight = 600, Color = p.TextSecondary, TextWrap = TextWrap.NoWrap, TextMaxLines = 1 },
                        new Text { Content = value, FontSize = 12, FontWeight = 600, Color = valueColor ?? p.TextPrimary, TextWrap = TextWrap.NoWrap, TextMaxLines = 1, TextTrimming = TextTrimming.Ellipsis }
                    ]
                }
            ]
        };

        Blob SectionLabel(string text) => new Text { Content = text, FontSize = 11, FontWeight = 700, Color = p.TextSecondary, LetterSpacing = 0.6, TextWrap = TextWrap.NoWrap, TextMaxLines = 1 };

        Blob FileRow(string path, bool win)
        {
            return new Container
            {
                DefaultStyle = new Style { Width = Length.Percent(100), Padding = new Edges(4, 6), BackgroundColor = p.Input, BorderColor = p.SubtleBorder, BorderWidth = 1, BorderRadius = p.Radius(6) },
                Children =
                [
                    new Row
                    {
                        Gap = 6,
                        AlignItems = AlignItems.Center,
                        Width = Length.Percent(100),
                        Children =
                        [
                            new Container
                            {
                                DefaultStyle = new Style { Padding = new Edges(1, 5), BackgroundColor = (win ? p.Win : p.Loss).WithAlpha(0.16), BorderRadius = p.Radius(4), FlexShrink = 0 },
                                Children = [new Text { Content = win ? "WIN" : "LOST", FontSize = 11, FontWeight = 700, Color = win ? p.Win : p.Loss, TextWrap = TextWrap.NoWrap, TextMaxLines = 1 }]
                            },
                            new Text { Content = path, FontSize = 11, FontFamily = "Consolas", Color = p.TextSecondary, Flex = 1, MinWidth = 0, TextWrap = TextWrap.NoWrap, TextMaxLines = 1, TextTrimming = TextTrimming.Ellipsis }
                        ]
                    }
                ]
            };
        }

        var bodyChildren = new List<Blob>
        {
            new Row
            {
                Gap = 6,
                Width = Length.Percent(100),
                Children =
                [
                    MetaCell("Priority", $"#{priority:00}"),
                    MetaCell("Files", fileCount.ToString("N0")),
                    MetaCell("State", mod.Enabled ? "Enabled" : "Disabled", mod.Enabled ? p.Win : p.TextSecondary)
                ]
            },
            SectionLabel("Category"),
            new Row
            {
                Gap = 6,
                AlignItems = AlignItems.Center,
                Width = Length.Percent(100),
                Children =
                [
                    new Container { DefaultStyle = new Style { Width = 9, Height = 9, BorderRadius = p.Radius(5), BackgroundColor = color, FlexShrink = 0 } },
                    new ComboBox
                    {
                        AccessibilityName = "Category",
                        Items = ctrl.State.Settings.Categories.OrderBy(c => c.SortOrder).Select(c => new SelectionItem(c.Name, c.Name)).ToList(),
                        SelectedId = mod.Category,
                        Density = Density.Compact,
                        Style = new Style { Flex = 1 },
                        OnSelect = (Action<string>)(name =>
                        {
                            var cat = ctrl.State.Settings.Categories.FirstOrDefault(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                            _ = SetCategoryBatchAsync(new List<ModEntry> { mod }, name, cat?.ColorHex);
                        })
                    }
                ]
            },
            SectionLabel("Conflicts"),
        };

        if (wins == 0 && losses == 0)
        {
            bodyChildren.Add(new Text { Content = $"No conflicting files{(mod.Enabled ? string.Empty : " (mod is disabled)")}.", FontSize = 11.5, Color = p.TextSecondary, TextWrap = TextWrap.Wrap });
        }
        else
        {
            if (winFiles.Count > 0)
            {
                bodyChildren.Add(new Text { Content = $"Wins {SkylightUi.Count(wins, "file")}", FontSize = 11, FontWeight = 600, Color = p.Win, TextWrap = TextWrap.NoWrap, TextMaxLines = 1 });
                foreach (var path in winFiles)
                    bodyChildren.Add(FileRow(path, win: true));
            }
            if (lossFiles.Count > 0)
            {
                bodyChildren.Add(new Text { Content = $"Loses {SkylightUi.Count(losses, "file")}", FontSize = 11, FontWeight = 600, Color = p.Loss, TextWrap = TextWrap.NoWrap, TextMaxLines = 1 });
                foreach (var path in lossFiles)
                    bodyChildren.Add(FileRow(path, win: false));
            }
        }

        if (mod.Plugins.Count > 0)
        {
            bodyChildren.Add(SectionLabel($"Plugins ({mod.Plugins.Count})"));
            foreach (var plugin in mod.Plugins)
            {
                bodyChildren.Add(new Container
                {
                    DefaultStyle = new Style { Width = Length.Percent(100), Padding = new Edges(4, 6), BackgroundColor = p.Input, BorderColor = p.SubtleBorder, BorderWidth = 1, BorderRadius = p.Radius(6) },
                    Children = [new Text { Content = plugin, FontSize = 11, FontFamily = "Consolas", Color = p.TextSecondary, TextWrap = TextWrap.NoWrap, TextMaxLines = 1, TextTrimming = TextTrimming.Ellipsis }]
                });
            }
        }

        bodyChildren.Add(SectionLabel("Notes"));
        bodyChildren.Add(new TextArea
        {
            AccessibilityName = "Notes",
            Value = mod.Notes ?? string.Empty,
            Placeholder = "Add a note about this mod…",
            MinimumRows = 3,
            MaximumRows = 5,
            Style = new Style { Width = Length.Percent(100), Height = 74 },
            OnChange = (Action<string>)(v => { mod.Notes = v; })
        });

        return new Container
        {
            DefaultStyle = new Style
            {
                Position = PositionType.Absolute,
                Right = 0,
                Top = 0,
                Bottom = 0,
                Width = 344,
                BackgroundColor = p.Card,
                BorderColor = p.Border,
                BorderStartColor = p.Border,
                BorderStartWidth = 1,
                FlexShrink = 0
            },
            Children =
            [
                new Column
                {
                    Width = Length.Percent(100),
                    Height = Length.Percent(100),
                    Children =
                    [
                        new Row
                        {
                            Gap = 8,
                            Padding = new Edges(10, 14),
                            Width = Length.Percent(100),
                            AlignItems = AlignItems.Center,
                            Children =
                            [
                                new Column
                                {
                                    Flex = 1,
                                    MinWidth = 0,
                                    Gap = 2,
                                    Children =
                                    [
                                        new Text { Content = mod.Name, FontSize = 14, FontWeight = 700, Color = p.TextPrimary, TextWrap = TextWrap.NoWrap, TextMaxLines = 1, TextTrimming = TextTrimming.Ellipsis },
                                        new Text
                                        {
                                            Content = $"{mod.Author ?? "Unknown"} · v{mod.Version} · {(string.IsNullOrWhiteSpace(mod.ImportedFrom) ? "Local" : mod.ImportedFrom)}",
                                            FontSize = 11,
                                            Color = p.TextSecondary,
                                            TextWrap = TextWrap.NoWrap,
                                            TextMaxLines = 1,
                                            TextTrimming = TextTrimming.Ellipsis
                                        }
                                    ]
                                },
                                SkylightUi.Tip(
                                    new IconButton
                                    {
                                        Icon = SkylightIcons.Remove(p.TextSecondary, 14),
                                        Variant = ButtonVariant.Ghost,
                                        Density = Density.Compact,
                                        AccessibilityName = "Close details",
                                        OnClick = (Action)(() => { _detailsModId = null; Rebuild(); })
                                    },
                                    "Close details")
                            ]
                        },
                        new Container
                        {
                            DefaultStyle = new Style { Flex = 1, MinHeight = 0, Width = Length.Percent(100), OverflowY = Overflow.Scroll, Padding = new Edges(10, 14) },
                            Children = [new Column { Gap = 8, Width = Length.Percent(100), Children = bodyChildren }]
                        },
                        new Row
                        {
                            Gap = 6,
                            FlexWrap = FlexWrap.Wrap,
                            Padding = new Edges(8, 12),
                            Width = Length.Percent(100),
                            AlignItems = AlignItems.Center,
                            Children =
                            [
                                new ActionButton(mod.Enabled ? "Disable" : "Enable", (Action)(() => ToggleModFast(mod, !mod.Enabled)), ButtonVariant.Outline) { Density = Density.Compact },
                                SkylightUi.Tip(
                                    new IconButton { Icon = SkylightIcons.ArrowUp(p.TextPrimary, 13), Variant = ButtonVariant.Outline, Density = Density.Compact, AccessibilityName = "Move up", OnClick = (Action)(() => _ = MoveBatchOrSingleAsync(mod, -1)) },
                                    "Move up"),
                                SkylightUi.Tip(
                                    new IconButton { Icon = SkylightIcons.ArrowDown(p.TextPrimary, 13), Variant = ButtonVariant.Outline, Density = Density.Compact, AccessibilityName = "Move down", OnClick = (Action)(() => _ = MoveBatchOrSingleAsync(mod, +1)) },
                                    "Move down"),
                                new ActionButton("Reinstall", (Action)(() => _ = ReinstallModAsync(mod)), ButtonVariant.Outline) { Density = Density.Compact },
                                SkylightUi.Spacer(),
                                new ActionButton("Remove", (Action)(() => _ = RemoveSelectedOrSingleAsync(mod, false)), ButtonVariant.Ghost) { Density = Density.Compact }
                            ]
                        }
                    ]
                }
            ]
        };
    }

    private List<Blob> BuildToolbarChildren(GooUiContext ui, SkylightThemePalette p, List<SelectionItem> sortItems, bool narrowToolbar, ModEntry? selectedMod)
    {
        var ctrl = ui.Controller;
        var children = new List<Blob>
        {
            SkylightUi.Tip(
                new TextField
                {
                    AccessibilityName = "Filter mods",
                    Value = _search,
                    Placeholder = "Filter mods…",
                    Clearable = true,
                    Density = Density.Compact,
                    Style = new Style { Width = Length.Percent(100) },
                    OnChange = (Action<string>)(v => { _search = v; Rebuild(); })
                },
                "Filter mod rows by mod name, category, or owning plugin",
                wrapperStyle: new Style { Flex = 1, MinWidth = 150, MaxWidth = narrowToolbar ? null : 320 })
        };

        if (narrowToolbar)
        {
            children.Add(BuildCategoryDropdown(ui, p));
        }

        children.Add(SkylightUi.Tip(
            new ComboBox
            {
                AccessibilityName = "Sort mods by",
                Items = sortItems,
                SelectedId = _sortBy,
                Density = Density.Compact,
                Style = new Style { Width = 136 },
                OnSelect = (Action<string>)(id => { _sortBy = id; Rebuild(); })
            },
            "Change display sort order (Deployment always follows numeric priority)"));

        children.Add(SkylightUi.Tip(
            new ActionButton("Group Color", (Action)(() => _ = GroupByColorAsync()), ButtonVariant.Outline) { Density = Density.Compact },
            "Reorder mod priorities to group mods together by category & color"));

        if (!narrowToolbar)
        {
            children.Add(SkylightUi.Divider(p));
            children.Add(SkylightUi.Tip(
                new IconButton { Icon = SkylightIcons.ArrowUp(p.TextPrimary), Variant = ButtonVariant.Outline, Density = Density.Compact, AccessibilityName = "Move Up", Disabled = selectedMod == null && _selectedModIds.Count == 0, OnClick = (Action)(() => _ = MoveBatchOrSingleAsync(selectedMod, -1)) },
                "Move selected mod(s) higher in the list (Ctrl+Up)"));
            children.Add(SkylightUi.Tip(
                new IconButton { Icon = SkylightIcons.ArrowDown(p.TextPrimary), Variant = ButtonVariant.Outline, Density = Density.Compact, AccessibilityName = "Move Down", Disabled = selectedMod == null && _selectedModIds.Count == 0, OnClick = (Action)(() => _ = MoveBatchOrSingleAsync(selectedMod, +1)) },
                "Move selected mod(s) lower in the list (Ctrl+Down)"));
            children.Add(SkylightUi.Tip(
                new IconButton { Icon = SkylightIcons.Folder(p.TextPrimary), Variant = ButtonVariant.Outline, Density = Density.Compact, AccessibilityName = "Open Folder", Disabled = selectedMod == null, OnClick = (Action)(() => OpenFolder(selectedMod)) },
                "Open selected mod's staging folder in Windows Explorer"));
            // Chips get their own line so the search and sort controls stay put as categories grow.
            children.Add(BuildCategoryChips(ui, p));
        }

        return children;
    }

    private static Dictionary<string, int> CategoryCounts(GooUiContext ui)
    {
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in ui.Controller.State.Mods)
            counts[m.Category] = counts.TryGetValue(m.Category, out var n) ? n + 1 : 1;
        return counts;
    }

    private static List<(string Name, string ColorHex, int Count)> OrderedCategories(GooUiContext ui)
    {
        var counts = CategoryCounts(ui);
        var list = ui.Controller.State.Settings.Categories
            .OrderBy(c => c.SortOrder)
            .Select(c => (c.Name, c.ColorHex, counts.TryGetValue(c.Name, out var n) ? n : 0))
            .ToList();
        foreach (var name in counts.Keys)
        {
            if (!list.Any(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                list.Add((name, "#64748B", counts[name]));
        }
        return list;
    }

    private Blob BuildCategoryChips(GooUiContext ui, SkylightThemePalette p)
    {
        var cats = OrderedCategories(ui);
        int total = ui.Controller.State.Mods.Count;
        var chips = new List<Blob>
        {
            BuildChip(p, "All", null, total, _categoryFilters.Count == 0, () => ToggleCategoryFilter(null))
        };
        foreach (var c in cats.Where(c => c.Count > 0 || _categoryFilters.Contains(c.Name)))
        {
            var name = c.Name;
            chips.Add(BuildChip(p, c.Name, c.ColorHex, c.Count, _categoryFilters.Contains(c.Name), () => ToggleCategoryFilter(name)));
        }
        return new Row { Gap = 5, Width = Length.Percent(100), AlignItems = AlignItems.Center, FlexWrap = FlexWrap.Wrap, Children = chips };
    }

    private static Blob BuildChip(SkylightThemePalette p, string label, string? dotHex, int count, bool active, Action onClick)
    {
        var rowChildren = new List<Blob>();
        if (!string.IsNullOrWhiteSpace(dotHex))
        {
            rowChildren.Add(new Container
            {
                DefaultStyle = new Style { Width = 7, Height = 7, BorderRadius = p.Radius(4), BackgroundColor = GooThemeService.ParseHex(dotHex, p.Accent), FlexShrink = 0 }
            });
        }
        rowChildren.Add(new Text
        {
            Content = $"{label}  {count}",
            FontSize = 11.5,
            FontWeight = 600,
            Color = active ? p.TextPrimary : p.TextSecondary,
            TextWrap = TextWrap.NoWrap,
            TextMaxLines = 1
        });

        return SkylightUi.Press(new Container
        {
            DefaultStyle = new Style
            {
                Height = 26,
                Padding = new Edges(0, 9),
                BorderRadius = p.Radius(13),
                BackgroundColor = active ? p.Accent.WithAlpha(0.18) : Color.Transparent,
                BorderColor = active ? p.Accent.WithAlpha(0.45) : p.Border,
                BorderWidth = 1,
                Cursor = Cursor.Pointer,
                FlexDirection = FlexDirection.Row, AlignItems = AlignItems.Center
            },
            HoverStyle = active ? null : new Style { BackgroundColor = p.Hover },
            OnClick = (Action)onClick,
            Children = [new Row { Gap = 6, AlignItems = AlignItems.Center, Children = rowChildren }]
        }, $"{label}, {count}", active);
    }

    private Blob BuildCategoryDropdown(GooUiContext ui, SkylightThemePalette p)
    {
        var cats = OrderedCategories(ui);
        int total = ui.Controller.State.Mods.Count;
        int changed = _categoryFilters.Count;

        var triggerChildren = new List<Blob>
        {
            SkylightIcons.Filter(changed > 0 ? p.Accent : p.TextSecondary, 14),
            new Text { Content = "Categories", FontSize = 12, FontWeight = 600, Color = p.TextPrimary, TextWrap = TextWrap.NoWrap, TextMaxLines = 1 },
            SkylightIcons.ChevronDown(p.TextSecondary, 12)
        };
        if (changed > 0)
        {
            triggerChildren.Add(new Container
            {
                DefaultStyle = new Style
                {
                    MinWidth = 17,
                    Height = 17,
                    Padding = new Edges(0, 4),
                    BorderRadius = p.Radius(9),
                    BackgroundColor = p.Accent,
                    AlignItems = AlignItems.Center,
                    JustifyContent = JustifyContent.Center,
                    FlexShrink = 0
                },
                Children = [new Text { Content = changed.ToString(), FontSize = 11, FontWeight = 700, Color = p.OnAccent, TextWrap = TextWrap.NoWrap, TextMaxLines = 1 }]
            });
        }

        var items = new List<MenuItem>
        {
            new()
            {
                Id = "__all__",
                Label = $"All categories  ({total})",
                Checked = changed == 0,
                OnClick = (Action)(() => { _categoryFilters.Clear(); Rebuild(); })
            },
            MenuItem.Divider("cat-sep")
        };
        foreach (var c in cats)
        {
            var name = c.Name;
            items.Add(new MenuItem
            {
                Id = "cat:" + c.Name,
                Label = $"{c.Name}  ({c.Count})",
                Checked = _categoryFilters.Contains(c.Name),
                Leading = new Container
                {
                    DefaultStyle = new Style { Width = 9, Height = 9, BorderRadius = p.Radius(5), BackgroundColor = GooThemeService.ParseHex(c.ColorHex, p.Accent), FlexShrink = 0 }
                },
                OnClick = (Action)(() => { ToggleCategoryFilter(name); })
            });
        }
        items.Add(MenuItem.Divider("cat-sep2"));
        items.Add(new MenuItem
        {
            Id = "cat-clear",
            Label = "Clear filter",
            Disabled = changed == 0,
            OnClick = (Action)(() => { _categoryFilters.Clear(); Rebuild(); })
        });

        return new Container
        {
            Children =
            [
                SkylightUi.Press(new Container
                {
                    Handle = _catDropHandle,
                    DefaultStyle = new Style
                    {
                        Height = 32,
                        Padding = new Edges(0, 10),
                        BorderRadius = p.Radius(7),
                        BackgroundColor = changed > 0 ? p.Accent.WithAlpha(0.16) : p.Card,
                        BorderColor = changed > 0 ? p.Accent.WithAlpha(0.45) : p.Border,
                        BorderWidth = 1,
                        Cursor = Cursor.Pointer,
                        FlexDirection = FlexDirection.Row, AlignItems = AlignItems.Center
                    },
                    HoverStyle = new Style { BackgroundColor = p.Hover },
                    OnClick = (Action)(() => { _catMenuOpen = !_catMenuOpen; Rebuild(); }),
                    Children = [new Row { Gap = 6, AlignItems = AlignItems.Center, Children = triggerChildren }]
                }, "Filter by category"),
                new Menu
                {
                    Anchor = _catDropHandle,
                    Open = _catMenuOpen,
                    DismissOnActivate = false,
                    Items = items,
                    OnOpenChange = (Action<bool>)(open => { _catMenuOpen = open; Rebuild(); }),
                    Style = new Style { Width = 272, MinWidth = 240, Padding = new Edges(5) },
                    ItemStyle = new Style { Height = 30, Padding = new Edges(4, 9), FontSize = 12.5 }
                }
            ]
        };
    }

    private void ToggleCategoryFilter(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            _categoryFilters.Clear();
        else if (!_categoryFilters.Remove(name))
            _categoryFilters.Add(name);
        Rebuild();
    }

    private Blob BuildBatchBar(GooUiContext ui, SkylightThemePalette p)
    {
        int count = _selectedModIds.Count;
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
                        new ActionButton("Enable", (Action)(() => SetSelectedModsEnabled(true)), ButtonVariant.Subtle) { Density = Density.Compact },
                        new ActionButton("Disable", (Action)(() => SetSelectedModsEnabled(false)), ButtonVariant.Subtle) { Density = Density.Compact },
                        SkylightUi.Divider(p),
                        new ActionButton("Up", (Action)(() => _ = MoveBatchOrSingleAsync(null, -1)), ButtonVariant.Subtle) { Leading = SkylightIcons.ArrowUp(p.TextPrimary, 13), Density = Density.Compact },
                        new ActionButton("Down", (Action)(() => _ = MoveBatchOrSingleAsync(null, +1)), ButtonVariant.Subtle) { Leading = SkylightIcons.ArrowDown(p.TextPrimary, 13), Density = Density.Compact },
                        new ActionButton("Remove", (Action)(() => _ = RemoveSelectedOrSingleAsync(null, false)), ButtonVariant.Subtle) { Leading = SkylightIcons.Remove(p.Loss, 13), Density = Density.Compact },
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
                                    _selectedModIds.Clear();
                                    _selectedModId = null;
                                    Rebuild();
                                })
                            },
                            "Clear selection (Esc)")
                    ]
                }
            ]
        };
    }

    private Blob HeaderCell(string title, SkylightThemePalette p, bool center = false) => new Container
    {
        DefaultStyle = new Style
        {
            Width = Length.Percent(100),
            Height = Length.Percent(100),
            FlexDirection = FlexDirection.Row, AlignItems = AlignItems.Center,
            JustifyContent = center ? JustifyContent.Center : JustifyContent.Start
        },
        OnPointerDown = (Action<PointerEvent>)(pe =>
        {
            if (pe.Button == PointerButton.Secondary)
            {
                Props.ColumnManagerOpen = true;
                Props.NotifyChanged();
            }
        }),
        OnPointerUp = (Action<PointerEvent>)(pe =>
        {
            if (pe.Button == PointerButton.Secondary)
            {
                Props.ColumnManagerOpen = true;
                Props.NotifyChanged();
            }
        }),
        Children =
        [
            SkylightUi.Tip(
                new Text
                {
                    Content = title,
                    FontSize = 12,
                    FontWeight = 600,
                    Color = p.TextSecondary,
                    TextWrap = TextWrap.NoWrap,
                    TextMaxLines = 1,
                    TextTrimming = TextTrimming.Ellipsis
                },
                $"{title} — Right-click column header to choose visible columns • Drag divider to resize",
                wrapperStyle: new Style
                {
                    Width = Length.Percent(100),
                    Height = Length.Percent(100),
                    FlexDirection = FlexDirection.Row, AlignItems = AlignItems.Center,
                    JustifyContent = center ? JustifyContent.Center : JustifyContent.Start
                })
        ]
    };

    private Blob RowCell(ModRow r, Blob content, bool center = false) => new Container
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
                OpenContextMenuForRow(r, pe.WindowPosition);
        }),
        Children = [content]
    };

    private void OpenContextMenuForRow(ModRow r, Point windowPoint)
    {
        _lastRowContextTickMs = Environment.TickCount64;
        _selectedModId = r.Mod.Id;
        if (!_selectedModIds.Contains(r.Mod.Id))
            _selectedModIds = new HashSet<string>(new[] { r.Mod.Id }, StringComparer.OrdinalIgnoreCase);
        _contextMod = r.Mod;
        _contextMenuPoint = windowPoint;
        _contextMenuOpen = true;
        Rebuild();
    }

    private List<ModEntry> ResolveTargetMods(ModEntry? fallbackMod)
    {
        var selected = Props.Controller.State.Mods
            .Where(m => _selectedModIds.Contains(m.Id))
            .OrderBy(m => m.Priority)
            .ToList();
        if (selected.Count > 0)
            return selected;
        return fallbackMod != null ? new List<ModEntry> { fallbackMod } : new List<ModEntry>();
    }

    private bool HandleShortcut(Key key, KeyModifiers modifiers, bool editingText)
    {
        if (!string.Equals(Props.ActiveNavId, "mods", StringComparison.OrdinalIgnoreCase))
            return false;

        if (key == Key.Escape)
        {
            if (_contextMenuOpen)
            {
                _contextMenuOpen = false;
                Rebuild();
                return true;
            }
            if (_detailsModId != null)
            {
                _detailsModId = null;
                Rebuild();
                return true;
            }
            if (_selectedModIds.Count > 0 || _selectedModId != null)
            {
                _selectedModIds.Clear();
                _selectedModId = null;
                Rebuild();
                return true;
            }
            return false;
        }

        if (modifiers.HasCtrl && !modifiers.HasShift && !modifiers.HasAlt && key == Key.D)
        {
            _ = DeployAsync();
            return true;
        }

        if (editingText)
            return false;

        if (modifiers.HasCtrl && !modifiers.HasShift && !modifiers.HasAlt)
        {
            switch (key)
            {
                case Key.A:
                    SelectAllVisible();
                    return true;
                case Key.I:
                    InvertSelection();
                    return true;
                case Key.T:
                    ToggleSelectedMods();
                    return true;
                case Key.O:
                    SetSelectedModsEnabled(false);
                    return true;
                case Key.H:
                    _ = ToggleShowCategoriesAsync(!Props.Controller.State.Settings.ShowModCategories);
                    return true;
                case Key.Up:
                    _ = MoveBatchOrSingleAsync(null, -1);
                    return true;
                case Key.Down:
                    _ = MoveBatchOrSingleAsync(null, +1);
                    return true;
            }
        }

        if (modifiers.HasCtrl && modifiers.HasShift && !modifiers.HasAlt)
        {
            switch (key)
            {
                case Key.O:
                    SetSelectedModsEnabled(true);
                    return true;
                case Key.A:
                    _selectedModIds.Clear();
                    _selectedModId = null;
                    Rebuild();
                    return true;
            }
        }

        if (!modifiers.HasCtrl && !modifiers.HasShift && !modifiers.HasAlt)
        {
            if (key == Key.Space)
            {
                ToggleSelectedMods();
                return true;
            }
            if (key == Key.Delete)
            {
                _ = RemoveSelectedOrSingleAsync(null, false);
                return true;
            }
        }

        return false;
    }

    private void SelectAllVisible()
    {
        _selectedModIds = new HashSet<string>(_visibleRows.Select(r => r.Mod.Id), StringComparer.OrdinalIgnoreCase);
        _selectedModId = _visibleRows.FirstOrDefault()?.Mod.Id;
        _statusText = $"Selected all {_selectedModIds.Count} visible mods.";
        Rebuild();
    }

    private void InvertSelection()
    {
        var next = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in _visibleRows)
        {
            if (!_selectedModIds.Contains(r.Mod.Id))
                next.Add(r.Mod.Id);
        }
        _selectedModIds = next;
        _selectedModId = next.FirstOrDefault();
        _statusText = $"Inverted selection ({_selectedModIds.Count} selected).";
        Rebuild();
    }

    private void ToggleSelectedMods()
    {
        var targets = ResolveTargetMods(null);
        if (targets.Count == 0)
            return;

        bool anyPlugins = false;
        foreach (var m in targets)
        {
            m.Enabled = !m.Enabled;
            if (m.Plugins.Count > 0)
                anyPlugins = true;
        }
        _statusText = targets.Count == 1
            ? $"{(targets[0].Enabled ? "Enabled" : "Disabled")} '{targets[0].Name}'."
            : $"Toggled {targets.Count} selected mods.";
        Rebuild();
        _ = Props.Controller.ScheduleFastToggleSaveAsync(refreshPlugins: anyPlugins);
    }

    private void SetSelectedModsEnabled(bool enabled)
    {
        var targets = ResolveTargetMods(null);
        if (targets.Count == 0)
            return;

        bool anyPlugins = false;
        foreach (var m in targets)
        {
            m.Enabled = enabled;
            if (m.Plugins.Count > 0)
                anyPlugins = true;
        }
        _statusText = $"{(enabled ? "Enabled" : "Disabled")} {targets.Count} mod(s).";
        Rebuild();
        _ = Props.Controller.ScheduleFastToggleSaveAsync(refreshPlugins: anyPlugins);
    }

    private async Task ToggleShowCategoriesAsync(bool show)
    {
        var s = Props.Controller.State.Settings;
        s.ShowModCategories = show;
        s.HiddenModColumns.RemoveAll(c => c.Equals("cat", StringComparison.OrdinalIgnoreCase));
        if (!show)
            s.HiddenModColumns.Add("cat");
        _statusText = show ? "Showing Category column." : "Category column hidden.";
        Rebuild();
        await Props.Controller.SaveOnlyAsync();
    }

    private IReadOnlyList<MenuItem> BuildContextMenuItems(ModEntry mod)
    {
        var ui = Props;
        var ctrl = ui.Controller;
        var targets = ResolveTargetMods(mod);
        bool multi = targets.Count > 1;
        string suffix = multi ? $" ({targets.Count})" : "";

        var catChildren = ctrl.State.Settings.Categories
            .OrderBy(c => c.SortOrder)
            .Select(cat => new MenuItem
            {
                Id = $"cat:{cat.Name}",
                Label = cat.Name,
                Checked = !multi && mod.Category.Equals(cat.Name, StringComparison.OrdinalIgnoreCase),
                Leading = new Container
                {
                    DefaultStyle = new Style
                    {
                        Width = 10,
                        Height = 10,
                        BorderRadius = GooThemeService.Current.Radius(5),
                        BackgroundColor = GooThemeService.ParseHex(cat.ColorHex, GooThemeService.Current.Accent)
                    }
                },
                OnClick = (Action)(() => _ = SetCategoryBatchAsync(targets, cat.Name, cat.ColorHex))
            })
            .ToList();

        var items = new List<MenuItem>();
        if (multi)
        {
            items.Add(new MenuItem { Id = "enable-all", Label = $"Enable Selected Mods{suffix}", Shortcut = "Ctrl+Shift+O", OnClick = (Action)(() => SetSelectedModsEnabled(true)) });
            items.Add(new MenuItem { Id = "disable-all", Label = $"Disable Selected Mods{suffix}", Shortcut = "Ctrl+O", OnClick = (Action)(() => SetSelectedModsEnabled(false)) });
            items.Add(new MenuItem { Id = "toggle-all", Label = $"Toggle Selected Mods{suffix}", Shortcut = "Space", OnClick = (Action)ToggleSelectedMods });
        }
        else
        {
            items.Add(new MenuItem { Id = "toggle", Label = mod.Enabled ? "Disable Mod" : "Enable Mod", Shortcut = "Space", OnClick = (Action)(() => ToggleModFast(mod, !mod.Enabled)) });
        }

        items.Add(new() { Id = "cat-menu", Label = $"Set Category / Color{suffix}", Children = catChildren });
        items.Add(new("details", "View Details", (Action)(() => { _detailsModId = mod.Id; _contextMenuOpen = false; Rebuild(); })));
        items.Add(new("edit-meta", "Edit Name & Notes...", (Action)(() => { ui.EditingModDetails = mod; ui.NotifyChanged(); })));
        items.Add(new("inspect", "Inspect Overrides in Graph", (Action)(() => ui.InspectModInGraph(mod.Name))));
        items.Add(MenuItem.Divider("div1"));
        items.Add(new MenuItem { Id = "up", Label = $"Move Priority Up{suffix}", Shortcut = "Ctrl+Up", OnClick = (Action)(() => _ = MoveBatchOrSingleAsync(mod, -1)) });
        items.Add(new MenuItem { Id = "down", Label = $"Move Priority Down{suffix}", Shortcut = "Ctrl+Down", OnClick = (Action)(() => _ = MoveBatchOrSingleAsync(mod, +1)) });
        items.Add(new("top", $"Move to Top (Priority 0){suffix}", (Action)(() => _ = Props.Controller.MoveModsToEdgeAsync(targets, toTop: true))));
        items.Add(new("bottom", $"Move to Bottom (Wins All){suffix}", (Action)(() => _ = Props.Controller.MoveModsToEdgeAsync(targets, toTop: false))));
        items.Add(new("reinstall", "Reinstall Mod...", (Action)(() => _ = ReinstallModAsync(mod))));
        items.Add(new("folder", "Open Mod Folder", (Action)(() => OpenFolder(mod))));
        if (mod.NexusModId is > 0)
        {
            items.Add(new("nexus-web", $"Open on Nexus Mods (#{mod.NexusModId})", (Action)(() => OpenNexusPage(mod.NexusModId.Value))));
        }
        items.Add(MenuItem.Divider("div2"));
        items.Add(new MenuItem { Id = "remove", Label = $"Remove from List{suffix}", Shortcut = "Del", OnClick = (Action)(() => _ = RemoveSelectedOrSingleAsync(mod, false)) });
        items.Add(new("delete", $"Uninstall & Delete Files{suffix}", (Action)(() => _ = RemoveSelectedOrSingleAsync(mod, true))));
        return items;
    }

    private async Task MoveBatchOrSingleAsync(ModEntry? fallbackMod, int delta)
    {
        var targets = ResolveTargetMods(fallbackMod);
        if (targets.Count == 1)
            await Props.Controller.MoveModPriorityAsync(targets[0], delta);
        else if (targets.Count > 1)
            await Props.Controller.MoveModsBatchAsync(targets, delta);
    }

    private void OpenNexusPage(long nexusModId)
    {
        var url = $"https://www.nexusmods.com/{Props.Controller.State.Settings.GameDomain}/mods/{nexusModId}";
        Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
    }

    private async Task SetCategoryBatchAsync(List<ModEntry> targets, string categoryName, string? colorHex)
    {
        foreach (var m in targets)
        {
            m.Category = categoryName;
            m.ColorHex = colorHex;
        }
        _statusText = $"Assigned category '{categoryName}' to {targets.Count} mod(s).";
        Rebuild();
        await Props.Controller.SaveOnlyAsync();
    }

    private async Task RemoveSelectedOrSingleAsync(ModEntry? fallbackMod, bool deleteFiles)
    {
        var targets = ResolveTargetMods(fallbackMod);
        if (targets.Count == 0)
            return;

        if (targets.Count == 1)
        {
            await RemoveModAsync(targets[0], deleteFiles);
            return;
        }

        string prompt = deleteFiles
            ? $"Delete {targets.Count} selected mods AND remove their files from disk?"
            : $"Remove {targets.Count} selected mods from Skylight's mod list? (Mod files on disk remain untouched.)";
        if (!await Props.ShowConfirmAsync(deleteFiles ? "Uninstall & Delete" : "Remove Mods", prompt, deleteFiles ? "Delete All" : "Remove All", Tone.Danger))
            return;

        foreach (var m in targets)
            await Props.Controller.RemoveModAsync(m, deleteFiles);

        _selectedModIds.Clear();
        _selectedModId = null;
        _statusText = $"Removed {targets.Count} mods.";
        Rebuild();
    }

    private void ToggleModFast(ModEntry mod, bool enabled)
    {
        mod.Enabled = enabled;
        _statusText = $"{(enabled ? "Enabled" : "Disabled")} '{mod.Name}'.";
        Rebuild();
        _ = Props.Controller.ScheduleFastToggleSaveAsync(refreshPlugins: mod.Plugins.Count > 0);
    }

    private async Task SaveColumnWidthsAsync(IReadOnlyDictionary<string, double> widths)
    {
        _columnWidths = new Dictionary<string, double>(widths, StringComparer.Ordinal);
        Props.Controller.State.Settings.ModColumnWidths = new Dictionary<string, double>(_columnWidths, StringComparer.Ordinal);
        await Props.Controller.SaveOnlyAsync();
    }

    private async Task MoveModAsync(ModEntry? mod, int delta)
    {
        if (mod != null)
            await Props.Controller.MoveModPriorityAsync(mod, delta);
    }

    private void OpenFolder(ModEntry? mod)
    {
        if (mod != null && Directory.Exists(mod.SourcePath))
            Process.Start(new ProcessStartInfo { FileName = mod.SourcePath, UseShellExecute = true });
    }

    private async Task GroupByColorAsync()
    {
        await Props.Controller.GroupPrioritiesByCategoryAsync();
        _statusText = "Grouped mod priorities by category & color.";
        Rebuild();
    }

    private async Task InstallArchiveAsync()
    {
        var path = await Props.PickOpenFileAsync(
            "Select Skyrim Mod Archive",
            Props.Controller.State.Settings.DownloadsPath,
            new FileDialogFilter("Archives (*.zip, *.7z, *.rar)", "*.zip;*.7z;*.rar"));
        if (string.IsNullOrWhiteSpace(path))
            return;

        try
        {
            var mod = await Props.Controller.InstallArchiveInteractiveAsync(
                path,
                Props.PromptFomodAsync);
            _statusText = mod != null ? $"Installed '{mod.Name}' ({mod.FileCount} files)." : "FOMOD installation cancelled.";
            Props.ShowToast(mod != null ? "Mod installed" : "Cancelled", _statusText, mod != null ? Tone.Success : Tone.Neutral);
        }
        catch (Exception ex)
        {
            await Props.ShowInfoAsync("Install Failed", ex.Message, Tone.Danger);
        }
        Rebuild();
    }

    private async Task ReinstallModAsync(ModEntry mod)
    {
        string? archivePath = null;
        if (!string.IsNullOrWhiteSpace(mod.ArchiveFileName))
        {
            var candidate = Path.Combine(Props.Controller.State.Settings.DownloadsPath, mod.ArchiveFileName);
            if (File.Exists(candidate))
                archivePath = candidate;
        }

        if (archivePath == null)
        {
            archivePath = await Props.PickOpenFileAsync(
                $"Locate archive to reinstall '{mod.Name}'",
                Props.Controller.State.Settings.DownloadsPath,
                new FileDialogFilter("Archives (*.zip, *.7z, *.rar)", "*.zip;*.7z;*.rar"));
        }

        if (string.IsNullOrWhiteSpace(archivePath))
            return;

        try
        {
            var updated = await Props.Controller.ReinstallModInteractiveAsync(
                mod,
                archivePath,
                Props.PromptFomodAsync);
            _statusText = updated ? $"Reinstalled '{mod.Name}'." : "Reinstall cancelled.";
        }
        catch (Exception ex)
        {
            await Props.ShowInfoAsync("Reinstall Failed", ex.Message, Tone.Danger);
        }
        Rebuild();
    }

    private async Task RemoveModAsync(ModEntry? mod, bool deleteFiles)
    {
        if (mod == null)
            return;

        string prompt = deleteFiles
            ? $"Delete '{mod.Name}' AND remove its files from disk?\n\n{mod.SourcePath}"
            : $"Remove '{mod.Name}' from Skylight's mod list? (Mod files on disk remain untouched.)";
        if (!await Props.ShowConfirmAsync(deleteFiles ? "Uninstall & Delete" : "Remove Mod", prompt, deleteFiles ? "Delete" : "Remove", Tone.Danger))
            return;

        await Props.Controller.RemoveModAsync(mod, deleteFiles);
        if (_selectedModId == mod.Id)
            _selectedModId = null;
        _statusText = $"Removed '{mod.Name}'.";
        Rebuild();
    }

    private async Task AddFolderAsync()
    {
        var folder = await Props.PickFolderAsync("Select Extracted Mod Folder", Props.Controller.State.Settings.StagingPath);
        if (string.IsNullOrWhiteSpace(folder))
            return;

        var mod = await Props.Controller.AddExistingModFolderAsync(folder);
        _statusText = $"Added folder '{mod.Name}'.";
        Rebuild();
    }

    private async Task DeployAsync()
    {
        if (_busy)
            return;
        _busy = true;
        _statusText = "Deploying mods to Skyrim Data...";
        Rebuild();

        try
        {
            var progress = new Progress<DeploymentProgress>(pr =>
            {
                Props.MainWindow.Post(() =>
                {
                    _statusText = pr.TotalFiles > 0 ? $"{pr.Stage}: {pr.ProcessedFiles}/{pr.TotalFiles} ({pr.CurrentFile})" : $"{pr.Stage}...";
                    Rebuild();
                });
            });

            var result = await Props.Controller.DeployAsync(progress);
            _statusText = $"Deployed in {result.ElapsedMilliseconds} ms: {result.DeployedFiles} updated, {result.PurgedPreviousFiles} removed, {result.UnchangedFiles} unchanged | {result.PluginsWritten} plugins.";
            Props.ShowToast("Deployment complete", $"{result.DeployedFiles} updated • {result.ElapsedMilliseconds} ms", Tone.Success);
        }
        catch (Exception ex)
        {
            _statusText = $"Deployment failed: {ex.Message}";
            await Props.ShowInfoAsync("Deployment Failed", ex.Message, Tone.Danger);
        }
        finally
        {
            _busy = false;
            Rebuild();
        }
    }

    private async Task PurgeAsync()
    {
        if (_busy)
            return;
        _busy = true;
        _statusText = "Purging deployed files...";
        Rebuild();

        try
        {
            int removed = await Props.Controller.PurgeAsync();
            _statusText = $"Purged {removed} deployed files from Skyrim Data.";
            Props.ShowToast("Purge complete", $"Removed {removed} files.", Tone.Info);
        }
        catch (Exception ex)
        {
            _statusText = $"Purge failed: {ex.Message}";
            await Props.ShowInfoAsync("Purge Failed", ex.Message, Tone.Danger);
        }
        finally
        {
            _busy = false;
            Rebuild();
        }
    }
}
