using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Skylight.App.Services;
using Skylight.Core.Services;

namespace Skylight.App.Views;

public sealed class LogSourceRow
{
    public LogSourceInfo Info { get; }
    public string Name => Info.Name;
    public string Category => Info.Category;
    public string Summary => $"{Info.SizeBytes / 1024.0:N1} KB | {Info.ErrorCount} err, {Info.WarningCount} warn";
    public LogSourceRow(LogSourceInfo info) => Info = info;
}

public sealed class LogLineRow
{
    public string Formatted { get; }
    public Brush ColorBrush { get; }

    public LogLineRow(LogLineEntry entry)
    {
        Formatted = $"{entry.LineNumber,5}: {entry.Text}";
        bool isLight = ThemeManager.CurrentTheme.IsLight;
        ColorBrush = entry.Severity switch
        {
            "Error" => new SolidColorBrush(isLight ? Color.FromRgb(185, 28, 28) : Color.FromRgb(255, 135, 145)),
            "Warning" => new SolidColorBrush(isLight ? Color.FromRgb(180, 83, 9) : Color.FromRgb(255, 216, 110)),
            _ => new SolidColorBrush(isLight ? Color.FromRgb(30, 41, 59) : Color.FromRgb(215, 222, 232))
        };
    }
}

public partial class LogsPage : UserControl
{
    private readonly AppController _controller;

    public LogsPage(AppController controller)
    {
        _controller = controller;
        InitializeComponent();
        _controller.StateChanged += () => _ = RefreshLogListAsync();
        ThemeManager.ThemeChanged += _ => Dispatcher.InvokeAsync(() => LoadSelectedLogLinesAsync());
        _ = RefreshLogListAsync();
    }

    private void OnPageSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (ColLogFiles != null)
            ColLogFiles.Width = new GridLength(e.NewSize.Width < 740 ? 195 : 260);
    }

    public async Task RefreshLogListAsync()
    {
        await _controller.RefreshLogsOnlyAsync();
        var prevPath = (LstLogFiles.SelectedItem as LogSourceRow)?.Info.FullPath;
        var rows = _controller.Logs.Select(l => new LogSourceRow(l)).ToList();
        LstLogFiles.ItemsSource = rows;

        if (prevPath != null)
            LstLogFiles.SelectedItem = rows.FirstOrDefault(r => r.Info.FullPath == prevPath);
        else if (rows.Count > 0)
            LstLogFiles.SelectedIndex = 0;

        await LoadSelectedLogLinesAsync();
    }

    private async Task LoadSelectedLogLinesAsync()
    {
        if (LstLogFiles == null || LstLogLines == null || CmbSeverity == null || TxtSearch == null)
            return;

        if (LstLogFiles.SelectedItem is not LogSourceRow row)
        {
            LstLogLines.ItemsSource = Array.Empty<LogLineRow>();
            return;
        }

        var sev = (CmbSeverity.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "All";
        var search = TxtSearch.Text;
        var entries = await _controller.ReadLogAsync(row.Info.FullPath, tailLines: 800, search: search, severity: sev);
        LstLogLines.ItemsSource = entries.Select(e => new LogLineRow(e)).ToList();
    }

    private async void OnRefreshClick(object sender, RoutedEventArgs e)
    {
        await RefreshLogListAsync();
    }

    private async void OnLogSelected(object sender, SelectionChangedEventArgs e) => await LoadSelectedLogLinesAsync();
    private async void OnFilterChanged(object sender, TextChangedEventArgs e) => await LoadSelectedLogLinesAsync();
    private async void OnSeverityChanged(object sender, SelectionChangedEventArgs e)
    {
        if (LstLogFiles != null)
            await LoadSelectedLogLinesAsync();
    }

    private void OnOpenFolderClick(object sender, RoutedEventArgs e)
    {
        string? folder = (LstLogFiles.SelectedItem as LogSourceRow)?.Info.FullPath is { } fp
            ? Path.GetDirectoryName(fp)
            : _controller.State.Settings.SkylightLogsPath;

        if (!string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder))
            Process.Start(new ProcessStartInfo { FileName = folder, UseShellExecute = true });
    }

    private void OnCopyVisibleClick(object sender, RoutedEventArgs e)
    {
        if (LstLogLines.ItemsSource is IEnumerable<LogLineRow> lines)
        {
            Clipboard.SetText(string.Join(Environment.NewLine, lines.Select(l => l.Formatted)));
        }
    }
}
