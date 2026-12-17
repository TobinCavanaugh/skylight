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

public sealed class LogsView : PageCell
{
    private string? _selectedLogPath;
    private string _search = string.Empty;
    private string _severity = "All";
    private List<LogLineEntry> _allLines = new();
    private List<StartupDialogRecord> _startupDialogs = new();
    private double _splitRatio = 0.30;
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

        if (_selectedLogPath == null && ctrl.Logs.Count > 0)
            _selectedLogPath = ctrl.Logs[0].FullPath;
        var selectedSource = ctrl.Logs.FirstOrDefault(l => l.FullPath == _selectedLogPath);

        var logItems = ctrl.Logs.Select(l => new ListViewItem
        {
            Id = l.FullPath,
            Label = l.Name,
            Caption = $"{l.Category} · {l.SizeBytes / 1024.0:N1} KB" +
                      (l.ErrorCount > 0 ? $" · {l.ErrorCount} err" : string.Empty) +
                      (l.WarningCount > 0 ? $" · {l.WarningCount} warn" : string.Empty),
            Leading = new Container
            {
                DefaultStyle = new Style
                {
                    Width = 8,
                    Height = 8,
                    BorderRadius = p.Radius(4),
                    FlexShrink = 0,
                    BackgroundColor = l.ErrorCount > 0 ? p.Loss : (l.WarningCount > 0 ? p.Warning : p.ReadyGreen)
                }
            }
        }).ToList();

        int errCount = _allLines.Count(l => l.Severity == "Error");
        int warnCount = _allLines.Count(l => l.Severity == "Warning");
        int infoCount = _allLines.Count(l => l.Severity == "Info");
        int allCount = _allLines.Count;

        var filtered = _allLines
            .Where(l => _severity == "All" || l.Severity.Equals(_severity, StringComparison.OrdinalIgnoreCase))
            .Where(l => string.IsNullOrWhiteSpace(_search) || l.Text.Contains(_search, StringComparison.OrdinalIgnoreCase))
            .ToList();

        var lineItems = filtered.Select((ln, i) => new ListViewItem
        {
            Id = $"ln-{ln.LineNumber}-{i}",
            Label = $"{ln.LineNumber,5}: {ln.Text}",
            Leading = new Container
            {
                DefaultStyle = new Style
                {
                    Width = 4,
                    Height = 16,
                    BorderRadius = p.Radius(2),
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
                BorderRadius = p.Radius(10),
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
                    Style = SkylightUi.FramelessList(),
                    OnSelect = (Action<string?>)(path =>
                    {
                        _selectedLogPath = path;
                        _severity = "All";
                        _ = LoadLinesAsync();
                    })
                }
            ]
        };

        var severityChips = new List<Blob>
        {
            SeverityChip(p, "All", "All", allCount),
            SeverityChip(p, "Error", "Errors", errCount),
            SeverityChip(p, "Warning", "Warnings", warnCount),
            SeverityChip(p, "Info", "Info", infoCount)
        };

        Blob rightPane = new Container
        {
            DefaultStyle = new Style
            {
                BackgroundColor = p.Card,
                BorderColor = p.Border,
                BorderWidth = 1,
                BorderRadius = p.Radius(10),
                Padding = new Edges(10),
                Width = Length.Percent(100),
                Height = Length.Percent(100)
            },
            Children =
            [
                new Column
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
                                .. severityChips,
                                SkylightUi.Tip(
                                    new TextField
                                    {
                                        AccessibilityName = "Search log",
                                        Value = _search,
                                        Placeholder = $"Search {selectedSource?.Name ?? "log"}…",
                                        Clearable = true,
                                        Density = Density.Compact,
                                        Style = new Style { Width = Length.Percent(100) },
                                        OnChange = (Action<string>)(v => { _search = v; Rebuild(); })
                                    },
                                    "Filter visible lines in the selected log file",
                                    wrapperStyle: new Style { Flex = 1, MinWidth = 140 })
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
                                BorderRadius = p.Radius(8),
                                Padding = 4
                            },
                            Children = filtered.Count == 0
                                ? new Blob[]
                                {
                                    new EmptyState
                                    {
                                        Title = "No lines match this filter.",
                                        Description = "Change the severity chip or clear the search.",
                                        Action = new ActionButton("Clear filter", (Action)(() => { _search = string.Empty; _severity = "All"; Rebuild(); }), ButtonVariant.Outline) { Density = Density.Compact }
                                    }
                                }
                                : new Blob[]
                                {
                                    new ListView
                                    {
                                        Items = lineItems,
                                        SelectionMode = SelectionMode.None,
                                        Density = Density.Compact,
                                        RowStyle = new Style { FontFamily = "Consolas", FontSize = 12 },
                                        Style = SkylightUi.FramelessList()
                                    }
                                }
                        },
                        new Row
                        {
                            Gap = 10,
                            AlignItems = AlignItems.Center,
                            Width = Length.Percent(100),
                            Children =
                            [
                                new Text { Content = selectedSource?.Name ?? "No log selected", FontSize = 11, FontFamily = "Consolas", Color = p.TextPrimary, TextWrap = TextWrap.NoWrap, TextMaxLines = 1, TextTrimming = TextTrimming.Ellipsis },
                                new Text { Content = $"Showing {filtered.Count} of {allCount} lines", FontSize = 11, Color = p.TextSecondary, TextWrap = TextWrap.NoWrap, TextMaxLines = 1 },
                                SkylightUi.Spacer(),
                                new Text { Content = $"Errors {errCount}", FontSize = 11, FontWeight = 600, Color = errCount > 0 ? p.Loss : p.TextSecondary, TextWrap = TextWrap.NoWrap, TextMaxLines = 1 },
                                new Text { Content = $"Warnings {warnCount}", FontSize = 11, FontWeight = 600, Color = warnCount > 0 ? p.Warning : p.TextSecondary, TextWrap = TextWrap.NoWrap, TextMaxLines = 1 }
                            ]
                        }
                    ]
                }
            ]
        };

        var rootChildren = new List<Blob>
        {
            SkylightUi.PageHeader(
                p,
                "Logs & Crashes",
                "Read SKSE64, SKSE plugin, Papyrus, Crash Logger and Skylight audit logs. Filter by severity and search text.",
                $"{ctrl.Logs.Count} sources",
                SkylightUi.Tip(
                    new ActionButton("Refresh", (Action)(() => _ = RefreshLogsAsync()), ButtonVariant.Outline)
                    {
                        Leading = SkylightIcons.Refresh(p.TextPrimary, 13),
                        Density = Density.Compact
                    },
                    "Rescan SKSE64, Papyrus, CrashLogger, and Skylight log folders"),
                SkylightUi.Tip(
                    new ActionButton("Copy", (Action)CopyCurrentLog, ButtonVariant.Outline)
                    {
                        Density = Density.Compact
                    },
                    "Copy the filtered log lines to the clipboard"),
                SkylightUi.Tip(
                    new ActionButton("Open Folder", (Action)OpenFolder, ButtonVariant.Outline) { Density = Density.Compact },
                    "Open the directory containing the selected log file"))
        };

        var latestDialog = _startupDialogs.OrderByDescending(d => d.CapturedAtUtc).FirstOrDefault();
        if (latestDialog != null)
        {
            rootChildren.Add(new Container
            {
                DefaultStyle = new Style
                {
                    Width = Length.Percent(100),
                    Padding = new Edges(9, 11),
                    BackgroundColor = p.Warning.WithAlpha(0.10),
                    BorderColor = p.Warning.WithAlpha(0.45),
                    BorderWidth = 1,
                    BorderRadius = p.Radius(10)
                },
                Children =
                [
                    new Row
                    {
                        Gap = 10,
                        AlignItems = AlignItems.Center,
                        Width = Length.Percent(100),
                        Children =
                        [
                            SkylightIcons.Info(p.Warning, 16),
                            new Column
                            {
                                Flex = 1,
                                MinWidth = 0,
                                Gap = 1,
                                Children =
                                [
                                    new Text { Content = $"Startup dialog captured: {latestDialog.Title}", FontSize = 12.5, FontWeight = 700, Color = p.TextPrimary, TextWrap = TextWrap.NoWrap, TextMaxLines = 1, TextTrimming = TextTrimming.Ellipsis },
                                    new Text { Content = $"{latestDialog.Message} — update the plugin or remove it from Data\\SKSE\\Plugins.", FontSize = 11.5, Color = p.TextSecondary, TextWrap = TextWrap.Wrap, TextMaxLines = 2, TextTrimming = TextTrimming.Ellipsis }
                                ]
                            },
                            new ActionButton("Open Mods", (Action)(() => ui.NavigateTo("mods")), ButtonVariant.Outline) { Density = Density.Compact }
                        ]
                    }
                ]
            });
        }

        rootChildren.Add(new Container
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
                    MinimumSecond = 280,
                    OnChange = (Action<double>)(r => { _splitRatio = r; Rebuild(); }),
                    Style = new Style { Width = Length.Percent(100), Height = Length.Percent(100) }
                }
            ]
        });

        return new Column
        {
            Width = Length.Percent(100),
            Height = Length.Percent(100),
            Padding = new Edges(16, 16, 12, 16),
            Gap = 10,
            Children = rootChildren
        };
    }

    private Blob SeverityChip(SkylightThemePalette p, string id, string label, int count)
    {
        bool active = _severity == id;
        var captured = id;
        return SkylightUi.Press(new Container
        {
            DefaultStyle = new Style
            {
                Height = 26,
                Padding = new Edges(0, 9),
                BorderRadius = p.Radius(13),
                BackgroundColor = active ? p.Accent.WithAlpha(0.18) : Color.Transparent,
                BorderColor = active ? p.Accent.WithAlpha(0.45) : p.Border,
                BorderWidth = 1,
                Cursor = Cursor.Pointer,
                FlexDirection = FlexDirection.Row, AlignItems = AlignItems.Center
            },
            HoverStyle = active ? null : new Style { BackgroundColor = p.Hover },
            OnClick = (Action)(() => { _severity = captured; Rebuild(); }),
            Children =
            [
                new Row
                {
                    Gap = 5,
                    AlignItems = AlignItems.Center,
                    Children =
                    [
                        new Text { Content = label, FontSize = 11.5, FontWeight = 600, Color = active ? p.TextPrimary : p.TextSecondary, TextWrap = TextWrap.NoWrap, TextMaxLines = 1 },
                        new Text { Content = count.ToString(), FontSize = 11, FontWeight = 500, Color = p.TextSecondary.WithAlpha(0.75), TextWrap = TextWrap.NoWrap, TextMaxLines = 1 }
                    ]
                }
            ]
        }, $"{label}, {count}", active);
    }

    private async Task RefreshLogsAsync()
    {
        await Props.Controller.RefreshLogsOnlyAsync();
        _startupDialogs = StartupDiagnosticsService.ReadStartupDialogs(Props.Controller.State.Settings);
        if (_selectedLogPath == null && Props.Controller.Logs.Count > 0)
            _selectedLogPath = Props.Controller.Logs[0].FullPath;
        await LoadLinesAsync();
    }

    private async Task LoadLinesAsync()
    {
        if (string.IsNullOrWhiteSpace(_selectedLogPath) || !File.Exists(_selectedLogPath))
        {
            _allLines = new List<LogLineEntry>();
        }
        else
        {
            _allLines = await Props.Controller.ReadLogAsync(_selectedLogPath, tailLines: 2000);
        }
        Props.MainWindow.Post(Rebuild);
    }

    private void CopyCurrentLog()
    {
        var lines = _allLines
            .Where(l => _severity == "All" || l.Severity.Equals(_severity, StringComparison.OrdinalIgnoreCase))
            .Where(l => string.IsNullOrWhiteSpace(_search) || l.Text.Contains(_search, StringComparison.OrdinalIgnoreCase));
        var text = string.Join(Environment.NewLine, lines.Select(l => $"{l.LineNumber,5}: [{l.Severity.ToUpperInvariant()}] {l.Text}"));
        Props.CopyToClipboard(text);
        Props.ShowToast("Copied log lines", $"{lines.Count()} lines copied to clipboard.", Tone.Info);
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
