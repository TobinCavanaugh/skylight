using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using Skylight.App.Services;
using Skylight.Core.Models;

namespace Skylight.App.Views;

public sealed class CategoryFilterOption
{
    public string? CategoryName { get; init; }
    public string Label { get; init; } = string.Empty;
    public Brush ColorBrush { get; init; } = Brushes.Transparent;
    public Visibility SwatchVisibility => CategoryName == null ? Visibility.Collapsed : Visibility.Visible;
}

public sealed class ModRowViewModel
{
    public ModEntry Mod { get; }
    public int Priority => Mod.Priority;
    public string Name => Mod.Name;
    public string Version => Mod.Version;
    public string Category => Mod.Category;
    public string ColorHex { get; }
    public Brush ColorBrush { get; }
    public Brush PillBackground { get; }
    public int FileCount => Mod.FileCount;
    public string PluginsSummary => Mod.Plugins.Count > 0 ? string.Join(", ", Mod.Plugins) : "-";
    public string ImportedFrom => string.IsNullOrWhiteSpace(Mod.ImportedFrom) ? "Local" : Mod.ImportedFrom!;
    public int Wins { get; }
    public int Losses { get; }
    public string OverrideWinDisplay => Wins > 0 ? $"+{Wins} win" : string.Empty;
    public string OverrideLoseDisplay => Losses > 0 ? $"-{Losses} lost" : (Wins == 0 ? "Clean" : string.Empty);

    public bool Enabled
    {
        get => Mod.Enabled;
        set => Mod.Enabled = value;
    }

    public ModRowViewModel(ModEntry mod, OverrideNode? node, string colorHex)
    {
        Mod = mod;
        Wins = node?.WinsAgainstCount ?? 0;
        Losses = node?.LosesToCount ?? 0;
        ColorHex = colorHex;

        Color c;
        try
        {
            c = ColorConverter.ConvertFromString(colorHex) is Color parsed ? parsed : Color.FromRgb(100, 116, 139);
        }
        catch
        {
            c = Color.FromRgb(100, 116, 139);
        }

        ColorBrush = new SolidColorBrush(c);
        PillBackground = new SolidColorBrush(Color.FromArgb(42, c.R, c.G, c.B));
    }
}

public partial class ModsPage : UserControl
{
    private readonly AppController _controller;
    private readonly Action<string>? _inspectInGraph;
    private bool _suppressComboEvents;

    public ModsPage(AppController controller, Action<string>? inspectInGraph = null)
    {
        _controller = controller;
        _inspectInGraph = inspectInGraph;
        InitializeComponent();
        _controller.StateChanged += RefreshAll;
        RefreshCategoryFilterDropdown();
        RefreshGrid();
    }

    private void RefreshAll()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(RefreshAll);
            return;
        }

        RefreshCategoryFilterDropdown();
        RefreshGrid();
    }

    private void RefreshCategoryFilterDropdown()
    {
        if (CmbCategoryFilter == null)
            return;

        _suppressComboEvents = true;
        try
        {
            var prev = (CmbCategoryFilter.SelectedItem as CategoryFilterOption)?.CategoryName;
            var options = new List<CategoryFilterOption>
            {
                new() { CategoryName = null, Label = "All Categories" }
            };

            foreach (var cat in _controller.State.Settings.Categories.OrderBy(c => c.SortOrder))
            {
                options.Add(new CategoryFilterOption
                {
                    CategoryName = cat.Name,
                    Label = cat.Name,
                    ColorBrush = CategoryRowViewModel.TryBrush(cat.ColorHex)
                });
            }

            CmbCategoryFilter.ItemsSource = options;
            CmbCategoryFilter.SelectedItem = prev != null
                ? options.FirstOrDefault(o => string.Equals(o.CategoryName, prev, StringComparison.OrdinalIgnoreCase)) ?? options[0]
                : options[0];
        }
        finally
        {
            _suppressComboEvents = false;
        }
    }

    public void RefreshGrid()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(RefreshGrid);
            return;
        }

        if (GridMods == null || TxtSearch == null)
            return;

        var selectedId = (GridMods.SelectedItem as ModRowViewModel)?.Mod.Id;
        var filter = TxtSearch.Text.Trim();
        var selectedCategory = (CmbCategoryFilter?.SelectedItem as CategoryFilterOption)?.CategoryName;
        var nodesById = _controller.Graph.Nodes.ToDictionary(n => n.ModId, StringComparer.OrdinalIgnoreCase);

        var catOrder = _controller.State.Settings.Categories
            .Select((c, i) => (c.Name, Index: i))
            .ToDictionary(x => x.Name, x => x.Index, StringComparer.OrdinalIgnoreCase);

        var filtered = _controller.State.Mods
            .Where(m => string.IsNullOrWhiteSpace(selectedCategory) ||
                        m.Category.Equals(selectedCategory, StringComparison.OrdinalIgnoreCase))
            .Where(m => string.IsNullOrWhiteSpace(filter) ||
                        m.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                        m.Category.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                        m.Plugins.Any(p => p.Contains(filter, StringComparison.OrdinalIgnoreCase)))
            .Select(m => new ModRowViewModel(m, nodesById.GetValueOrDefault(m.Id), _controller.ResolveModColorHex(m)));

        int sortIndex = CmbSortBy?.SelectedIndex ?? 0;
        var rows = sortIndex switch
        {
            1 => filtered.OrderBy(r => catOrder.TryGetValue(r.Category, out var idx) ? idx : int.MaxValue)
                         .ThenBy(r => r.ColorHex, StringComparer.OrdinalIgnoreCase)
                         .ThenBy(r => r.Category, StringComparer.OrdinalIgnoreCase)
                         .ThenBy(r => r.Priority)
                         .ToList(),
            2 => filtered.OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList(),
            3 => filtered.OrderByDescending(r => r.Enabled).ThenBy(r => r.Priority).ToList(),
            4 => filtered.OrderByDescending(r => r.Wins + r.Losses).ThenBy(r => r.Priority).ToList(),
            _ => filtered.OrderBy(r => r.Priority).ToList()
        };

        GridMods.ItemsSource = rows;
        if (selectedId != null)
            GridMods.SelectedItem = rows.FirstOrDefault(r => r.Mod.Id == selectedId);

        int enabledCount = _controller.State.Mods.Count(m => m.Enabled);
        TxtHeaderCounts.Text = $"{enabledCount}/{_controller.State.Mods.Count} active • {_controller.Graph.Conflicts.Count} conflicts";
        TxtStatus.Text = $"{rows.Count} shown ({enabledCount} enabled) • {_controller.Graph.Conflicts.Count} conflicts • {_controller.Checkpoints.Count} checkpoints";
    }

    private void OnPageSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (ColVersion == null)
            return;

        bool compact = e.NewSize.Width < 780;
        bool ultraCompact = e.NewSize.Width < 640;
        ColSource.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        ColPlugins.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        ColVersion.Visibility = ultraCompact ? Visibility.Collapsed : Visibility.Visible;
        ColFiles.Visibility = ultraCompact ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e) => RefreshGrid();

    private void OnFilterOrSortChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_suppressComboEvents)
            RefreshGrid();
    }

    private void OnGridSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (GridMods.SelectedItem is ModRowViewModel row)
        {
            var noteSuffix = string.IsNullOrWhiteSpace(row.Mod.Notes) ? string.Empty : $" | Note: {row.Mod.Notes}";
            TxtSelectedDetail.Text = $"{row.Mod.SourcePath} ({row.Mod.TotalBytes / 1024.0:N0} KB){noteSuffix}";
        }
        else
        {
            TxtSelectedDetail.Text = string.Empty;
        }
    }

    private void OnGridContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        ModContextMenu.Items.Clear();
        if (GridMods.SelectedItem is not ModRowViewModel row)
        {
            e.Handled = true;
            return;
        }

        var mod = row.Mod;

        var toggleItem = new MenuItem { Header = mod.Enabled ? "Disable Mod" : "Enable Mod" };
        toggleItem.Click += async (_, _) =>
        {
            mod.Enabled = !mod.Enabled;
            await _controller.SaveAndRefreshAsync();
        };
        ModContextMenu.Items.Add(toggleItem);

        // Category & Color submenu
        var catMenu = new MenuItem { Header = "Set Category / Color" };
        foreach (var cat in _controller.State.Settings.Categories.OrderBy(c => c.SortOrder))
        {
            var swatch = new Border
            {
                Width = 12,
                Height = 12,
                CornerRadius = new CornerRadius(6),
                Background = CategoryRowViewModel.TryBrush(cat.ColorHex)
            };
            var catItem = new MenuItem
            {
                Header = cat.Name,
                Icon = swatch,
                IsChecked = mod.Category.Equals(cat.Name, StringComparison.OrdinalIgnoreCase)
            };
            var captured = cat;
            catItem.Click += async (_, _) =>
            {
                await _controller.SetModCategoryAndColorAsync(mod, captured.Name, captured.ColorHex);
            };
            catMenu.Items.Add(catItem);
        }

        catMenu.Items.Add(new Separator());
        var quickColors = new (string Label, string Hex)[]
        {
            ("Red Tag", "#EF4444"),
            ("Amber Tag", "#F59E0B"),
            ("Green Tag", "#10B981"),
            ("Blue Tag", "#3B82F6"),
            ("Purple Tag", "#8B5CF6"),
            ("Pink Tag", "#EC4899")
        };
        foreach (var (label, hex) in quickColors)
        {
            var cItem = new MenuItem
            {
                Header = $"Color Only: {label}",
                Icon = new Border
                {
                    Width = 12,
                    Height = 12,
                    CornerRadius = new CornerRadius(6),
                    Background = CategoryRowViewModel.TryBrush(hex)
                }
            };
            cItem.Click += async (_, _) =>
            {
                await _controller.SetModCategoryAndColorAsync(mod, mod.Category, hex);
            };
            catMenu.Items.Add(cItem);
        }

        catMenu.Items.Add(new Separator());
        var manageCatItem = new MenuItem { Header = "Manage Categories & Colors..." };
        manageCatItem.Click += OnManageCategoriesClick;
        catMenu.Items.Add(manageCatItem);
        ModContextMenu.Items.Add(catMenu);

        // Reinstall Mod
        var reinstallItem = new MenuItem { Header = "Reinstall Mod (Archive / FOMOD)..." };
        reinstallItem.Click += async (_, _) => await ReinstallModAsync(mod);
        ModContextMenu.Items.Add(reinstallItem);

        // Priority submenu
        var prioMenu = new MenuItem { Header = "Priority" };
        var moveUp = new MenuItem { Header = "Move Up (-1)" };
        moveUp.Click += async (_, _) => await _controller.MoveModPriorityAsync(mod, -1);
        var moveDown = new MenuItem { Header = "Move Down (+1)" };
        moveDown.Click += async (_, _) => await _controller.MoveModPriorityAsync(mod, +1);
        var moveTop = new MenuItem { Header = "Move to Top (Priority 0)" };
        moveTop.Click += async (_, _) => await _controller.MoveModToIndexAsync(mod, 0);
        var moveBottom = new MenuItem { Header = "Move to Bottom (Highest Priority)" };
        moveBottom.Click += async (_, _) => await _controller.MoveModToIndexAsync(mod, _controller.State.Mods.Count - 1);
        prioMenu.Items.Add(moveUp);
        prioMenu.Items.Add(moveDown);
        prioMenu.Items.Add(moveTop);
        prioMenu.Items.Add(moveBottom);
        ModContextMenu.Items.Add(prioMenu);

        // Override Graph jump
        var graphItem = new MenuItem { Header = "Inspect Overrides in Graph" };
        graphItem.Click += (_, _) => _inspectInGraph?.Invoke(mod.Name);
        ModContextMenu.Items.Add(graphItem);

        var openFolderItem = new MenuItem { Header = "Open Staging Folder" };
        openFolderItem.IsEnabled = Directory.Exists(mod.SourcePath);
        openFolderItem.Click += (_, _) =>
        {
            if (Directory.Exists(mod.SourcePath))
                Process.Start(new ProcessStartInfo { FileName = mod.SourcePath, UseShellExecute = true });
        };
        ModContextMenu.Items.Add(openFolderItem);

        var nexusItem = new MenuItem { Header = "Open on Nexus Mods" };
        nexusItem.IsEnabled = mod.NexusModId.HasValue;
        nexusItem.Click += (_, _) =>
        {
            if (mod.NexusModId.HasValue)
            {
                var url = $"https://www.nexusmods.com/{_controller.State.Settings.GameDomain}/mods/{mod.NexusModId.Value}";
                Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
            }
        };
        ModContextMenu.Items.Add(nexusItem);

        ModContextMenu.Items.Add(new Separator());

        var removeItem = new MenuItem { Header = "Remove from Mods List" };
        removeItem.Click += async (_, _) => await RemoveModWithConfirmAsync(mod, deleteFiles: false);
        ModContextMenu.Items.Add(removeItem);

        var deleteStagingItem = new MenuItem { Header = "Remove & Delete Staging Files" };
        deleteStagingItem.IsEnabled = !string.IsNullOrWhiteSpace(mod.SourcePath) &&
                                      mod.SourcePath.StartsWith(_controller.State.Settings.StagingPath, StringComparison.OrdinalIgnoreCase);
        deleteStagingItem.Click += async (_, _) => await RemoveModWithConfirmAsync(mod, deleteFiles: true);
        ModContextMenu.Items.Add(deleteStagingItem);
    }

    private async Task ReinstallModAsync(ModEntry mod)
    {
        string? archivePath = null;
        if (!string.IsNullOrWhiteSpace(mod.ArchiveFileName) && !string.IsNullOrWhiteSpace(_controller.State.Settings.DownloadsPath))
        {
            var cached = Path.Combine(_controller.State.Settings.DownloadsPath, mod.ArchiveFileName);
            if (File.Exists(cached))
            {
                var askCached = MessageBox.Show(
                    $"Found cached archive '{mod.ArchiveFileName}' in Downloads.\nUse this archive to reinstall '{mod.Name}'? (Click No to browse for a different archive.)",
                    "Reinstall Mod",
                    MessageBoxButton.YesNoCancel,
                    MessageBoxImage.Question);
                if (askCached == MessageBoxResult.Cancel)
                    return;
                if (askCached == MessageBoxResult.Yes)
                    archivePath = cached;
            }
        }

        if (archivePath == null)
        {
            var dlg = new OpenFileDialog
            {
                Title = $"Select Archive to Reinstall '{mod.Name}'",
                Filter = "Mod Archives (*.zip;*.7z;*.rar)|*.zip;*.7z;*.rar|All files (*.*)|*.*",
                InitialDirectory = Directory.Exists(_controller.State.Settings.DownloadsPath)
                    ? _controller.State.Settings.DownloadsPath
                    : string.Empty
            };
            if (dlg.ShowDialog() != true)
                return;
            archivePath = dlg.FileName;
        }

        try
        {
            TxtStatus.Text = $"Reinstalling '{mod.Name}'...";
            bool ok = await _controller.ReinstallModInteractiveAsync(mod, archivePath, (pkg, env) =>
            {
                var wizard = new FomodWizardWindow(pkg, env)
                {
                    Owner = Window.GetWindow(this)
                };
                return wizard.ShowDialog() == true ? wizard.SelectedPluginIds : null;
            });

            TxtStatus.Text = ok
                ? $"Reinstalled '{mod.Name}' ({mod.FileCount} files). Click Deploy to apply."
                : "Reinstall cancelled.";
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Reinstall failed:\n{ex.Message}", "Skylight", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task RemoveModWithConfirmAsync(ModEntry mod, bool deleteFiles)
    {
        var prompt = deleteFiles
            ? $"Remove '{mod.Name}' AND permanently delete its staging folder?\n{mod.SourcePath}"
            : $"Remove '{mod.Name}' from Skylight? (Files in staging will be kept.)";

        if (MessageBox.Show(prompt, "Confirm Remove", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes)
            await _controller.RemoveModAsync(mod, deleteFiles);
    }

    private async void OnManageCategoriesClick(object sender, RoutedEventArgs e)
    {
        var dlg = new CategoryEditorWindow(_controller.State.Settings.Categories)
        {
            Owner = Window.GetWindow(this)
        };
        if (dlg.ShowDialog() == true)
        {
            _controller.State.Settings.Categories = dlg.ResultingCategories;
            await _controller.SaveOnlyAsync();
            RefreshCategoryFilterDropdown();
            RefreshGrid();
        }
    }

    private async void OnGroupByColorClick(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(
            "Group mod load priorities by Category/Color?\nThis preserves relative order within each category.",
            "Group Priorities by Color",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question) == MessageBoxResult.Yes)
        {
            await _controller.GroupPrioritiesByCategoryAsync();
        }
    }

    private async void OnModToggled(object sender, RoutedEventArgs e)
    {
        await _controller.SaveAndRefreshAsync();
    }

    private async void OnInstallArchiveClick(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Select Skyrim Mod Archive",
            Filter = "Mod Archives (*.zip;*.7z;*.rar)|*.zip;*.7z;*.rar|All files (*.*)|*.*"
        };

        if (dlg.ShowDialog() == true)
        {
            try
            {
                TxtStatus.Text = $"Inspecting {Path.GetFileName(dlg.FileName)}...";
                var mod = await _controller.InstallArchiveInteractiveAsync(dlg.FileName, (pkg, env) =>
                {
                    var wizard = new FomodWizardWindow(pkg, env)
                    {
                        Owner = Window.GetWindow(this)
                    };
                    return wizard.ShowDialog() == true ? wizard.SelectedPluginIds : null;
                });

                TxtStatus.Text = mod != null
                    ? $"Installed '{mod.Name}' ({mod.FileCount} files)."
                    : "Installation cancelled.";
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Failed to install archive:\n{ex.Message}", "Skylight", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    private async void OnAddFolderClick(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Select Extracted Mod Folder" };
        if (dlg.ShowDialog() == true)
        {
            var mod = await _controller.AddExistingModFolderAsync(dlg.FolderName);
            TxtStatus.Text = $"Added folder '{mod.Name}'.";
        }
    }

    private async void OnMoveUpClick(object sender, RoutedEventArgs e)
    {
        if (GridMods.SelectedItem is ModRowViewModel row)
            await _controller.MoveModPriorityAsync(row.Mod, -1);
    }

    private async void OnMoveDownClick(object sender, RoutedEventArgs e)
    {
        if (GridMods.SelectedItem is ModRowViewModel row)
            await _controller.MoveModPriorityAsync(row.Mod, +1);
    }

    private void OnOpenModFolderClick(object sender, RoutedEventArgs e)
    {
        if (GridMods.SelectedItem is ModRowViewModel row && Directory.Exists(row.Mod.SourcePath))
            Process.Start(new ProcessStartInfo { FileName = row.Mod.SourcePath, UseShellExecute = true });
    }

    private async void OnRemoveModClick(object sender, RoutedEventArgs e)
    {
        if (GridMods.SelectedItem is ModRowViewModel row)
            await RemoveModWithConfirmAsync(row.Mod, deleteFiles: false);
    }

    private async void OnDeployClick(object sender, RoutedEventArgs e)
    {
        try
        {
            BtnDeploy.IsEnabled = false;
            BtnPurge.IsEnabled = false;
            TxtStatus.Text = "Deploying mods to Skyrim Data...";
            var progress = new Progress<DeploymentProgress>(p =>
            {
                TxtStatus.Text = p.TotalFiles > 0
                    ? $"{p.Stage}: {p.ProcessedFiles}/{p.TotalFiles} ({p.CurrentFile})"
                    : $"{p.Stage}...";
            });

            var result = await _controller.DeployAsync(progress);
            TxtStatus.Text = $"Deployed in {result.ElapsedMilliseconds} ms: {result.DeployedFiles} updated, {result.PurgedPreviousFiles} removed, {result.UnchangedFiles} unchanged | {result.PluginsWritten} plugins.";
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Deployment failed:\n{ex.Message}", "Skylight", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            BtnDeploy.IsEnabled = true;
            BtnPurge.IsEnabled = true;
        }
    }

    private async void OnPurgeClick(object sender, RoutedEventArgs e)
    {
        try
        {
            BtnDeploy.IsEnabled = false;
            BtnPurge.IsEnabled = false;
            TxtStatus.Text = "Purging deployed files...";
            var progress = new Progress<DeploymentProgress>(p =>
            {
                TxtStatus.Text = p.TotalFiles > 0 ? $"Purging: {p.ProcessedFiles}/{p.TotalFiles}" : "Purging...";
            });

            int removed = await _controller.PurgeAsync(progress);
            TxtStatus.Text = $"Purged {removed} deployed files from Skyrim Data.";
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Purge failed:\n{ex.Message}", "Skylight", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            BtnDeploy.IsEnabled = true;
            BtnPurge.IsEnabled = true;
        }
    }
}
