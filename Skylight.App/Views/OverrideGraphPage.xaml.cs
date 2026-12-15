using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Skylight.App.Services;
using Skylight.Core.Models;

namespace Skylight.App.Views;

public sealed class MatrixRowViewModel
{
    public FileConflict Conflict { get; }
    public string RelativePath => Conflict.RelativePath;
    public string WinnerModName => Conflict.WinnerModName;
    public string LosersDisplay => string.Join(", ", Conflict.LoserModNames);

    public MatrixRowViewModel(FileConflict conflict) => Conflict = conflict;
}

public sealed class InspectorFileItem
{
    public string Title { get; set; } = string.Empty;
    public string Detail { get; set; } = string.Empty;
}

public partial class OverrideGraphPage : UserControl
{
    private const double NodeWidth = 215;
    private const double NodeHeight = 82;

    private readonly AppController _controller;
    private readonly Dictionary<string, Point> _nodePositions = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Border> _nodeVisuals = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<EdgeVisual> _edgeVisuals = new();

    private string? _selectedModId;
    private OverrideEdge? _selectedEdge;

    private bool _isPanning;
    private Point _panStart;
    private double _panOriginX;
    private double _panOriginY;

    private string? _draggingModId;
    private Point _dragMouseStart;
    private Point _dragNodeOrigin;

    private sealed class EdgeVisual
    {
        public required OverrideEdge Edge { get; init; }
        public required Path CurvePath { get; init; }
        public required Polygon ArrowHead { get; init; }
        public required Border Badge { get; init; }
    }

    public OverrideGraphPage(AppController controller)
    {
        _controller = controller;
        InitializeComponent();
        _controller.StateChanged += RefreshView;
        ThemeManager.ThemeChanged += _ => Dispatcher.InvokeAsync(() => RenderGraph(preservePositions: true));
        RefreshView();
    }

    private void OnPageSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (ColInspector != null)
            ColInspector.Width = new GridLength(e.NewSize.Width < 740 ? 225 : 300);
    }

    public void FocusOnMod(string modName)
    {
        ChkConflictsOnly.IsChecked = false;
        TxtFilter.Text = modName;
        var node = _controller.Graph.Nodes.FirstOrDefault(n => n.ModName.Equals(modName, StringComparison.OrdinalIgnoreCase));
        if (node != null)
            SelectNode(node);
    }

    public void RefreshView()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(RefreshView);
            return;
        }

        RefreshMatrix();
        RenderGraph(preservePositions: true);
    }

    private void OnViewModeChanged(object sender, RoutedEventArgs e)
    {
        if (GraphViewport == null || GridMatrix == null)
            return;

        bool isGraph = RadGraphMode.IsChecked == true;
        GraphViewport.Visibility = isGraph ? Visibility.Visible : Visibility.Collapsed;
        GridMatrix.Visibility = isGraph ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnFilterChanged(object sender, TextChangedEventArgs e)
    {
        RefreshMatrix();
        RenderGraph(preservePositions: true);
    }

    private void OnFilterToggled(object sender, RoutedEventArgs e)
    {
        RenderGraph(preservePositions: true);
    }

    private void OnResetLayoutClick(object sender, RoutedEventArgs e)
    {
        _nodePositions.Clear();
        CanvasScale.ScaleX = 1;
        CanvasScale.ScaleY = 1;
        CanvasTranslate.X = 0;
        CanvasTranslate.Y = 0;
        RenderGraph(preservePositions: false);
    }

    private void OnZoomInClick(object sender, RoutedEventArgs e) => ApplyZoom(1.15);
    private void OnZoomOutClick(object sender, RoutedEventArgs e) => ApplyZoom(1.0 / 1.15);

    private void ApplyZoom(double factor)
    {
        var next = Math.Clamp(CanvasScale.ScaleX * factor, 0.35, 2.2);
        CanvasScale.ScaleX = next;
        CanvasScale.ScaleY = next;
    }

    private void RefreshMatrix()
    {
        var filter = TxtFilter.Text.Trim();
        var rows = _controller.Graph.Conflicts
            .Where(c => string.IsNullOrWhiteSpace(filter) ||
                        c.RelativePath.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                        c.WinnerModName.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                        c.LoserModNames.Any(l => l.Contains(filter, StringComparison.OrdinalIgnoreCase)))
            .Select(c => new MatrixRowViewModel(c))
            .ToList();

        GridMatrix.ItemsSource = rows;
    }

    private void RenderGraph(bool preservePositions)
    {
        if (GraphCanvas == null)
            return;

        GraphCanvas.Children.Clear();
        _nodeVisuals.Clear();
        _edgeVisuals.Clear();

        var graph = _controller.Graph;
        var filter = TxtFilter.Text.Trim();
        bool conflictsOnly = ChkConflictsOnly.IsChecked == true;

        var visibleNodes = graph.Nodes
            .Where(n => n.Enabled)
            .Where(n => !conflictsOnly || n.WinsAgainstCount > 0 || n.LosesToCount > 0)
            .Where(n => string.IsNullOrWhiteSpace(filter) || n.ModName.Contains(filter, StringComparison.OrdinalIgnoreCase))
            .OrderBy(n => n.Priority)
            .ToList();

        if (visibleNodes.Count == 0)
        {
            var emptyText = new TextBlock
            {
                Text = graph.Nodes.Count == 0
                    ? "No mods loaded yet. Install archives or import from Vortex/JSON to visualize overrides."
                    : "No file overrides detected among enabled mods (uncheck 'Conflicting mods only' to see all active mods).",
                Foreground = new SolidColorBrush(ThemeManager.CurrentTheme.IsLight
                    ? Color.FromRgb(71, 85, 105)
                    : Color.FromRgb(180, 185, 195)),
                FontSize = 14
            };
            Canvas.SetLeft(emptyText, 40);
            Canvas.SetTop(emptyText, 40);
            GraphCanvas.Children.Add(emptyText);
            return;
        }

        var visibleIds = visibleNodes.Select(n => n.ModId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var visibleEdges = graph.Edges
            .Where(e => visibleIds.Contains(e.WinnerModId) && visibleIds.Contains(e.LoserModId))
            .ToList();

        // Compute layered positions: Losers toward left, Winners toward right (by Priority rank)
        if (!preservePositions || visibleNodes.Any(n => !_nodePositions.ContainsKey(n.ModId)))
        {
            int maxRowsPerCol = Math.Max(4, (int)Math.Ceiling(Math.Sqrt(visibleNodes.Count)));
            for (int i = 0; i < visibleNodes.Count; i++)
            {
                var node = visibleNodes[i];
                if (preservePositions && _nodePositions.ContainsKey(node.ModId))
                    continue;

                int col = i / maxRowsPerCol;
                int row = i % maxRowsPerCol;
                double x = 50 + col * 310;
                double y = 50 + row * 125;
                _nodePositions[node.ModId] = new Point(x, y);
            }
        }

        // Draw edges first (behind nodes)
        foreach (var edge in visibleEdges)
        {
            var ev = CreateEdgeVisual(edge);
            _edgeVisuals.Add(ev);
            GraphCanvas.Children.Add(ev.CurvePath);
            GraphCanvas.Children.Add(ev.ArrowHead);
            GraphCanvas.Children.Add(ev.Badge);
        }

        // Draw nodes
        foreach (var node in visibleNodes)
        {
            var card = CreateNodeVisual(node);
            _nodeVisuals[node.ModId] = card;
            var pos = _nodePositions[node.ModId];
            Canvas.SetLeft(card, pos.X);
            Canvas.SetTop(card, pos.Y);
            GraphCanvas.Children.Add(card);
        }

        UpdateAllEdgesGeometry();
    }

    private Border CreateNodeVisual(OverrideNode node)
    {
        bool isLight = ThemeManager.CurrentTheme.IsLight;
        Color borderCol, bgCol, badgeCol;
        Color primaryText = isLight ? Color.FromRgb(15, 23, 42) : Colors.White;
        Color pillBg = isLight ? Color.FromArgb(24, 15, 23, 42) : Color.FromArgb(64, 255, 255, 255);
        string statusText;

        if (node.WinsAgainstCount > 0 && node.LosesToCount > 0)
        {
            borderCol = isLight ? Color.FromRgb(217, 119, 6) : Color.FromRgb(230, 175, 55);
            bgCol = isLight ? Color.FromRgb(254, 249, 235) : Color.FromRgb(42, 36, 22);
            badgeCol = isLight ? Color.FromRgb(180, 83, 9) : Color.FromRgb(255, 224, 102);
            statusText = $"+{node.WinningFileCount} won / -{node.OverriddenFileCount} lost";
        }
        else if (node.WinsAgainstCount > 0)
        {
            borderCol = isLight ? Color.FromRgb(22, 163, 74) : Color.FromRgb(82, 196, 106);
            bgCol = isLight ? Color.FromRgb(240, 253, 244) : Color.FromRgb(22, 42, 30);
            badgeCol = isLight ? Color.FromRgb(21, 128, 61) : Color.FromRgb(140, 233, 154);
            statusText = $"Wins {node.WinningFileCount} files";
        }
        else if (node.LosesToCount > 0)
        {
            borderCol = isLight ? Color.FromRgb(225, 29, 72) : Color.FromRgb(235, 95, 110);
            bgCol = isLight ? Color.FromRgb(255, 241, 242) : Color.FromRgb(48, 22, 27);
            badgeCol = isLight ? Color.FromRgb(190, 18, 60) : Color.FromRgb(255, 168, 178);
            statusText = $"Overridden ({node.OverriddenFileCount} files)";
        }
        else
        {
            borderCol = isLight ? Color.FromRgb(148, 163, 184) : Color.FromRgb(95, 105, 120);
            bgCol = isLight ? Color.FromRgb(255, 255, 255) : Color.FromRgb(32, 35, 42);
            badgeCol = isLight ? Color.FromRgb(71, 85, 105) : Color.FromRgb(180, 190, 205);
            statusText = $"{node.TotalFiles} files (Clean)";
        }

        bool isSelected = node.ModId.Equals(_selectedModId, StringComparison.OrdinalIgnoreCase);

        var border = new Border
        {
            Width = NodeWidth,
            Height = NodeHeight,
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(isSelected ? 2.5 : 1.5),
            BorderBrush = new SolidColorBrush(isSelected ? Colors.DeepSkyBlue : borderCol),
            Background = new SolidColorBrush(bgCol),
            Padding = new Thickness(10, 8, 10, 8),
            Cursor = Cursors.Hand,
            Tag = node
        };

        var stack = new StackPanel();
        var topRow = new DockPanel();
        var prioBadge = new Border
        {
            Background = new SolidColorBrush(pillBg),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(5, 1, 5, 1),
            Margin = new Thickness(0, 0, 6, 0)
        };
        prioBadge.Child = new TextBlock
        {
            Text = $"P{node.Priority}",
            FontSize = 10,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(primaryText)
        };
        DockPanel.SetDock(prioBadge, Dock.Left);
        topRow.Children.Add(prioBadge);

        var title = new TextBlock
        {
            Text = node.ModName,
            FontWeight = FontWeights.SemiBold,
            FontSize = 12.5,
            Foreground = new SolidColorBrush(primaryText),
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        topRow.Children.Add(title);
        stack.Children.Add(topRow);

        stack.Children.Add(new TextBlock
        {
            Text = statusText,
            FontSize = 11.5,
            Margin = new Thickness(0, 6, 0, 0),
            Foreground = new SolidColorBrush(badgeCol)
        });

        stack.Children.Add(new TextBlock
        {
            Text = $"{node.TotalFiles} files • {node.Category}",
            FontSize = 10.5,
            Opacity = 0.72,
            Foreground = new SolidColorBrush(primaryText),
            Margin = new Thickness(0, 2, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis
        });

        border.Child = stack;

        border.MouseLeftButtonDown += (s, e) =>
        {
            e.Handled = true;
            _draggingModId = node.ModId;
            _dragMouseStart = e.GetPosition(GraphCanvas);
            _dragNodeOrigin = _nodePositions[node.ModId];
            border.CaptureMouse();
            SelectNode(node);
        };

        border.MouseMove += (s, e) =>
        {
            if (_draggingModId == node.ModId && e.LeftButton == MouseButtonState.Pressed)
            {
                var current = e.GetPosition(GraphCanvas);
                var dx = current.X - _dragMouseStart.X;
                var dy = current.Y - _dragMouseStart.Y;
                var nextPos = new Point(Math.Max(10, _dragNodeOrigin.X + dx), Math.Max(10, _dragNodeOrigin.Y + dy));
                _nodePositions[node.ModId] = nextPos;
                Canvas.SetLeft(border, nextPos.X);
                Canvas.SetTop(border, nextPos.Y);
                UpdateAllEdgesGeometry();
            }
        };

        border.MouseLeftButtonUp += (s, e) =>
        {
            if (_draggingModId == node.ModId)
            {
                _draggingModId = null;
                border.ReleaseMouseCapture();
            }
        };

        return border;
    }

    private EdgeVisual CreateEdgeVisual(OverrideEdge edge)
    {
        bool isSelected = _selectedEdge != null &&
                          _selectedEdge.WinnerModId == edge.WinnerModId &&
                          _selectedEdge.LoserModId == edge.LoserModId;

        bool isLight = ThemeManager.CurrentTheme.IsLight;
        var stroke = new SolidColorBrush(isSelected
            ? Colors.DeepSkyBlue
            : (isLight ? Color.FromArgb(220, 22, 163, 74) : Color.FromArgb(200, 110, 210, 140)));

        var path = new Path
        {
            Stroke = stroke,
            StrokeThickness = isSelected ? 3.0 : Math.Min(3.5, 1.5 + Math.Log2(edge.FileCount + 1) * 0.4),
            Cursor = Cursors.Hand,
            ToolTip = $"{edge.WinnerModName} overrides {edge.LoserModName} ({edge.FileCount} files)"
        };

        var arrow = new Polygon
        {
            Fill = stroke,
            Cursor = Cursors.Hand
        };

        var badge = new Border
        {
            Background = new SolidColorBrush(isLight ? Color.FromRgb(255, 255, 255) : Color.FromRgb(26, 32, 40)),
            BorderBrush = stroke,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(6, 2, 6, 2),
            Cursor = Cursors.Hand,
            Child = new TextBlock
            {
                Text = $"{edge.FileCount} file{(edge.FileCount == 1 ? "" : "s")}",
                FontSize = 10,
                Foreground = new SolidColorBrush(isLight ? Color.FromRgb(15, 23, 42) : Colors.White)
            }
        };

        MouseButtonEventHandler clickHandler = (_, e) =>
        {
            e.Handled = true;
            SelectEdge(edge);
        };

        path.MouseLeftButtonDown += clickHandler;
        arrow.MouseLeftButtonDown += clickHandler;
        badge.MouseLeftButtonDown += clickHandler;

        return new EdgeVisual
        {
            Edge = edge,
            CurvePath = path,
            ArrowHead = arrow,
            Badge = badge
        };
    }

    private void UpdateAllEdgesGeometry()
    {
        foreach (var ev in _edgeVisuals)
        {
            if (!_nodePositions.TryGetValue(ev.Edge.WinnerModId, out var winPos) ||
                !_nodePositions.TryGetValue(ev.Edge.LoserModId, out var losePos))
            {
                continue;
            }

            var start = new Point(winPos.X + NodeWidth / 2, winPos.Y + NodeHeight / 2);
            var endCenter = new Point(losePos.X + NodeWidth / 2, losePos.Y + NodeHeight / 2);

            // Offset start & end to box perimeter
            var dir = endCenter - start;
            double len = Math.Max(1, dir.Length);
            dir /= len;

            var p1 = new Point(start.X + dir.X * (NodeWidth * 0.48), start.Y + dir.Y * (NodeHeight * 0.48));
            var p2 = new Point(endCenter.X - dir.X * (NodeWidth * 0.52), endCenter.Y - dir.Y * (NodeHeight * 0.52));

            var perp = new Vector(-dir.Y, dir.X);
            double curveOffset = Math.Min(45, len * 0.14);
            var c1 = new Point((p1.X + p2.X) * 0.5 + perp.X * curveOffset, (p1.Y + p2.Y) * 0.5 + perp.Y * curveOffset);

            var fig = new PathFigure { StartPoint = p1, IsClosed = false };
            fig.Segments.Add(new QuadraticBezierSegment(c1, p2, isStroked: true));
            ev.CurvePath.Data = new PathGeometry(new[] { fig });

            // Arrowhead at p2 aligned with tangent (p2 - c1)
            var tangent = p2 - c1;
            if (tangent.Length < 1) tangent = dir;
            tangent.Normalize();
            var normal = new Vector(-tangent.Y, tangent.X);
            var tip = p2;
            var left = tip - tangent * 11 + normal * 5.5;
            var right = tip - tangent * 11 - normal * 5.5;
            ev.ArrowHead.Points = new PointCollection(new[] { tip, left, right });

            // Midpoint of quadratic bezier at t=0.5: 0.25*p1 + 0.5*c1 + 0.25*p2
            var mid = new Point(0.25 * p1.X + 0.5 * c1.X + 0.25 * p2.X, 0.25 * p1.Y + 0.5 * c1.Y + 0.25 * p2.Y);
            Canvas.SetLeft(ev.Badge, mid.X - 24);
            Canvas.SetTop(ev.Badge, mid.Y - 10);
        }
    }

    private void SelectNode(OverrideNode node)
    {
        _selectedModId = node.ModId;
        _selectedEdge = null;
        InspectorActions.Visibility = Visibility.Visible;

        TxtInspectorTitle.Text = $"{node.ModName} (P{node.Priority})";
        TxtInspectorSubtitle.Text = $"Wins {node.WinningFileCount} files against {node.WinsAgainstCount} mod(s) | Overridden on {node.OverriddenFileCount} files by {node.LosesToCount} mod(s).";

        var items = new List<InspectorFileItem>();
        foreach (var c in _controller.Graph.Conflicts)
        {
            if (c.WinnerModId.Equals(node.ModId, StringComparison.OrdinalIgnoreCase))
            {
                items.Add(new InspectorFileItem
                {
                    Title = $"[WIN] {c.RelativePath}",
                    Detail = $"Overrides: {string.Join(", ", c.LoserModNames)}"
                });
            }
            else if (c.LoserModIds.Contains(node.ModId, StringComparer.OrdinalIgnoreCase))
            {
                items.Add(new InspectorFileItem
                {
                    Title = $"[LOST] {c.RelativePath}",
                    Detail = $"Overridden by: {c.WinnerModName}"
                });
            }
        }

        if (items.Count == 0)
            items.Add(new InspectorFileItem { Title = "No conflicting files", Detail = $"{node.TotalFiles} clean files deployed." });

        LstInspectorFiles.ItemsSource = items;
        RenderGraph(preservePositions: true);
    }

    private void SelectEdge(OverrideEdge edge)
    {
        _selectedEdge = edge;
        _selectedModId = null;
        InspectorActions.Visibility = Visibility.Collapsed;

        TxtInspectorTitle.Text = $"{edge.WinnerModName} → {edge.LoserModName}";
        TxtInspectorSubtitle.Text = $"{edge.WinnerModName} overrides {edge.FileCount} file(s) from {edge.LoserModName}.";

        LstInspectorFiles.ItemsSource = edge.ConflictingFiles.Select(f => new InspectorFileItem
        {
            Title = f,
            Detail = $"Active winner: {edge.WinnerModName}"
        }).ToList();

        RenderGraph(preservePositions: true);
    }

    private void OnMatrixSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (GridMatrix.SelectedItem is not MatrixRowViewModel row)
            return;

        _selectedModId = null;
        _selectedEdge = null;
        InspectorActions.Visibility = Visibility.Collapsed;
        TxtInspectorTitle.Text = row.RelativePath;
        TxtInspectorSubtitle.Text = $"Winner: {row.WinnerModName}";
        LstInspectorFiles.ItemsSource = row.Conflict.LoserModNames
            .Select(l => new InspectorFileItem { Title = l, Detail = $"Overridden by {row.WinnerModName}" })
            .ToList();
    }

    private async void OnRaiseSelectedPriority(object sender, RoutedEventArgs e)
    {
        var mod = _controller.State.Mods.FirstOrDefault(m => m.Id == _selectedModId);
        if (mod != null)
            await _controller.MoveModPriorityAsync(mod, +1);
    }

    private async void OnLowerSelectedPriority(object sender, RoutedEventArgs e)
    {
        var mod = _controller.State.Mods.FirstOrDefault(m => m.Id == _selectedModId);
        if (mod != null)
            await _controller.MoveModPriorityAsync(mod, -1);
    }

    private void OnViewportMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_draggingModId != null)
            return;

        _isPanning = true;
        _panStart = e.GetPosition(GraphViewport);
        _panOriginX = CanvasTranslate.X;
        _panOriginY = CanvasTranslate.Y;
        GraphViewport.CaptureMouse();
    }

    private void OnViewportMouseMove(object sender, MouseEventArgs e)
    {
        if (!_isPanning || e.LeftButton != MouseButtonState.Pressed)
            return;

        var pt = e.GetPosition(GraphViewport);
        CanvasTranslate.X = _panOriginX + (pt.X - _panStart.X);
        CanvasTranslate.Y = _panOriginY + (pt.Y - _panStart.Y);
    }

    private void OnViewportMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_isPanning)
        {
            _isPanning = false;
            GraphViewport.ReleaseMouseCapture();
        }
    }

    private void OnViewportMouseWheel(object sender, MouseWheelEventArgs e)
    {
        ApplyZoom(e.Delta > 0 ? 1.12 : 1.0 / 1.12);
    }
}
