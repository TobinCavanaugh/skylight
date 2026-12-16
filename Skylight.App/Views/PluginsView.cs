using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Goo;
using Goo.Widgets;
using Skylight.App.Services;
using Skylight.Core.Models;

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

    protected override Blob Build()
    {
        var ui = Props;
        var ctrl = ui.Controller;
        var p = GooThemeService.Current;

        var rows = ctrl.Plugins
            .OrderBy(pl => pl.LoadOrder)
            .Where(pl => string.IsNullOrWhiteSpace(_filter) ||
                         pl.FileName.Contains(_filter, StringComparison.OrdinalIgnoreCase) ||
                         (pl.ModName?.Contains(_filter, StringComparison.OrdinalIgnoreCase) ?? false) ||
                         pl.Masters.Any(m => m.Contains(_filter, StringComparison.OrdinalIgnoreCase)))
            .Select(pl => new PluginRow(
                Plugin: pl,
                HexIndex: pl.IsLight ? $"FE {pl.LoadOrder:X2}" : $"{pl.LoadOrder:X2}",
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
            new() { Id = "idx", Header = "Index", Width = 64, Resizable = false, Value = r => r.HexIndex },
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
                Cell = r => new Container
                {
                    DefaultStyle = new Style
                    {
                        Width = Length.Percent(100),
                        Padding = 0,
                        AlignItems = AlignItems.Center,
                        JustifyContent = JustifyContent.Center
                    },
                    Children =
                    [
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
                                : (r.Enabled ? $"Disable plugin '{r.FileName}'" : $"Enable plugin '{r.FileName}'"))
                    ]
                }
            },
            new() { Id = "plugin", Header = "Plugin", Flex = 2.0, MinWidth = 140, Value = r => r.FileName }
        };

        if (!ultraNarrow)
            columns.Add(new() { Id = "flags", Header = "Flags", Width = 78, Value = r => r.TypeBadge });
        if (!ultraNarrow)
            columns.Add(new() { Id = "mod", Header = "Owning Mod", Flex = 1.3, Value = r => r.ModName });
        if (!narrow)
            columns.Add(new() { Id = "masters", Header = "Masters", Flex = 1.4, Value = r => r.MastersSummary });

        columns.Add(new()
        {
            Id = "status",
            Header = "Status",
            Width = 130,
            Value = r => r.StatusText,
            Cell = r => new Text
            {
                Content = r.StatusText,
                FontSize = 12,
                Color = r.Plugin.MissingMasters.Count > 0 ? p.Loss : p.TextSecondary,
                TextWrap = TextWrap.NoWrap,
                TextMaxLines = 1,
                TextTrimming = TextTrimming.Ellipsis
            }
        });

        var summary = _lootSummary ?? ($"{ctrl.Plugins.Count} plugins ({activeCount} active)" +
            (missingCount > 0 ? $" | {missingCount} plugin(s) have missing masters!" : " | All master dependencies satisfied."));

        var selectedObj = rows.FirstOrDefault(r => r.FileName == _selectedPlugin)?.Plugin;

        return new Column
        {
            Width = Length.Percent(100),
            Height = Length.Percent(100),
            Padding = new Edges(16, 16, 10, 16),
            Gap = 10,
            Children =
            [
                SkylightUi.PageHeader(
                    p,
                    "Plugins & LOOT",
                    "ESM/ESL/ESP load order with master dependency checks and topological LOOT sorting.",
                    $"{activeCount}/{ctrl.Plugins.Count} active",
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
                                    "Move selected plugin earlier in load order"),
                                SkylightUi.Tip(
                                    new IconButton { Icon = SkylightIcons.ArrowDown(p.TextPrimary), Variant = ButtonVariant.Outline, Density = Density.Compact, Disabled = selectedObj == null, OnClick = (Action)(() => _ = MovePluginAsync(selectedObj, +1)) },
                                    "Move selected plugin later in load order (later plugins win record overrides)")
                            ]
                        }
                    ]
                },

                new Container
                {
                    DefaultStyle = new Style { Flex = 1, MinHeight = 160, Width = Length.Percent(100) },
                    Children =
                    [
                        new DataGrid<PluginRow>
                        {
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

                new Text { Content = summary, FontSize = 11.5, Color = missingCount > 0 ? p.Warning : p.TextSecondary }
            ]
        };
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
