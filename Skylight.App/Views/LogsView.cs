using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Goo;
using Goo.Widgets;
using Skylight.App.Services;
using Skylight.Core.Services;

namespace Skylight.App.Views;

public sealed class LogsView : Cell<GooUiContext>
{
    private string? _selectedLogPath;
    private string _search = string.Empty;
    private string _severity = "All";
    private List<LogLineEntry> _lines = new();
    private double _splitRatio = 0.28;
    private bool _initialLoaded;

    protected override Blob Build()
    {
        var ui = Props;
        var ctrl = ui.Controller;
        var p = GooThemeService.Current;

        if (!_initialLoaded)
        {
            _initialLoaded = true;
            _ = RefreshLogsAsync();
        }

        var logItems = ctrl.Logs.Select(l => new ListViewItem
        {
            Id = l.FullPath,
            Label = l.Name,
            Caption = $"{l.Category} • {l.SizeBytes / 1024.0:N1} KB • {l.ErrorCount} err, {l.WarningCount} warn",
            Leading = new Badge
            {
                Content = l.Category,
                Tone = l.ErrorCount > 0 ? Tone.Danger : (l.WarningCount > 0 ? Tone.Warning : Tone.Info)
            }
        }).ToList();

        var lineItems = _lines.Select((ln, i) => new ListViewItem
        {
            Id = $"ln-{ln.LineNumber}-{i}",
            Label = $"{ln.LineNumber,5}: {ln.Text}",
            Leading = new Container
            {
                DefaultStyle = new Style
                {
                    Width = 4,
                    Height = 16,
                    BorderRadius = 2,
                    BackgroundColor = ln.Severity switch
                    {
                        "Error" => p.Loss,
                        "Warning" => p.Warning,
                        _ => p.TextSecondary.WithAlpha(0.35)
                    }
                }
            }
        }).ToList();

        Blob leftPane = new Container
        {
            DefaultStyle = new Style
            {
                BackgroundColor = p.Card,
                BorderColor = p.Border,
                BorderWidth = 1,
                BorderRadius = 8,
                Padding = 4,
                Width = Length.Percent(100),
                Height = Length.Percent(100)
            },
            Children =
            [
                new ListView
                {
                    Items = logItems,
                    SelectedId = _selectedLogPath,
                    SelectionMode = SelectionMode.Single,
                    Density = Density.Compact,
                    RowHeight = 46,
                    Style = new Style { Width = Length.Percent(100), Height = Length.Percent(100) },
                    OnSelect = (Action<string?>)(path =>
                    {
                        _selectedLogPath = path;
                        _ = LoadLinesAsync();
                    })
                }
            ]
        };

        Blob rightPane = new Column
        {
            Gap = 8,
            Width = Length.Percent(100),
            Height = Length.Percent(100),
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
                        SkylightUi.Tip(
                            new TextField
                            {
                                Value = _search,
                                Placeholder = "Filter log lines...",
                                Clearable = true,
                                Density = Density.Compact,
                                Style = new Style { Flex = 1, MinWidth = 140 },
                                OnChange = (Action<string>)(v => { _search = v; _ = LoadLinesAsync(); })
                            },
                            "Filter visible lines in the selected log file",
                            wrapperStyle: new Style { Flex = 1, MinWidth = 140 }),
                        SkylightUi.Tip(
                            new ComboBox
                            {
                                SelectedId = _severity,
                                Density = Density.Compact,
                                Style = new Style { Width = 120 },
                                Items = [new("All", "All"), new("Error", "Error"), new("Warning", "Warning"), new("Info", "Info")],
                                OnSelect = (Action<string>)(s => { _severity = s; _ = LoadLinesAsync(); })
                            },
                            "Filter lines by severity level (Error / Warning / Info)"),
                        SkylightUi.Tip(
                            new ActionButton("Copy Visible", (Action)CopyVisible, ButtonVariant.Outline) { Density = Density.Compact },
                            "Copy filtered log lines to clipboard for troubleshooting or AI inspection")
                    ]
                },
                new Container
                {
                    DefaultStyle = new Style
                    {
                        Flex = 1,
                        MinHeight = 140,
                        Width = Length.Percent(100),
                        BackgroundColor = p.Console,
                        BorderColor = p.Border,
                        BorderWidth = 1,
                        BorderRadius = 8,
                        Padding = 4
                    },
                    Children =
                    [
                        new ListView
                        {
                            Items = lineItems,
                            SelectionMode = SelectionMode.None,
                            Density = Density.Compact,
                            RowStyle = new Style { FontFamily = "Consolas", FontSize = 12 },
                            Style = new Style { Width = Length.Percent(100), Height = Length.Percent(100) }
                        }
                    ]
                }
            ]
        };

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
                    "Logs & Crash Diagnostics",
                    "SKSE64, Papyrus script logs, CrashLogger dumps, and Skylight audit trail.",
                    $"{ctrl.Logs.Count} logs",
                    SkylightUi.Tip(
                        new ActionButton("Refresh", (Action)(() => _ = RefreshLogsAsync()), ButtonVariant.Outline) { Density = Density.Compact },
                        "Rescan SKSE64, Papyrus, CrashLogger, and Skylight log folders"),
                    SkylightUi.Tip(
                        new ActionButton("Open Folder", (Action)OpenFolder, ButtonVariant.Outline) { Density = Density.Compact },
                        "Open the directory containing the selected log file")),

                new Container
                {
                    DefaultStyle = new Style { Flex = 1, MinHeight = 200, Width = Length.Percent(100) },
                    Children =
                    [
                        new SplitPane
                        {
                            First = leftPane,
                            Second = rightPane,
                            Value = _splitRatio,
                            MinimumFirst = 170,
                            MinimumSecond = 260,
                            OnChange = (Action<double>)(r => { _splitRatio = r; Rebuild(); }),
                            Style = new Style { Width = Length.Percent(100), Height = Length.Percent(100) }
                        }
                    ]
                }
            ]
        };
    }

    private async Task RefreshLogsAsync()
    {
        await Props.Controller.RefreshLogsOnlyAsync();
        if (_selectedLogPath == null && Props.Controller.Logs.Count > 0)
            _selectedLogPath = Props.Controller.Logs[0].FullPath;
        await LoadLinesAsync();
    }

    private async Task LoadLinesAsync()
    {
        if (string.IsNullOrWhiteSpace(_selectedLogPath) || !File.Exists(_selectedLogPath))
        {
            _lines = new List<LogLineEntry>();
        }
        else
        {
            var sev = _severity == "All" ? null : _severity;
            _lines = await Props.Controller.ReadLogAsync(_selectedLogPath, tailLines: 1500, severity: sev, search: _search);
        }
        Props.MainWindow.Post(Rebuild);
    }

    private void CopyVisible()
    {
        var text = string.Join(Environment.NewLine, _lines.Select(l => $"{l.LineNumber,5}: {l.Text}"));
        Props.CopyToClipboard(text);
        Props.ShowToast("Copied log lines", $"{_lines.Count} lines copied to clipboard.", Tone.Info);
    }

    private void OpenFolder()
    {
        var dir = string.IsNullOrWhiteSpace(_selectedLogPath)
            ? Props.Controller.State.Settings.SkylightLogsPath
            : Path.GetDirectoryName(_selectedLogPath);
        if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
            Process.Start(new ProcessStartInfo { FileName = dir, UseShellExecute = true });
    }
}
