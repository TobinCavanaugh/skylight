using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using Skylight.App.Services;
using Skylight.Core.Models;
using Skylight.Core.Services;

namespace Skylight.App.Views;

public partial class SettingsPage : UserControl
{
    private readonly AppController _controller;

    public SettingsPage(AppController controller)
    {
        _controller = controller;
        InitializeComponent();
        ThemeManager.ThemeChanged += _ => RenderThemeCards();
        LoadFromSettings();
    }

    private void LoadFromSettings()
    {
        var s = _controller.State.Settings;
        TxtGamePath.Text = s.GamePath;
        TxtStagingPath.Text = s.StagingPath;
        TxtDownloadsPath.Text = s.DownloadsPath;
        TxtAppDataPath.Text = s.AppDataLocalPath;
        TxtMyGamesPath.Text = s.MyGamesPath;
        TxtLootExe.Text = s.LootExecutablePath ?? string.Empty;
        CmbDeployMethod.SelectedIndex = s.DeploymentMethod == DeploymentMethod.Hardlink ? 0 : 1;
        PwdNexusKey.Password = s.NexusApiKey ?? string.Empty;
        ChkCompactSidebar.IsChecked = s.CompactSidebar;

        RenderThemeCards();
        UpdateMcpConfigSnippet();
    }

    private void RenderThemeCards()
    {
        if (PanelThemeCards == null)
            return;

        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(RenderThemeCards);
            return;
        }

        PanelThemeCards.Children.Clear();
        var activeId = ThemeManager.CurrentTheme.Id;

        foreach (var theme in ThemeManager.BuiltInThemes)
        {
            bool selected = string.Equals(theme.Id, activeId, StringComparison.OrdinalIgnoreCase);

            var swatchGrid = new Grid { Height = 26, Margin = new Thickness(0, 0, 0, 7) };
            swatchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            swatchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            swatchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });

            var surfaceSwatch = new Border { Background = new SolidColorBrush(ThemeManager.ParseColor(theme.SurfaceHex)), CornerRadius = new CornerRadius(4, 0, 0, 4) };
            var cardSwatch = new Border { Background = new SolidColorBrush(ThemeManager.ParseColor(theme.CardHex)) };
            Grid.SetColumn(cardSwatch, 1);
            var accentSwatch = new Border { Background = new SolidColorBrush(ThemeManager.ParseColor(theme.AccentHex)), CornerRadius = new CornerRadius(0, 4, 4, 0) };
            Grid.SetColumn(accentSwatch, 2);

            swatchGrid.Children.Add(surfaceSwatch);
            swatchGrid.Children.Add(cardSwatch);
            swatchGrid.Children.Add(accentSwatch);

            var stack = new StackPanel();
            stack.Children.Add(swatchGrid);
            stack.Children.Add(new TextBlock
            {
                Text = theme.DisplayName,
                FontWeight = FontWeights.SemiBold,
                FontSize = 12.5,
                Foreground = new SolidColorBrush(ThemeManager.ParseColor(theme.TextPrimaryHex))
            });
            stack.Children.Add(new TextBlock
            {
                Text = theme.IsLight ? "Light theme" : "Dark theme",
                FontSize = 11,
                Foreground = new SolidColorBrush(ThemeManager.ParseColor(theme.TextSecondaryHex))
            });

            var card = new Border
            {
                Width = 166,
                Padding = new Thickness(10, 9, 10, 9),
                Margin = new Thickness(0, 0, 8, 8),
                CornerRadius = new CornerRadius(8),
                Cursor = Cursors.Hand,
                Background = new SolidColorBrush(ThemeManager.ParseColor(theme.CardHex)),
                BorderThickness = new Thickness(selected ? 2 : 1),
                BorderBrush = selected
                    ? new SolidColorBrush(ThemeManager.ParseColor(theme.AccentHex))
                    : new SolidColorBrush(ThemeManager.ParseColor(theme.BorderHex)),
                ToolTip = theme.Subtitle,
                Child = stack
            };

            var capturedId = theme.Id;
            card.MouseLeftButtonUp += async (_, _) =>
            {
                _controller.State.Settings.Theme = capturedId;
                ThemeManager.ApplyTheme(capturedId);
                await _controller.SaveOnlyAsync();
            };

            PanelThemeCards.Children.Add(card);
        }
    }

    private async void OnCompactSidebarToggled(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded)
            return;

        bool compact = ChkCompactSidebar.IsChecked == true;
        if (_controller.State.Settings.CompactSidebar == compact)
            return;

        _controller.State.Settings.CompactSidebar = compact;
        await _controller.SaveOnlyAsync();
        await _controller.SaveAndRefreshAsync();
    }

    private void UpdateMcpConfigSnippet()
    {
        var mcpPath = ResolveMcpExecutablePath() ?? "Skylight.Mcp.exe";
        var configObj = new JsonObject
        {
            ["mcpServers"] = new JsonObject
            {
                ["skylight"] = new JsonObject
                {
                    ["command"] = mcpPath,
                    ["args"] = new JsonArray("--state", PathDetector.DefaultStateFilePath)
                }
            }
        };
        TxtMcpConfig.Text = configObj.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    private static string? ResolveMcpExecutablePath()
    {
        var baseDir = AppContext.BaseDirectory;
        string[] candidates =
        {
            Path.Combine(baseDir, "Skylight.Mcp.exe"),
            Path.GetFullPath(Path.Combine(baseDir, @"..\..\..\..\Skylight.Mcp\bin\Debug\net8.0\Skylight.Mcp.exe")),
            Path.GetFullPath(Path.Combine(baseDir, @"..\..\..\..\Skylight.Mcp\bin\Release\net8.0\Skylight.Mcp.exe"))
        };

        foreach (var c in candidates)
        {
            if (File.Exists(c))
                return c;
        }
        return null;
    }

    private async void OnSaveClick(object sender, RoutedEventArgs e)
    {
        var s = _controller.State.Settings;
        s.GamePath = TxtGamePath.Text.Trim();
        s.StagingPath = TxtStagingPath.Text.Trim();
        s.DownloadsPath = TxtDownloadsPath.Text.Trim();
        s.AppDataLocalPath = TxtAppDataPath.Text.Trim();
        s.MyGamesPath = TxtMyGamesPath.Text.Trim();
        s.LootExecutablePath = string.IsNullOrWhiteSpace(TxtLootExe.Text) ? null : TxtLootExe.Text.Trim();
        s.DeploymentMethod = CmbDeployMethod.SelectedIndex == 0 ? DeploymentMethod.Hardlink : DeploymentMethod.Copy;
        s.NexusApiKey = string.IsNullOrWhiteSpace(PwdNexusKey.Password) ? null : PwdNexusKey.Password.Trim();

        await _controller.EnsureDirectoriesAsync();
        await _controller.SaveAndRefreshAsync();
        MessageBox.Show("Settings saved.", "Skylight", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private async void OnConfigureLaunchTargetsClick(object sender, RoutedEventArgs e)
    {
        var dlg = new LaunchConfigWindow(_controller.State.Settings)
        {
            Owner = Window.GetWindow(this)
        };
        if (dlg.ShowDialog() == true)
        {
            _controller.State.Settings.LaunchTargets = dlg.ResultingTargets;
            await _controller.SaveOnlyAsync();
        }
    }

    private void OnAutoDetectGameClick(object sender, RoutedEventArgs e)
    {
        var detected = PathDetector.DetectSkyrimPath();
        if (!string.IsNullOrWhiteSpace(detected))
            TxtGamePath.Text = detected;
        else
            MessageBox.Show("Could not auto-detect Skyrim Special Edition installation.", "Auto-Detect", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void OnBrowseGameClick(object sender, RoutedEventArgs e) => BrowseFolder(TxtGamePath, "Select Skyrim Special Edition Folder");
    private void OnBrowseStagingClick(object sender, RoutedEventArgs e) => BrowseFolder(TxtStagingPath, "Select Staging Folder");
    private void OnBrowseDownloadsClick(object sender, RoutedEventArgs e) => BrowseFolder(TxtDownloadsPath, "Select Downloads Folder");
    private void OnBrowseAppDataClick(object sender, RoutedEventArgs e) => BrowseFolder(TxtAppDataPath, "Select Skyrim AppData Local Folder");
    private void OnBrowseMyGamesClick(object sender, RoutedEventArgs e) => BrowseFolder(TxtMyGamesPath, "Select My Games Skyrim Folder");

    private void OnBrowseLootExeClick(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Title = "Select LOOT.exe", Filter = "Executable (*.exe)|*.exe" };
        if (dlg.ShowDialog() == true)
            TxtLootExe.Text = dlg.FileName;
    }

    private static void BrowseFolder(Wpf.Ui.Controls.TextBox target, string title)
    {
        var dlg = new OpenFolderDialog { Title = title };
        if (dlg.ShowDialog() == true)
            target.Text = dlg.FolderName;
    }

    private async void OnValidateNexusKeyClick(object sender, RoutedEventArgs e)
    {
        var key = PwdNexusKey.Password.Trim();
        if (string.IsNullOrWhiteSpace(key))
        {
            TxtNexusStatus.Text = "Enter an API key first.";
            return;
        }

        try
        {
            using var client = new NexusModsClient();
            var (valid, user, premium) = await client.ValidateApiKeyAsync(key);
            if (valid)
            {
                _controller.State.Settings.NexusApiKey = key;
                await _controller.SaveOnlyAsync();
                TxtNexusStatus.Text = $"Saved & authenticated as {user} ({(premium ? "Premium" : "Standard")}).";
            }
            else
            {
                TxtNexusStatus.Text = "API key rejected by Nexus Mods (try your Personal API Key from Site Preferences → API Keys).";
            }
        }
        catch (Exception ex)
        {
            TxtNexusStatus.Text = $"Validation error: {ex.Message}";
        }
    }

    private void OnRegisterNxmClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exe))
                return;
            AppController.RegisterNxmProtocolHandler(exe);
            TxtNexusStatus.Text = "Registered nxm:// handler for current Windows user.";
        }
        catch (Exception ex)
        {
            TxtNexusStatus.Text = $"Registration failed: {ex.Message}";
        }
    }

    private void OnCopyMcpConfigClick(object sender, RoutedEventArgs e)
    {
        Clipboard.SetText(TxtMcpConfig.Text);
        TxtMcpStatus.Text = "MCP JSON configuration copied to clipboard.";
    }

    private async void OnTestMcpClick(object sender, RoutedEventArgs e)
    {
        var mcpExe = ResolveMcpExecutablePath();
        if (mcpExe == null)
        {
            TxtMcpStatus.Text = "Skylight.Mcp.exe not found yet. Build the solution first.";
            return;
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = mcpExe,
                Arguments = $"--state \"{PathDetector.DefaultStateFilePath}\"",
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var proc = Process.Start(psi)!;
            await proc.StandardInput.WriteLineAsync("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{}}");
            await proc.StandardInput.WriteLineAsync("{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/list\",\"params\":{}}");
            proc.StandardInput.Close();

            var initLine = await proc.StandardOutput.ReadLineAsync();
            var toolsLine = await proc.StandardOutput.ReadLineAsync();
            await proc.WaitForExitAsync();

            var toolsDoc = JsonNode.Parse(toolsLine ?? "{}")?["result"]?["tools"]?.AsArray();
            TxtMcpStatus.Text = $"MCP server verified! Response from {Path.GetFileName(mcpExe)}: {toolsDoc?.Count ?? 0} tools exposed.";
            UpdateMcpConfigSnippet();
        }
        catch (Exception ex)
        {
            TxtMcpStatus.Text = $"MCP test failed: {ex.Message}";
        }
    }
}
