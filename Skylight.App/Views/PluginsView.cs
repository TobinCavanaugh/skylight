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
    string HexIndex,
    bool Enabled,
    bool CanToggle,
    string FileName,
    string TypeBadge,
    string ModName,
    string MastersSummary,
    string StatusText);

public sealed class PluginsView : Cell<GooUiContext>
{
    private string _filter = string.Empty;
    private string? _selectedPlugin;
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

        var rows = ctrl.Plugins
            .OrderBy(pl => pl.LoadOrder)
            .Where(pl => string.IsNullOrWhiteSpace(_filter) ||
                         pl.FileName.Contains(_filter, StringComparison.OrdinalIgnoreCase) ||
                         (pl.ModName?.Contains(_filter, StringComparison.OrdinalIgnoreCase) ?? false) ||
                         pl.Masters.Any(m => m.Contains(_filter, StringComparison.OrdinalIgnoreCase)))
            .Select(pl => new PluginRow(
                Plugin: pl,
                HexIndex: slots.SlotLabels.GetValueOrDefault(pl.FileName, "-"),
                Enabled: pl.Enabled,
                CanToggle: !pl.IsBaseGame,
                FileName: pl.FileName,
                TypeBadge: pl.TypeBadge,
                ModName: pl.ModName ?? "-",
                MastersSummary: pl.Masters.Count > 0 ? string.Join(", ", pl.Masters) : "-",
                StatusText: pl.MissingMasters.Count > 0
                    ? $"Missing: {string.Join(", ", pl.MissingMasters)}"
                    : (pl.IsBaseGame ? "Base Game" : "OK")))
            .ToList();

        int activeCount = ctrl.Plugins.Count(pl => pl.Enabled);
        int missingCount = ctrl.Plugins.Count(pl => pl.MissingMasters.Count > 0);
        double winW = ui.MainWindow.NativeWidth > 0 ? ui.MainWindow.NativeWidth : 1280;
        bool narrow = winW < 900;
        bool ultraNarrow = winW < 740;

        var columns = new List<DataGridColumn<PluginRow>>
        {
            new()
            {
                Id = "idx",
                Header = "Slot",
                Width = 68,
                Resizable = false,
                Value = r => r.HexIndex,
                Cell = r => RowCell(r, new Text
                {
                    Content = r.HexIndex,
                    FontFamily = "Consolas",
                    FontSize = 12,
                    FontWeight = r.HexIndex == "OVER!" ? 700 : 500,
                    Color = r.HexIndex == "OVER!" ? p.Loss : (r.Plugin.IsLight ? p.Accent : p.TextSecondary),
                    TextWrap = TextWrap.NoWrap,
                    TextMaxLines = 1
                })
            },
            new()
            {
                Id = "on",
                Header = "On",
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
                Flex = 2.0,
                MinWidth = 140,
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
            columns.Add(new() { Id = "flags", Header = "Flags", Width = 78, Value = r => r.TypeBadge, Cell = r => RowCell(r, new Text { Content = r.TypeBadge, FontSize = 12, Color = r.Plugin.IsLight ? p.Accent : p.TextSecondary, TextWrap = TextWrap.NoWrap, TextMaxLines = 1 }) });
        if (!ultraNarrow)
            columns.Add(new() { Id = "mod", Header = "Owning Mod", Flex = 1.3, Value = r => r.ModName, Cell = r => RowCell(r, new Text { Content = r.ModName, FontSize = 12, Color = p.TextSecondary, TextWrap = TextWrap.NoWrap, TextMaxLines = 1, TextTrimming = TextTrimming.Ellipsis }) });
        if (!narrow)
            columns.Add(new() { Id = "masters", Header = "Masters", Flex = 1.4, Value = r => r.MastersSummary, Cell = r => RowCell(r, new Text { Content = r.MastersSummary, FontSize = 12, Color = p.TextSecondary, TextWrap = TextWrap.NoWrap, TextMaxLines = 1, TextTrimming = TextTrimming.Ellipsis }) });

        columns.Add(new()
        {
            Id = "status",
            Header = "Status",
            Width = 130,
            Value = r => r.StatusText,
            Cell = r => RowCell(r, new Text
            {
                Content = r.StatusText,
                FontSize = 12,
                Color = r.Plugin.MissingMasters.Count > 0 ? p.Loss : p.TextSecondary,
                TextWrap = TextWrap.NoWrap,
                TextMaxLines = 1,
                TextTrimming = TextTrimming.Ellipsis
            })
        });

        string slotText = $"{slots.RegularActiveCount}/254 ESP+ESM • {slots.LightActiveCount} ESL";
        if (slots.IsOverRegularSlotLimit)
            slotText += " • OVER 254 LIMIT!";

        var summary = _lootSummary ?? ($"{ctrl.Plugins.Count} plugins ({activeCount} active — {slots.RegularActiveCount}/254 ESM+ESP, {slots.LightActiveCount} ESL)" +
            (slots.IsOverRegularSlotLimit ? " | WARNING: Exceeds Skyrim's 254 regular plugin limit! ESL-flag eligible ESPs or disable plugins." : "") +
            (missingCount > 0 ? $" | {missingCount} plugin(s) have missing masters!" : " | All master dependencies satisfied."));

        var selectedObj = rows.FirstOrDefault(r => r.FileName == _selectedPlugin)?.Plugin;

        var children = new List<Blob>
        {
            SkylightUi.PageHeader(
                p,
                "Plugins & LOOT",
                "ESM/ESL/ESP load order with authentic Skyrim SE slots, master checks, and LOOT sorting.",
                slotText,
                SkylightUi.Tip(
                    new ActionButton("Sort LOOT", (Action)(() => _ = SortLootAsync()), ButtonVariant.Primary),
                    "Sort plugins using LOOT rules and ESM/ESL/ESP master dependencies"),
                SkylightUi.Tip(
                    new ActionButton("LOOT.exe", (Action)(() => _ = LaunchExternalLootAsync()), ButtonVariant.Outline),
                    "Launch external LOOT desktop application if configured in Settings"),
                SkylightUi.Tip(
                    new ActionButton("Write plugins.txt", (Action)(() => _ = WritePluginsAsync()), ButtonVariant.Outline),
                    "Write active plugin load order directly to AppData plugins.txt & loadorder.txt")),

            new Container
            {
                DefaultStyle = GooThemeService.ToolbarStyle(p),
                Width = Length.Percent(100),
                Children =
                [
                    new Row
                    {
                        Gap = 6,
                        AlignItems = AlignItems.Center,
                        Width = Length.Percent(100),
                        Children =
                        [
                            SkylightUi.Tip(
                                new TextField
                                {
                                    Value = _filter,
                                    Placeholder = "Filter plugins, mods, or masters...",
                                    Clearable = true,
                                    Density = Density.Compact,
                                    Style = new Style { Flex = 1, MinWidth = 140 },
                                    OnChange = (Action<string>)(v => { _filter = v; Rebuild(); })
                                },
                                "Filter plugins by filename, owning mod, or required masters",
                                wrapperStyle: new Style { Flex = 1, MinWidth = 140 }),
                            SkylightUi.Tip(
                                new IconButton { Icon = SkylightIcons.ArrowUp(p.TextPrimary), Variant = ButtonVariant.Outline, Density = Density.Compact, Disabled = selectedObj == null, OnClick = (Action)(() => _ = MovePluginAsync(selectedObj, -1)) },
                                "Move selected plugin earlier in load order (Ctrl+Up)"),
                            SkylightUi.Tip(
                                new IconButton { Icon = SkylightIcons.ArrowDown(p.TextPrimary), Variant = ButtonVariant.Outline, Density = Density.Compact, Disabled = selectedObj == null, OnClick = (Action)(() => _ = MovePluginAsync(selectedObj, +1)) },
                                "Move selected plugin later in load order (Ctrl+Down)")
                        ]
                    }
                ]
            },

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
                Children =
                [
                    new DataGrid<PluginRow>
                    {
                        ViewportHandle = _gridViewportHandle,
                        HeaderHeight = 32,
                        Columns = columns,
                        Rows = rows,
                        RowKey = r => r.FileName,
                        SelectedId = _selectedPlugin,
                        SelectionMode = SelectionMode.Single,
                        FitColumnsToViewport = true,
                        ShowRowHover = true,
                        RowHeight = 34,
                        Density = Density.Compact,
                        CellStyle = new Style { Padding = new Edges(4, 6) },
                        Style = new Style { Width = Length.Percent(100), Height = Length.Percent(100) },
                        OnSelect = (Action<string?>)(id => { _selectedPlugin = id; Rebuild(); })
                    }
                ]
            },

            new Text { Content = summary, FontSize = 11.5, Color = (missingCount > 0 || slots.IsOverRegularSlotLimit) ? p.Loss : p.TextSecondary }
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
                children.Add(new Menu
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
            Children = children
        };
    }

    private Blob RowCell(PluginRow r, Blob content, bool center = false) => new Container
    {
        DefaultStyle = new Style
        {
            Width = Length.Percent(100),
            Height = Length.Percent(100),
            BackgroundColor = Color.Black.WithAlpha(0.002),
            AlignItems = AlignItems.Center,
            JustifyContent = center ? JustifyContent.Center : JustifyContent.Start
        },
        OnPointerDown = (Action<PointerEvent>)(pe =>
        {
            if (pe.Button == PointerButton.Secondary)
                OpenContextForRow(r, pe.WindowPosition);
        }),
        Children = [content]
    };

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
