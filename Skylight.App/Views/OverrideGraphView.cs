using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Goo;
using Goo.Widgets;
using Skylight.App.Services;
using Skylight.Core.Models;

namespace Skylight.App.Views;

public sealed record ConflictMatrixRow(string RelativePath, string WinnerModName, string LosersDisplay, FileConflict Conflict);

public sealed record InspectorEntry(string Id, string Title, string Detail);

public sealed class OverrideGraphView : PageCell
{
    private const double NodeWidth = 215;
    private const double NodeHeight = 82;

    private string _mode = "graph";
    private string _filter = string.Empty;
    private bool _conflictsOnly = true;
    private double _zoom = 1.0;
    private Point _pan = new(24, 24);
    private double _splitRatio = 0.68;

    private readonly Dictionary<string, Point> _nodePositions = new(StringComparer.OrdinalIgnoreCase);
    private string? _selectedModId;
    private OverrideEdge? _selectedEdge;

    private string? _draggingModId;
    private bool _isPanning;
    private Point _pointerOrigin;
    private Point _dragStartPos;

    protected override Blob Build()
    {
        var ui = Props;
        if (!string.IsNullOrWhiteSpace(ui.GraphFocusModName))
        {
            var focus = ui.GraphFocusModName!;
            ui.GraphFocusModName = null;
            _conflictsOnly = false;
            _filter = focus;
            var hit = ui.Controller.Graph.Nodes.FirstOrDefault(n => n.ModName.Equals(focus, StringComparison.OrdinalIgnoreCase));
            if (hit != null)
            {
                _selectedModId = hit.ModId;
                _selectedEdge = null;
            }
        }

        var p = GooThemeService.Current;
        var graph = ui.Controller.Graph;

        var visibleNodes = graph.Nodes
            .Where(n => n.Enabled)
            .Where(n => !_conflictsOnly || n.WinsAgainstCount > 0 || n.LosesToCount > 0)
            .Where(n => string.IsNullOrWhiteSpace(_filter) || n.ModName.Contains(_filter, StringComparison.OrdinalIgnoreCase))
            .OrderBy(n => n.Priority)
            .ToList();

        EnsureNodePositions(visibleNodes);
        var visibleIds = visibleNodes.Select(n => n.ModId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var visibleEdges = graph.Edges
            .Where(e => visibleIds.Contains(e.WinnerModId) && visibleIds.Contains(e.LoserModId))
            .ToList();

        Blob leftPane = _mode == "matrix"
            ? BuildMatrix(graph, p)
            : BuildInteractiveCanvas(visibleNodes, visibleEdges, p);

        Blob inspectorPane = BuildInspector(graph, p);

        return new Column
        {
            Width = Length.Percent(100),
            Height = Length.Percent(100),
            Padding = new Edges(16, 16, 12, 16),
            Gap = 10,
            Children =
            [
                SkylightUi.PageHeader(
                    p,
                    "Override Graph",
                    "See which mods win file conflicts. Click any node or arrow to inspect files and adjust priority.",
                    $"{graph.Conflicts.Count} conflicts",
                    new ToggleGroup
                    {
                        Variant = ToggleGroupVariant.Segmented,
                        Density = Density.Compact,
                        SelectedId = _mode,
                        Items = [new("graph", "Node Graph"), new("matrix", "Conflict Matrix")],
                        OnSelect = (Action<string>)(id => { _mode = id; Rebuild(); })
                    }),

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
                                        AccessibilityName = "Filter mods or files",
                                        Value = _filter,
                                        Placeholder = "Filter mod or file path...",
                                        Clearable = true,
                                        Density = Density.Compact,
                                        Style = new Style { Width = 210 },
                                        OnChange = (Action<string>)(v => { _filter = v; Rebuild(); })
                                    },
                                    "Filter graph nodes or conflict matrix rows by mod name or file path"),
                                SkylightUi.Tip(
                                    new Checkbox
                                    {
                                        Value = _conflictsOnly,
                                        Label = "Conflicting only",
                                        Density = Density.Compact,
                                        OnChange = (Action<bool>)(v => { _conflictsOnly = v; Rebuild(); })
                                    },
                                    "Show only mods involved in file overrides (uncheck to display clean active mods)"),
                                SkylightUi.Tip(new Badge { Content = "Winner", Tone = Tone.Success }, "Mod wins all overlapping files against lower-priority mods"),
                                SkylightUi.Tip(new Badge { Content = "Mixed", Tone = Tone.Warning }, "Mod wins some files and loses others"),
                                SkylightUi.Tip(new Badge { Content = "Overridden", Tone = Tone.Danger }, "Mod loses all conflicting files to higher-priority mods"),
                                SkylightUi.Spacer(),
                                SkylightUi.Tip(
                                    new ActionButton("+", (Action)(() => { _zoom = Math.Min(2.0, _zoom + 0.15); Rebuild(); }), ButtonVariant.Outline) { Density = Density.Compact },
                                    "Zoom in on the override node canvas"),
                                SkylightUi.Tip(
                                    new ActionButton("-", (Action)(() => { _zoom = Math.Max(0.4, _zoom - 0.15); Rebuild(); }), ButtonVariant.Outline) { Density = Density.Compact },
                                    "Zoom out on the override node canvas"),
                                SkylightUi.Tip(
                                    new ActionButton("Reset", (Action)(() => { _zoom = 1.0; _pan = new Point(24, 24); _nodePositions.Clear(); Rebuild(); }), ButtonVariant.Outline) { Density = Density.Compact },
                                    "Reset pan, zoom (100%), and auto-arrange all nodes")
                            ]
                        }
                    ]
                },

                new Container
                {
                    DefaultStyle = new Style { Flex = 1, MinHeight = 200, Width = Length.Percent(100) },
                    Children =
                    [
                        new SplitPane
                        {
                            First = leftPane,
                            Second = inspectorPane,
                            Value = _splitRatio,
                            MinimumFirst = 260,
                            MinimumSecond = 210,
                            OnChange = (Action<double>)(r => { _splitRatio = r; Rebuild(); }),
                            Style = new Style { Width = Length.Percent(100), Height = Length.Percent(100) }
                        }
                    ]
                }
            ]
        };
    }

    private void EnsureNodePositions(List<OverrideNode> nodes)
    {
        if (nodes.Count == 0 || !nodes.Any(n => !_nodePositions.ContainsKey(n.ModId)))
            return;

        int maxRows = Math.Max(4, (int)Math.Ceiling(Math.Sqrt(nodes.Count)));
        for (int i = 0; i < nodes.Count; i++)
        {
            if (_nodePositions.ContainsKey(nodes[i].ModId))
                continue;
            int col = i / maxRows;
            int row = i % maxRows;
            _nodePositions[nodes[i].ModId] = new Point(24 + col * 270, 24 + row * 124);
        }
    }

    private Blob BuildInteractiveCanvas(List<OverrideNode> visibleNodes, List<OverrideEdge> visibleEdges, SkylightThemePalette p)
    {
        var canvasChildren = new List<Blob>();

        if (visibleNodes.Count == 0)
        {
            canvasChildren.Add(new Container
            {
                DefaultStyle = new Style { Padding = 30 },
                Children =
                [
                    new Text
                    {
                        Content = Props.Controller.Graph.Nodes.Count == 0
                            ? "No mods loaded yet. Install archives or import from Vortex/JSON to visualize overrides."
                            : "No file overrides among enabled mods (uncheck 'Conflicting only' to view all active mods).",
                        FontSize = 13.5,
                        Color = p.TextSecondary,
                        TextWrap = TextWrap.Wrap
                    }
                ]
            });
        }
        else
        {
            // Render directional Bezier arrows via Vulkan Shape Painter
            canvasChildren.Add(new Shape
            {
                DefaultStyle = new Style
                {
                    Position = PositionType.Absolute,
                    Inset = 0,
                    Width = Length.Percent(100),
                    Height = Length.Percent(100),
                },
                Draw = (Action<Painter, LayoutSize>)((painter, _) =>
                {
                    foreach (var edge in visibleEdges)
                    {
                        if (!_nodePositions.TryGetValue(edge.WinnerModId, out var wPos) ||
                            !_nodePositions.TryGetValue(edge.LoserModId, out var lPos))
                            continue;

                        bool isSel = _selectedEdge != null &&
                                     _selectedEdge.WinnerModId == edge.WinnerModId &&
                                     _selectedEdge.LoserModId == edge.LoserModId;

                        var start = new Point((wPos.X + NodeWidth / 2) * _zoom + _pan.X, (wPos.Y + NodeHeight / 2) * _zoom + _pan.Y);
                        var end = new Point((lPos.X + NodeWidth / 2) * _zoom + _pan.X, (lPos.Y + NodeHeight / 2) * _zoom + _pan.Y);
                        var midX = (start.X + end.X) / 2.0;

                        var strokeCol = isSel ? p.Accent : p.ReadyGreen.WithAlpha(0.75);
                        painter.Stroke = Stroke.Solid(strokeCol, isSel ? 2.8 : Math.Min(3.2, 1.4 + Math.Log2(edge.FileCount + 1) * 0.35));
                        painter.Fill = null;
                        painter.Bezier(start, new Point(midX, start.Y), new Point(midX, end.Y), end);

                        var tip = PointLerp(start, end, 0.56);
                        var beforeTip = PointLerp(start, end, 0.48);
                        painter.Fill = strokeCol;
                        painter.Arrow(beforeTip, tip, 8);
                    }
                })
            });

            // Edge count pill buttons for exact click selection
            foreach (var edge in visibleEdges)
            {
                if (!_nodePositions.TryGetValue(edge.WinnerModId, out var wPos) ||
                    !_nodePositions.TryGetValue(edge.LoserModId, out var lPos))
                    continue;

                bool isSel = _selectedEdge != null &&
                             _selectedEdge.WinnerModId == edge.WinnerModId &&
                             _selectedEdge.LoserModId == edge.LoserModId;
                double cx = ((wPos.X + lPos.X) / 2.0 + NodeWidth / 2.0) * _zoom + _pan.X - 28;
                double cy = ((wPos.Y + lPos.Y) / 2.0 + NodeHeight / 2.0) * _zoom + _pan.Y - 11;

                var capturedEdge = edge;
                canvasChildren.Add(SkylightUi.Press(new Container
                {
                    DefaultStyle = new Style
                    {
                        Position = PositionType.Absolute,
                        Left = cx,
                        Top = cy,
                        BackgroundColor = isSel ? p.Accent : p.Card,
                        BorderColor = isSel ? p.Accent : p.ReadyGreen,
                        BorderWidth = 1,
                        BorderRadius = p.Radius(10),
                        Padding = new Edges(2, 7),
                        Cursor = Cursor.Pointer
                    },
                    OnClick = (Action)(() =>
                    {
                        _selectedEdge = capturedEdge;
                        _selectedModId = null;
                        Rebuild();
                    }),
                    Children =
                    [
                        new Text
                        {
                            Content = $"{edge.FileCount} file{(edge.FileCount == 1 ? "" : "s")}",
                            FontSize = 11,
                            FontWeight = 600,
                            Color = isSel ? p.OnAccent : p.TextPrimary
                        }
                    ]
                }, $"{edge.WinnerModName} overrides {edge.LoserModName}, {SkylightUi.Count(edge.FileCount, "file")}", isSel));
            }

            // Mod Nodes
            foreach (var node in visibleNodes)
            {
                var pos = _nodePositions[node.ModId];
                canvasChildren.Add(BuildNodeCard(node, pos, p));
            }
        }

        return new Container
        {
            DefaultStyle = new Style
            {
                BackgroundColor = p.Console,
                BorderColor = p.Border,
                BorderWidth = 1,
                BorderRadius = p.Radius(8),
                Overflow = Overflow.Hidden,
                Width = Length.Percent(100),
                Height = Length.Percent(100),
                Cursor = _isPanning ? Cursor.Move : Cursor.Default
            },
            OnPointerDown = (Action<PointerEvent>)(pe =>
            {
                if (pe.Button == PointerButton.Primary && _draggingModId == null)
                {
                    _isPanning = true;
                    _pointerOrigin = pe.WindowPosition;
                    _dragStartPos = _pan;
                }
            }),
            OnPointerMove = (Action<PointerEvent>)(pe =>
            {
                if (_draggingModId != null)
                {
                    var dx = (pe.WindowPosition.X - _pointerOrigin.X) / _zoom;
                    var dy = (pe.WindowPosition.Y - _pointerOrigin.Y) / _zoom;
                    _nodePositions[_draggingModId] = new Point(_dragStartPos.X + dx, _dragStartPos.Y + dy);
                    Rebuild();
                }
                else if (_isPanning)
                {
                    var dx = pe.WindowPosition.X - _pointerOrigin.X;
                    var dy = pe.WindowPosition.Y - _pointerOrigin.Y;
                    _pan = new Point(_dragStartPos.X + dx, _dragStartPos.Y + dy);
                    Rebuild();
                }
            }),
            OnPointerUp = (Action<PointerEvent>)(_ =>
            {
                _draggingModId = null;
                _isPanning = false;
            }),
            OnWheel = (Action<WheelEvent>)(we =>
            {
                double delta = we.Delta.Y > 0 ? 0.1 : -0.1;
                _zoom = Math.Clamp(_zoom + delta, 0.4, 2.0);
                Rebuild();
            }),
            Children = canvasChildren
        };
    }

    private Blob BuildNodeCard(OverrideNode node, Point pos, SkylightThemePalette p)
    {
        Color borderCol, bgCol, badgeCol;
        string statusText;

        if (node.WinsAgainstCount > 0 && node.LosesToCount > 0)
        {
            borderCol = p.Warning;
            bgCol = p.IsLight ? Color.Rgb(254, 249, 235) : Color.Rgb(42, 36, 22);
            badgeCol = p.Warning;
            statusText = $"+{node.WinningFileCount} won / −{node.OverriddenFileCount} lost";
        }
        else if (node.WinsAgainstCount > 0)
        {
            borderCol = p.Win;
            bgCol = p.IsLight ? Color.Rgb(240, 253, 244) : Color.Rgb(22, 42, 30);
            badgeCol = p.Win;
            statusText = $"Wins {SkylightUi.Count(node.WinningFileCount, "file")}";
        }
        else if (node.LosesToCount > 0)
        {
            borderCol = p.Loss;
            bgCol = p.IsLight ? Color.Rgb(255, 241, 242) : Color.Rgb(48, 22, 27);
            badgeCol = p.Loss;
            statusText = $"Overridden ({SkylightUi.Count(node.OverriddenFileCount, "file")})";
        }
        else
        {
            borderCol = p.Border;
            bgCol = p.Card;
            badgeCol = p.TextSecondary;
            statusText = $"{SkylightUi.Count(node.TotalFiles, "file")} (clean)";
        }

        bool isSelected = node.ModId.Equals(_selectedModId, StringComparison.OrdinalIgnoreCase);

        return new Container
        {
            DefaultStyle = new Style
            {
                Position = PositionType.Absolute,
                Left = pos.X * _zoom + _pan.X,
                Top = pos.Y * _zoom + _pan.Y,
                Width = NodeWidth * _zoom,
                Height = NodeHeight * _zoom,
                BackgroundColor = bgCol,
                BorderColor = isSelected ? p.Accent : borderCol,
                BorderWidth = isSelected ? 2.5 : 1.5,
                BorderRadius = p.Radius(8),
                Padding = new Edges(8, 10),
                Cursor = Cursor.Pointer
            },
            OnPointerDown = (Action<PointerEvent>)(pe =>
            {
                if (pe.Button == PointerButton.Primary)
                {
                    _draggingModId = node.ModId;
                    _isPanning = false;
                    _pointerOrigin = pe.WindowPosition;
                    _dragStartPos = pos;
                    _selectedModId = node.ModId;
                    _selectedEdge = null;
                    Rebuild();
                }
            }),
            Children =
            [
                new Column
                {
                    Gap = 4,
                    Children =
                    [
                        new Row
                        {
                            Gap = 6,
                            AlignItems = AlignItems.Center,
                            Children =
                            [
                                new Container
                                {
                                    DefaultStyle = new Style
                                    {
                                        BackgroundColor = p.TextPrimary.WithAlpha(0.14),
                                        BorderRadius = p.Radius(4),
                                        Padding = new Edges(1, 5)
                                    },
                                    Children = [new Text { Content = $"P{node.Priority}", FontSize = 11, FontWeight = 700, Color = p.TextPrimary }]
                                },
                                new Text { Content = node.ModName, FontSize = 12, FontWeight = 600, Color = p.TextPrimary, Flex = 1, MinWidth = 0, TextWrap = TextWrap.NoWrap, TextMaxLines = 1, TextTrimming = TextTrimming.Ellipsis }
                            ]
                        },
                        new Text { Content = statusText, FontSize = 11.5, FontWeight = 500, Color = badgeCol, TextTrimming = TextTrimming.Ellipsis },
                        new Text { Content = $"{node.TotalFiles} files • {node.Category}", FontSize = 11, Color = p.TextSecondary, TextTrimming = TextTrimming.Ellipsis }
                    ]
                }
            ]
        };
    }

    private Blob BuildMatrix(OverrideGraph graph, SkylightThemePalette p)
    {
        var rows = graph.Conflicts
            .Where(c => string.IsNullOrWhiteSpace(_filter) ||
                        c.RelativePath.Contains(_filter, StringComparison.OrdinalIgnoreCase) ||
                        c.WinnerModName.Contains(_filter, StringComparison.OrdinalIgnoreCase) ||
                        c.LoserModNames.Any(l => l.Contains(_filter, StringComparison.OrdinalIgnoreCase)))
            .Select(c => new ConflictMatrixRow(c.RelativePath, c.WinnerModName, string.Join(", ", c.LoserModNames), c))
            .ToList();

        return new DataGrid<ConflictMatrixRow>
        {
            Rows = rows,
            RowKey = r => r.RelativePath,
            SelectionMode = SelectionMode.Single,
            FitColumnsToViewport = true,
            Density = Density.Compact,
            RowHeight = 34,
            Style = new Style { Width = Length.Percent(100), Height = Length.Percent(100) },
            Columns =
            [
                new DataGridColumn<ConflictMatrixRow> { Id = "path", Header = "Relative Data Path", Flex = 2.0, Value = r => r.RelativePath },
                new DataGridColumn<ConflictMatrixRow> { Id = "win", Header = "Winning Mod", Flex = 1.0, Value = r => r.WinnerModName },
                new DataGridColumn<ConflictMatrixRow> { Id = "lose", Header = "Overridden Mods", Flex = 1.4, Value = r => r.LosersDisplay }
            ],
            OnSelect = (Action<string?>)(relPath =>
            {
                var hit = rows.FirstOrDefault(r => r.RelativePath == relPath);
                if (hit != null)
                {
                    _selectedModId = hit.Conflict.WinnerModId;
                    _selectedEdge = null;
                    Rebuild();
                }
            })
        };
    }

    private Blob BuildInspector(OverrideGraph graph, SkylightThemePalette p)
    {
        string title = "Override Inspector";
        string subtitle = "Click a mod node or override arrow to inspect conflicting files.";
        bool showActions = false;
        var items = new List<ListViewItem>();

        if (_selectedEdge != null)
        {
            title = $"{_selectedEdge.WinnerModName} → {_selectedEdge.LoserModName}";
            subtitle = $"{SkylightUi.Count(_selectedEdge.FileCount, "overridden file")}. Winner has higher load priority.";
            items = _selectedEdge.ConflictingFiles.Select((f, i) => new ListViewItem
            {
                Id = $"e-{i}",
                Label = f,
                Caption = $"Winner: {_selectedEdge.WinnerModName}"
            }).ToList();
        }
        else if (_selectedModId != null)
        {
            var node = graph.Nodes.FirstOrDefault(n => n.ModId == _selectedModId);
            if (node != null)
            {
                showActions = true;
                title = $"{node.ModName} (P{node.Priority})";
                subtitle = $"Wins {SkylightUi.Count(node.WinningFileCount, "file")} against {SkylightUi.Count(node.WinsAgainstCount, "mod")}; loses {SkylightUi.Count(node.OverriddenFileCount, "file")} to {SkylightUi.Count(node.LosesToCount, "mod")}.";
                items = graph.Conflicts
                    .Where(c => c.WinnerModId == node.ModId || c.LoserModIds.Contains(node.ModId))
                    .Take(400)
                    .Select((c, i) => new ListViewItem
                    {
                        Id = $"n-{i}",
                        Label = c.RelativePath,
                        Caption = c.WinnerModId == node.ModId
                            ? $"WINS over: {string.Join(", ", c.LoserModNames)}"
                            : $"OVERRIDDEN by: {c.WinnerModName}"
                    })
                    .ToList();
            }
        }

        var contentChildren = new List<Blob>
        {
            new Text { Content = title, FontSize = 15, FontWeight = 600, Color = p.TextPrimary, TextWrap = TextWrap.Wrap },
            new Text { Content = subtitle, FontSize = 12, Color = p.TextSecondary, TextWrap = TextWrap.Wrap }
        };

        if (_selectedEdge != null)
        {
            var edge = _selectedEdge;
            contentChildren.Add(new Row
            {
                Gap = 6,
                FlexWrap = FlexWrap.Wrap,
                Children =
                [
                    SkylightUi.Tip(
                        new ActionButton($"Let {edge.LoserModName} Win", (Action)(() => _ = SwapEdgeWinnerAsync(edge)), ButtonVariant.Primary) { Density = Density.Compact },
                        $"Move '{edge.LoserModName}' right below '{edge.WinnerModName}' in priority so it wins these conflicting files"),
                    SkylightUi.Tip(
                        new ActionButton("Inspect Winner", (Action)(() => { _selectedModId = edge.WinnerModId; _selectedEdge = null; Rebuild(); }), ButtonVariant.Outline) { Density = Density.Compact },
                        $"Focus '{edge.WinnerModName}' in Override Inspector"),
                    SkylightUi.Tip(
                        new ActionButton("Inspect Loser", (Action)(() => { _selectedModId = edge.LoserModId; _selectedEdge = null; Rebuild(); }), ButtonVariant.Outline) { Density = Density.Compact },
                        $"Focus '{edge.LoserModName}' in Override Inspector")
                ]
            });
        }

        if (showActions)
        {
            var selNode = graph.Nodes.FirstOrDefault(n => n.ModId == _selectedModId);
            contentChildren.Add(new Row
            {
                Gap = 6,
                FlexWrap = FlexWrap.Wrap,
                Children =
                [
                    SkylightUi.Tip(
                        new ActionButton("Raise Priority", (Action)(() => _ = AdjustPriorityAsync(+1)), ButtonVariant.Outline) { Density = Density.Compact },
                        "Increase numeric priority (+1) so this mod overrides more conflicting files"),
                    SkylightUi.Tip(
                        new ActionButton("Lower Priority", (Action)(() => _ = AdjustPriorityAsync(-1)), ButtonVariant.Outline) { Density = Density.Compact },
                        "Decrease numeric priority (-1) so later mods override this mod's files"),
                    SkylightUi.Tip(
                        new ActionButton("Win All", (Action)(() => _ = MoveNodeToBottomAsync()), ButtonVariant.Outline) { Density = Density.Compact },
                        "Move this mod to the bottom (highest priority) so it wins every file conflict"),
                    SkylightUi.Tip(
                        new ActionButton(selNode?.Enabled == true ? "Disable" : "Enable", (Action)(() => _ = ToggleSelectedNodeAsync()), ButtonVariant.Outline) { Density = Density.Compact },
                        "Toggle whether this mod is active in the current profile")
                ]
            });
        }

        if (items.Count > 0)
        {
            contentChildren.Add(new Container
            {
                DefaultStyle = new Style { Flex = 1, MinHeight = 120, Width = Length.Percent(100) },
                Children =
                [
                    new ListView
                    {
                        Items = items,
                        SelectionMode = SelectionMode.None,
                        Density = Density.Compact,
                        Style = SkylightUi.FramelessList()
                    }
                ]
            });
        }

        return new Container
        {
            DefaultStyle = GooThemeService.CardStyle(p),
            Width = Length.Percent(100),
            Height = Length.Percent(100),
            Children = [new Column { Gap = 8, Width = Length.Percent(100), Height = Length.Percent(100), Children = contentChildren }]
        };
    }

    private async Task SwapEdgeWinnerAsync(OverrideEdge edge)
    {
        await Props.Controller.LetModWinOverAsync(edge.LoserModId, edge.WinnerModId);
        _selectedModId = edge.LoserModId;
        _selectedEdge = null;
        Props.ShowToast("Conflict winner swapped", $"'{edge.LoserModName}' now overrides '{edge.WinnerModName}'.", Tone.Success);
        Rebuild();
    }

    private async Task MoveNodeToBottomAsync()
    {
        if (_selectedModId == null)
            return;
        var mod = Props.Controller.State.Mods.FirstOrDefault(m => m.Id == _selectedModId);
        if (mod != null)
            await Props.Controller.MoveModsToEdgeAsync(new[] { mod }, toTop: false);
    }

    private async Task ToggleSelectedNodeAsync()
    {
        if (_selectedModId == null)
            return;
        var mod = Props.Controller.State.Mods.FirstOrDefault(m => m.Id == _selectedModId);
        if (mod != null)
        {
            mod.Enabled = !mod.Enabled;
            Rebuild();
            await Props.Controller.ScheduleFastToggleSaveAsync(refreshPlugins: mod.Plugins.Count > 0);
        }
    }

    private async Task AdjustPriorityAsync(int delta)
    {
        if (_selectedModId == null)
            return;
        var mod = Props.Controller.State.Mods.FirstOrDefault(m => m.Id == _selectedModId);
        if (mod != null)
            await Props.Controller.MoveModPriorityAsync(mod, delta);
    }

    private static Point PointLerp(Point a, Point b, double t) =>
        new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);
}
