using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using Skylight.App.Services;
using Skylight.App.Views;
using Skylight.Core.Models;
using Wpf.Ui.Controls;
using MessageBox = System.Windows.MessageBox;
using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxResult = System.Windows.MessageBoxResult;

namespace Skylight.App;

public partial class MainWindow : FluentWindow
{
    private readonly AppController _controller = new();
    private readonly Dictionary<string, UserControl> _pages = new(StringComparer.OrdinalIgnoreCase);
    private bool _isCompactRail;
    private ActivityKind _lastActivityKind = ActivityKind.Idle;
    private double _lastActivityPercent = 100;
    private string _lastActivityMessage = "Ready.";

    public MainWindow(string? pendingNxmUri = null)
    {
        _controller.PendingNxmUri = pendingNxmUri;
        InitializeComponent();
        Loaded += OnLoaded;
        SizeChanged += OnWindowSizeChanged;
        ThemeManager.ThemeChanged += OnThemeChanged;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        await _controller.InitializeAsync();
        ThemeManager.ApplyTheme(_controller.State.Settings.Theme);
        _controller.StateChanged += UpdateSidebarStats;
        _controller.ActivityChanged += UpdateGlobalActivityBar;

        var graphPage = new OverrideGraphPage(_controller);
        _pages["mods"] = new ModsPage(_controller, modName =>
        {
            SelectNav("graph");
            graphPage.FocusOnMod(modName);
        });
        _pages["graph"] = graphPage;
        _pages["plugins"] = new PluginsPage(_controller);
        _pages["checkpoints"] = new CheckpointsPage(_controller);
        _pages["logs"] = new LogsPage(_controller);
        _pages["nexus"] = new NexusPage(_controller);
        _pages["import"] = new ImportExportPage(_controller);
        _pages["settings"] = new SettingsPage(_controller);

        ApplyCompactRailState();
        UpdateGlobalActivityBar(ActivityKind.Idle, 100, "Ready.");
        UpdateSidebarStats();

        if (!string.IsNullOrWhiteSpace(_controller.PendingNxmUri))
        {
            SelectNav("nexus");
            if (_pages["nexus"] is NexusPage np)
                await np.ProcessNxmUriAsync(_controller.PendingNxmUri);
        }
        else
        {
            SelectNav("mods");
        }
    }

    public async Task HandleExternalNxmAsync(string nxmUri)
    {
        SelectNav("nexus");
        if (_pages.TryGetValue("nexus", out var page) && page is NexusPage np)
            await np.ProcessNxmUriAsync(nxmUri);
    }

    private void OnWindowSizeChanged(object sender, SizeChangedEventArgs e)
    {
        bool prev = _isCompactRail;
        ApplyCompactRailState();
        if (prev != _isCompactRail)
            RenderLaunchButtons();
    }

    private void ApplyCompactRailState()
    {
        if (ColSidebar == null || NavLblMods == null)
            return;

        bool compact = _controller.State.Settings.CompactSidebar || ActualWidth < 920;
        if (compact == _isCompactRail && (int)ColSidebar.Width.Value == (compact ? 66 : 220))
            return;

        _isCompactRail = compact;
        ColSidebar.Width = new GridLength(compact ? 66 : 220);

        var labelVis = compact ? Visibility.Collapsed : Visibility.Visible;
        TxtQuickLaunchHeader.Visibility = labelVis;
        PanelSidebarStats.Visibility = labelVis;
        BtnLaunchSettings.Visibility = labelVis;

        NavLblMods.Visibility = labelVis;
        NavLblGraph.Visibility = labelVis;
        NavLblPlugins.Visibility = labelVis;
        NavLblCheckpoints.Visibility = labelVis;
        NavLblLogs.Visibility = labelVis;
        NavLblNexus.Visibility = labelVis;
        NavLblImport.Visibility = labelVis;
        NavLblSettings.Visibility = labelVis;

        BtnCycleTheme.Content = compact ? string.Empty : $"Theme: {ThemeManager.CurrentTheme.DisplayName}";
        BtnCycleTheme.HorizontalContentAlignment = compact ? HorizontalAlignment.Center : HorizontalAlignment.Left;

        if (_controller.State.DownloadQueue.Any(q => q.Status is "Pending" or "Downloading" or "Installing"))
        {
            int pendingCount = _controller.State.DownloadQueue.Count(q => q.Status is "Pending" or "Downloading" or "Installing");
            BtnSidebarQueueAlert.Content = compact ? pendingCount.ToString() : (pendingCount == 1 ? "1 mod queued" : $"{pendingCount} mods queued");
        }
    }

    private void OnThemeChanged(SkylightThemeDefinition def)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(() => OnThemeChanged(def));
            return;
        }

        if (BtnCycleTheme != null)
            BtnCycleTheme.Content = _isCompactRail ? string.Empty : $"Theme: {def.DisplayName}";

        UpdateGlobalActivityBar(_lastActivityKind, _lastActivityPercent, _lastActivityMessage);
    }

    private async void OnToggleRailClick(object sender, RoutedEventArgs e)
    {
        _controller.State.Settings.CompactSidebar = !_controller.State.Settings.CompactSidebar;
        await _controller.SaveOnlyAsync();
        ApplyCompactRailState();
    }

    private async void OnCycleThemeClick(object sender, RoutedEventArgs e)
    {
        var next = ThemeManager.CycleNextTheme();
        _controller.State.Settings.Theme = next.Id;
        await _controller.SaveOnlyAsync();
    }

    private void SelectNav(string tag)
    {
        foreach (ListBoxItem item in NavList.Items)
        {
            if (Equals(item.Tag, tag))
            {
                NavList.SelectedItem = item;
                break;
            }
        }

        if (_pages.TryGetValue(tag, out var page))
            PageHost.Content = page;
    }

    private void OnNavSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (NavList?.SelectedItem is ListBoxItem item &&
            item.Tag is string tag &&
            _pages.TryGetValue(tag, out var page))
        {
            PageHost.Content = page;
        }
    }

    private void UpdateGlobalActivityBar(ActivityKind kind, double percent, string message)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(() => UpdateGlobalActivityBar(kind, percent, message));
            return;
        }

        _lastActivityKind = kind;
        _lastActivityPercent = percent;
        _lastActivityMessage = message;

        TxtGlobalActivity.Text = message;

        switch (kind)
        {
            case ActivityKind.Deploying:
                GlobalActivityBar.Value = percent;
                GlobalActivityBar.SetResourceReference(ProgressBar.ForegroundProperty, "SkylightDeployBrush");
                TxtGlobalActivityPercent.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "SkylightDeployBrush");
                TxtGlobalActivityPercent.Text = $"{percent:N0}%";
                break;

            case ActivityKind.Downloading:
                GlobalActivityBar.Value = percent;
                GlobalActivityBar.SetResourceReference(ProgressBar.ForegroundProperty, "SkylightDownloadBrush");
                TxtGlobalActivityPercent.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "SkylightDownloadBrush");
                TxtGlobalActivityPercent.Text = $"{percent:N0}%";
                break;

            default:
                GlobalActivityBar.Value = 100;
                GlobalActivityBar.SetResourceReference(ProgressBar.ForegroundProperty, "SkylightReadyBrush");
                TxtGlobalActivityPercent.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "SkylightReadyBrush");
                TxtGlobalActivityPercent.Text = "Ready";
                break;
        }
    }

    private void UpdateSidebarStats()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(UpdateSidebarStats);
            return;
        }

        if (!string.Equals(_controller.State.Settings.Theme, ThemeManager.CurrentTheme.Id, StringComparison.OrdinalIgnoreCase))
            ThemeManager.ApplyTheme(_controller.State.Settings.Theme);

        var gamePath = _controller.State.Settings.GamePath;
        bool gameFound = !string.IsNullOrWhiteSpace(gamePath) && Directory.Exists(gamePath);
        TxtSidebarGame.Text = gameFound ? "Skyrim SE: Detected" : "Skyrim SE: Set path in Settings";
        TxtSidebarStats.Text = $"{_controller.State.Mods.Count} mods • {_controller.Graph.Conflicts.Count} conflicts";

        int pendingCount = _controller.State.DownloadQueue.Count(q => q.Status is "Pending" or "Downloading" or "Installing");
        int failedCount = _controller.State.DownloadQueue.Count(q => q.Status == "Failed");

        if (pendingCount > 0)
        {
            BadgeNexusQueue.SetResourceReference(Border.BackgroundProperty, "SkylightDownloadBrush");
            TxtNexusQueueBadge.Text = pendingCount.ToString();
            BadgeNexusQueue.Visibility = _isCompactRail ? Visibility.Collapsed : Visibility.Visible;

            BtnSidebarQueueAlert.Content = _isCompactRail
                ? pendingCount.ToString()
                : (pendingCount == 1 ? "1 mod in queue" : $"{pendingCount} mods in queue");
            BtnSidebarQueueAlert.Visibility = Visibility.Visible;
        }
        else if (failedCount > 0)
        {
            BadgeNexusQueue.SetResourceReference(Border.BackgroundProperty, "SkylightWarningBrush");
            TxtNexusQueueBadge.Text = $"!{failedCount}";
            BadgeNexusQueue.Visibility = _isCompactRail ? Visibility.Collapsed : Visibility.Visible;
            BtnSidebarQueueAlert.Visibility = Visibility.Collapsed;
        }
        else
        {
            BadgeNexusQueue.Visibility = Visibility.Collapsed;
            BtnSidebarQueueAlert.Visibility = Visibility.Collapsed;
        }

        ApplyCompactRailState();
        RenderLaunchButtons();
    }

    private void RenderLaunchButtons()
    {
        PanelLaunchButtons.Children.Clear();
        var pinned = _controller.State.Settings.LaunchTargets
            .Where(t => t.ShowInQuickLaunch)
            .OrderByDescending(t => t.IsPrimary)
            .ToList();

        if (pinned.Count == 0)
        {
            var addBtn = new Wpf.Ui.Controls.Button
            {
                Content = _isCompactRail ? string.Empty : "Add .exe",
                Icon = new SymbolIcon(SymbolRegular.Add24),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                ToolTip = "Configure launch executables"
            };
            addBtn.Click += OnConfigureLaunchClick;
            PanelLaunchButtons.Children.Add(addBtn);
            return;
        }

        var primary = pinned[0];
        var primaryBtn = new Wpf.Ui.Controls.Button
        {
            Appearance = ControlAppearance.Primary,
            Content = _isCompactRail ? string.Empty : $"Launch {primary.Name}",
            Icon = new SymbolIcon(SymbolRegular.Play24),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Padding = _isCompactRail ? new Thickness(6, 7, 6, 7) : new Thickness(10, 7, 10, 7),
            Margin = new Thickness(0, 0, 0, !_isCompactRail && pinned.Count > 1 ? 6 : 0),
            ToolTip = string.IsNullOrWhiteSpace(primary.ExecutablePath) ? $"Launch {primary.Name} (click to locate)" : $"Launch {primary.Name}\n{primary.ExecutablePath}"
        };
        primaryBtn.Click += async (_, _) => await LaunchWithPromptAsync(primary);
        PanelLaunchButtons.Children.Add(primaryBtn);

        if (!_isCompactRail && pinned.Count > 1)
        {
            var secondaryWrap = new WrapPanel();
            foreach (var target in pinned.Skip(1))
            {
                var btn = new Wpf.Ui.Controls.Button
                {
                    Content = target.Name,
                    Icon = new SymbolIcon(SymbolRegular.Rocket24),
                    Padding = new Thickness(8, 4, 8, 4),
                    Margin = new Thickness(0, 0, 5, 4),
                    FontSize = 11.5,
                    ToolTip = string.IsNullOrWhiteSpace(target.ExecutablePath) ? "Click to select executable" : target.ExecutablePath
                };
                btn.Click += async (_, _) => await LaunchWithPromptAsync(target);
                secondaryWrap.Children.Add(btn);
            }
            PanelLaunchButtons.Children.Add(secondaryWrap);
        }
    }

    private async Task LaunchWithPromptAsync(LaunchTarget target)
    {
        if (string.IsNullOrWhiteSpace(target.ExecutablePath) || !File.Exists(target.ExecutablePath))
        {
            var ask = MessageBox.Show(
                $"Executable for '{target.Name}' was not found at:\n{(string.IsNullOrWhiteSpace(target.ExecutablePath) ? "(not configured)" : target.ExecutablePath)}\n\nWould you like to browse for the .exe now?",
                "Locate Executable",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (ask != MessageBoxResult.Yes)
                return;

            var dlg = new OpenFileDialog
            {
                Title = $"Locate {target.Name} Executable",
                Filter = "Executables (*.exe)|*.exe|All Files (*.*)|*.*"
            };

            if (dlg.ShowDialog() != true)
                return;

            target.ExecutablePath = dlg.FileName;
            target.WorkingDirectory ??= Path.GetDirectoryName(dlg.FileName);
            await _controller.SaveOnlyAsync();
        }

        try
        {
            await _controller.LaunchTargetAsync(target);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Failed to launch '{target.Name}':\n{ex.Message}", "Launch Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnSidebarQueueAlertClick(object sender, RoutedEventArgs e)
    {
        SelectNav("nexus");
    }

    private async void OnConfigureLaunchClick(object sender, RoutedEventArgs e)
    {
        var dlg = new LaunchConfigWindow(_controller.State.Settings)
        {
            Owner = this
        };

        if (dlg.ShowDialog() == true)
        {
            _controller.State.Settings.LaunchTargets = dlg.ResultingTargets;
            await _controller.SaveOnlyAsync();
        }
    }
}
