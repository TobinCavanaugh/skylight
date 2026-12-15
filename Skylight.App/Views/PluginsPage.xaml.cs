using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Skylight.App.Services;
using Skylight.Core.Models;

namespace Skylight.App.Views;

public sealed class PluginRowViewModel
{
    public PluginEntry Plugin { get; }
    public string HexIndex => Plugin.IsLight ? $"FE {Plugin.LoadOrder:X2}" : $"{Plugin.LoadOrder:X2}";
    public string FileName => Plugin.FileName;
    public string TypeBadge => Plugin.TypeBadge;
    public string ModName => Plugin.ModName ?? "-";
    public string MastersSummary => Plugin.Masters.Count > 0 ? string.Join(", ", Plugin.Masters) : "-";
    public bool CanToggle => !Plugin.IsBaseGame;
    public string StatusText => Plugin.MissingMasters.Count > 0
        ? $"Missing: {string.Join(", ", Plugin.MissingMasters)}"
        : (Plugin.IsBaseGame ? "Base Game" : "OK");

    public bool Enabled
    {
        get => Plugin.Enabled;
        set => Plugin.Enabled = value;
    }

    public PluginRowViewModel(PluginEntry plugin) => Plugin = plugin;
}

public partial class PluginsPage : UserControl
{
    private readonly AppController _controller;

    public PluginsPage(AppController controller)
    {
        _controller = controller;
        InitializeComponent();
        _controller.StateChanged += RefreshGrid;
        RefreshGrid();
    }

    public void RefreshGrid()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(RefreshGrid);
            return;
        }

        var filter = TxtFilter.Text.Trim();
        var rows = _controller.Plugins
            .OrderBy(p => p.LoadOrder)
            .Where(p => string.IsNullOrWhiteSpace(filter) ||
                        p.FileName.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                        (p.ModName?.Contains(filter, StringComparison.OrdinalIgnoreCase) ?? false))
            .Select(p => new PluginRowViewModel(p))
            .ToList();

        GridPlugins.ItemsSource = rows;
        int missing = _controller.Plugins.Count(p => p.MissingMasters.Count > 0);
        int activeCount = _controller.Plugins.Count(p => p.Enabled);
        TxtHeaderPluginCount.Text = $"{activeCount}/{_controller.Plugins.Count} active";
        TxtLootSummary.Text = $"{_controller.Plugins.Count} plugins ({activeCount} active)" +
                              (missing > 0 ? $" | {missing} plugin(s) have missing masters!" : " | All master dependencies satisfied.");
    }

    private void OnPageSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (ColMasters == null)
            return;

        bool compact = e.NewSize.Width < 760;
        bool ultraCompact = e.NewSize.Width < 620;
        ColMasters.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        ColMod.Visibility = ultraCompact ? Visibility.Collapsed : Visibility.Visible;
        ColFlags.Visibility = ultraCompact ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnFilterChanged(object sender, TextChangedEventArgs e) => RefreshGrid();

    private async void OnPluginToggled(object sender, RoutedEventArgs e)
    {
        await _controller.SaveAndRefreshAsync();
    }

    private async void OnSortLootClick(object sender, RoutedEventArgs e)
    {
        var result = await _controller.SortWithLootAsync();
        var msg = $"LOOT sort complete: {result.SortedPlugins.Count} plugins sorted, {result.AppliedRules.Count} dependency rules applied.";
        if (result.Warnings.Count > 0)
            msg += " Warnings: " + string.Join(" | ", result.Warnings.Take(3));
        TxtLootSummary.Text = msg;
    }

    private async void OnLaunchExternalLootClick(object sender, RoutedEventArgs e)
    {
        bool ok = await _controller.LaunchExternalLootAsync(autoSort: false);
        if (!ok)
        {
            MessageBox.Show(
                "LOOT.exe was not found. Configure the LOOT executable path in Settings, or use the built-in 'Sort with LOOT' button.",
                "LOOT Not Found",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
    }

    private async void OnWritePluginsClick(object sender, RoutedEventArgs e)
    {
        await _controller.WritePluginsTxtAsync();
        TxtLootSummary.Text = $"Wrote plugins.txt and loadorder.txt to {_controller.State.Settings.AppDataLocalPath}.";
    }

    private async void OnMoveUpClick(object sender, RoutedEventArgs e) => await MovePluginAsync(-1);
    private async void OnMoveDownClick(object sender, RoutedEventArgs e) => await MovePluginAsync(+1);

    private async System.Threading.Tasks.Task MovePluginAsync(int delta)
    {
        if (GridPlugins.SelectedItem is not PluginRowViewModel row)
            return;

        var list = _controller.Plugins.OrderBy(p => p.LoadOrder).ToList();
        int idx = list.FindIndex(p => p.FileName.Equals(row.FileName, StringComparison.OrdinalIgnoreCase));
        if (idx < 0) return;

        int next = Math.Clamp(idx + delta, 0, list.Count - 1);
        if (next == idx) return;

        var item = list[idx];
        list.RemoveAt(idx);
        list.Insert(next, item);
        for (int i = 0; i < list.Count; i++)
            list[i].LoadOrder = i;

        await _controller.SaveAndRefreshAsync();
    }
}
