using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Goo;
using Goo.Widgets;
using Skylight.App.Services;
using Skylight.Core.Models;
using Skylight.Core.Services;

namespace Skylight.App.Views;

public sealed record SearchModRow(long ModId, string Name, long Endorsements, NexusModInfo Raw);

public sealed record ModFileRow(long FileId, string Name, string CategoryName, string Version, string SizeDisplay, NexusModFileInfo Raw);

public sealed record QueueRow(string Id, string Status, string ModName, long ModId, long FileId, string Category, string Details, QueuedNexusDownload Raw);

public sealed class NexusView : PageCell
{
    private string _lookupText = string.Empty;
    private string _nxmText = string.Empty;
    private string _statusText = string.Empty;
    private bool _searching;
    private string? _searchError;
    private string? _lastSearch;
    private bool _loadingFiles;
    private string? _filesError;
    private double _progress;
    private long? _selectedModId;
    private string _selectedModTitle = "Files";
    private long? _selectedFileId;

    private List<SearchModRow> _searchRows = new();
    private List<ModFileRow> _fileRows = new();

    protected override Blob Build()
    {
        var ui = Props;
        var ctrl = ui.Controller;
        var p = GooThemeService.Current;

        var queueRows = ctrl.State.DownloadQueue
            .Select(q => new QueueRow(q.Id, q.Status, q.ModName, q.ModId, q.FileId, q.Category ?? "General", q.ErrorMessage ?? string.Empty, q))
            .ToList();

        int pending = queueRows.Count(q => q.Status is "Pending" or "Downloading" or "Installing");

        double winW = ui.MainWindow.NativeWidth > 0 ? ui.MainWindow.NativeWidth : 1280;
        bool narrow = winW < 1000;

        Blob resultsCard = BuildResultsCard(ui, p);
        Blob filesCard = BuildFilesCard(ui, p);
        Blob queueCard = BuildQueueCard(ui, p, queueRows);

        Blob body = narrow
            ? new Column
            {
                Gap = 10,
                Width = Length.Percent(100),
                Children =
                [
                    new Container { DefaultStyle = new Style { Height = 320, Width = Length.Percent(100) }, Children = [resultsCard] },
                    new Container { DefaultStyle = new Style { Height = 260, Width = Length.Percent(100) }, Children = [filesCard] },
                    new Container { DefaultStyle = new Style { Height = 260, Width = Length.Percent(100) }, Children = [queueCard] }
                ]
            }
            : new Row
            {
                Gap = 12,
                Width = Length.Percent(100),
                Height = Length.Percent(100),
                Children =
                [
                    new Container
                    {
                        DefaultStyle = new Style { Flex = 1.15, MinWidth = 0, Height = Length.Percent(100) },
                        Children = [resultsCard]
                    },
                    new Column
                    {
                        Flex = 0.85,
                        MinWidth = 300,
                        Height = Length.Percent(100),
                        Gap = 12,
                        Children =
                        [
                            new Container { DefaultStyle = new Style { Flex = 0.95, MinHeight = 0, Width = Length.Percent(100) }, Children = [filesCard] },
                            new Container { DefaultStyle = new Style { Flex = 1.05, MinHeight = 0, Width = Length.Percent(100) }, Children = [queueCard] }
                        ]
                    }
                ]
            };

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
                    "Nexus Mods",
                    "Premium accounts install directly. Free accounts queue files and download them in the Mini-Browser.",
                    pending > 0 ? $"{pending} in queue" : "Queue clear",
                    SkylightUi.Tip(
                        new ActionButton("Open Mini-Browser Queue", (Action)(() => ui.LaunchMiniBrowser()), ButtonVariant.Primary)
                        {
                            Leading = SkylightIcons.External(p.OnAccent, 13),
                            Density = Density.Compact
                        },
                        "Launch Skylight's built-in browser and work through the queue")),

                new Container
                {
                    DefaultStyle = GooThemeService.ToolbarStyle(p),
                    Width = Length.Percent(100),
                    Children =
                    [
                        new Row
                        {
                            Gap = 8,
                            AlignItems = AlignItems.Center,
                            Width = Length.Percent(100),
                            Children =
                            [
                                SkylightUi.Tip(
                                    new TextField
                                    {
                                        AccessibilityName = "Nexus download link",
                                        Value = _nxmText,
                                        Placeholder = "nxm://skyrimspecialedition/mods/3863/files/… — paste a Nexus download link",
                                        Clearable = true,
                                        Density = Density.Compact,
                                        Style = new Style { Width = Length.Percent(100) },
                                        OnChange = (Action<string>)(v => { _nxmText = v; Rebuild(); }),
                                        OnSubmit = (Action<string>)(txt => { _ = ProcessNxmUriAsync(txt.Trim()); })
                                    },
                                    "Paste a Mod Manager Download nxm:// URI to download and install directly",
                                    wrapperStyle: new Style { Flex = 1, MinWidth = 140 }),
                                SkylightUi.Tip(
                                    new ActionButton("Install from link", (Action)(() => _ = ProcessNxmUriAsync(_nxmText.Trim())), ButtonVariant.Outline)
                                    {
                                        Leading = SkylightIcons.Bolt(p.TextPrimary, 13),
                                        Density = Density.Compact
                                    },
                                    "Resolve, download, and install the pasted nxm:// link")
                            ]
                        }
                    ]
                },

                new Container
                {
                    DefaultStyle = new Style { Flex = 1, MinHeight = 200, Width = Length.Percent(100), OverflowY = narrow ? Overflow.Scroll : Overflow.Visible },
                    Children = [body]
                },

                new Row
                {
                    Gap = 10,
                    AlignItems = AlignItems.Center,
                    Width = Length.Percent(100),
                    Children =
                    [
                        new Text { Content = _statusText, FontSize = 11.5, Color = p.TextSecondary, Flex = 1, MinWidth = 0, TextTrimming = TextTrimming.Ellipsis },
                        new Container
                        {
                            DefaultStyle = new Style { Width = 150 },
                            Children = _progress is <= 0 or >= 100 ? [] : [new ProgressBar { Value = _progress, Tone = Tone.Info, Style = new Style { Width = Length.Percent(100) } }]
                        }
                    ]
                }
            ]
        };
    }

    private Blob BuildResultsCard(GooUiContext ui, SkylightThemePalette p)
    {
        var listChildren = new List<Blob>();
        if (_searchRows.Count == 0)
        {
            listChildren.Add(new Container
            {
                DefaultStyle = new Style { Padding = new Edges(18, 10), Width = Length.Percent(100) },
                Children =
                [
                    _searching
                        ? new EmptyState { Title = "Searching Nexus Mods…", Description = $"Looking for \"{_lastSearch}\"." }
                        : _searchError != null
                        ? new EmptyState
                        {
                            Title = "Search failed.",
                            Description = $"Check your connection, then try again.\n{_searchError}",
                            Action = new ActionButton("Try again", (Action)(() => _ = SearchOrFetchAsync()), ButtonVariant.Outline) { Density = Density.Compact }
                        }
                        : _lastSearch != null
                        ? new EmptyState { Title = $"No mods match \"{_lastSearch}\".", Description = "Try a shorter keyword, or paste the mod's Nexus page link." }
                        : new EmptyState { Title = "Find a mod.", Description = "Search by keyword, mod ID, or nexusmods.com link." }
                ]
            });
        }
        else
        {
            foreach (var row in _searchRows)
            {
                var captured = row;
                bool selected = _selectedModId == row.ModId;
                var avatarLetter = string.IsNullOrWhiteSpace(row.Name) ? "?" : row.Name.Trim()[..1].ToUpperInvariant();
                listChildren.Add(SkylightUi.Press(new Container
                {
                    DefaultStyle = new Style
                    {
                        Width = Length.Percent(100),
                        Padding = new Edges(8, 10),
                        BackgroundColor = selected ? p.Accent.WithAlpha(0.14) : p.Input,
                        BorderColor = selected ? p.Accent.WithAlpha(0.5) : p.SubtleBorder,
                        BorderWidth = 1,
                        BorderRadius = p.Radius(9),
                        Cursor = Cursor.Pointer
                    },
                    HoverStyle = new Style { BackgroundColor = selected ? p.Accent.WithAlpha(0.18) : p.Hover },
                    OnClick = (Action)(() => _ = LoadModFilesAsync(captured.ModId, captured.Name)),
                    Children =
                    [
                        new Row
                        {
                            Gap = 9,
                            AlignItems = AlignItems.Center,
                            Width = Length.Percent(100),
                            Children =
                            [
                                new Container
                                {
                                    DefaultStyle = new Style
                                    {
                                        Width = 30,
                                        Height = 30,
                                        BorderRadius = p.Radius(8),
                                        BackgroundColor = p.Accent.WithAlpha(0.18),
                                        AlignItems = AlignItems.Center,
                                        JustifyContent = JustifyContent.Center,
                                        FlexShrink = 0
                                    },
                                    Children = [new Text { Content = avatarLetter, FontSize = 12, FontWeight = 700, Color = p.AccentText }]
                                },
                                new Column
                                {
                                    Flex = 1,
                                    MinWidth = 0,
                                    Gap = 1,
                                    Children =
                                    [
                                        new Text { Content = row.Name, FontSize = 12.5, FontWeight = 600, Color = p.TextPrimary, TextWrap = TextWrap.NoWrap, TextMaxLines = 1, TextTrimming = TextTrimming.Ellipsis },
                                        new Text
                                        {
                                            Content = $"Mod #{row.ModId} · {row.Endorsements:N0} endorsements",
                                            FontSize = 11,
                                            Color = p.TextSecondary,
                                            TextWrap = TextWrap.NoWrap,
                                            TextMaxLines = 1,
                                            TextTrimming = TextTrimming.Ellipsis
                                        }
                                    ]
                                },
                                new Text { Content = "View files", FontSize = 11, FontWeight = 600, Color = p.AccentText, TextWrap = TextWrap.NoWrap, TextMaxLines = 1 }
                            ]
                        }
                    ]
                }, $"View files for {row.Name}", selected));
            }
        }

        return new Container
        {
            DefaultStyle = GooThemeService.CardStyle(p, new Edges(12)),
            Width = Length.Percent(100),
            Height = Length.Percent(100),
            Children =
            [
                new Column
                {
                    Gap = 8,
                    Width = Length.Percent(100),
                    Height = Length.Percent(100),
                    Children =
                    [
                        new Column
                        {
                            Gap = 1,
                            Children =
                            [
                                new Text { Content = "Search Results", FontSize = 14, FontWeight = 600, Color = p.TextPrimary },
                                new Text { Content = "Works with free accounts", FontSize = 11, Color = p.TextSecondary }
                            ]
                        },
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
                                        AccessibilityName = "Search Nexus Mods",
                                        Value = _lookupText,
                                        Placeholder = "Search mods — e.g. grass, weather, SkyUI… or Mod ID / URL",
                                        Clearable = true,
                                        Density = Density.Compact,
                                        Style = new Style { Width = Length.Percent(100) },
                                        OnChange = (Action<string>)(v => { _lookupText = v; Rebuild(); }),
                                        OnSubmit = (Action<string>)(txt => { _ = SearchOrFetchAsync(); })
                                    },
                                    "Enter a search keyword, numeric Nexus Mod ID, or nexusmods.com URL",
                                    wrapperStyle: new Style { Flex = 1, MinWidth = 120 }),
                                new ActionButton("Search", (Action)(() => _ = SearchOrFetchAsync()), ButtonVariant.Outline) { Density = Density.Compact }
                            ]
                        },
                        new Container
                        {
                            DefaultStyle = new Style { Flex = 1, MinHeight = 80, Width = Length.Percent(100), OverflowY = Overflow.Scroll },
                            Children =
                            [
                                new Column { Gap = 5, Width = Length.Percent(100), Children = listChildren }
                            ]
                        }
                    ]
                }
            ]
        };
    }

    private Blob BuildFilesCard(GooUiContext ui, SkylightThemePalette p)
    {
        var children = new List<Blob>
        {
            new Row
            {
                Gap = 8,
                Width = Length.Percent(100),
                AlignItems = AlignItems.Center,
                Children =
                [
                    new Column
                    {
                        Flex = 1,
                        MinWidth = 0,
                        Gap = 1,
                        Children =
                        [
                            new Text { Content = _selectedModTitle, FontSize = 13.5, FontWeight = 600, Color = p.TextPrimary, TextWrap = TextWrap.NoWrap, TextMaxLines = 1, TextTrimming = TextTrimming.Ellipsis },
                            new Text { Content = _selectedModId == null ? "No mod selected" : $"Mod #{_selectedModId} · {SkylightUi.Count(_fileRows.Count, "file")}", FontSize = 11, Color = p.TextSecondary, TextWrap = TextWrap.NoWrap, TextMaxLines = 1, TextTrimming = TextTrimming.Ellipsis }
                        ]
                    },
                    SkylightUi.Tip(
                        new ActionButton("Mini-Browser", (Action)OpenSelectedInMiniBrowser, ButtonVariant.Outline) { Density = Density.Compact, Disabled = _selectedModId == null },
                        "Open this mod's Nexus page in the Mini-Browser")
                ]
            }
        };

        if (_fileRows.Count == 0)
        {
            children.Add(new Text
            {
                Content = _filesError ?? (_loadingFiles ? "Loading files…" : _selectedModId == null ? "Pick a search result to see its files." : "This mod has no files."),
                FontSize = 11.5,
                Color = p.TextSecondary,
                TextWrap = TextWrap.Wrap
            });
        }
        else
        {
            var fileRows = new List<Blob>();
            foreach (var f in _fileRows)
            {
                var file = f;
                bool isSelected = _selectedFileId == file.FileId;
                fileRows.Add(SkylightUi.Press(new Container
                {
                    DefaultStyle = new Style
                    {
                        Width = Length.Percent(100),
                        Padding = new Edges(6, 8),
                        BackgroundColor = isSelected ? p.Selection : p.Input,
                        BorderColor = isSelected ? p.Accent.WithAlpha(0.45) : p.SubtleBorder,
                        BorderWidth = 1,
                        BorderRadius = p.Radius(8),
                        Cursor = Cursor.Pointer
                    },
                    OnClick = (Action)(() => { _selectedFileId = file.FileId; Rebuild(); }),
                    Children =
                    [
                        new Row
                        {
                            Gap = 6,
                            AlignItems = AlignItems.Center,
                            Width = Length.Percent(100),
                            Children =
                            [
                                new Column
                                {
                                    Flex = 1,
                                    MinWidth = 0,
                                    Gap = 1,
                                    Children =
                                    [
                                        new Text { Content = file.Name, FontSize = 12, FontWeight = 600, Color = p.TextPrimary, TextWrap = TextWrap.NoWrap, TextMaxLines = 1, TextTrimming = TextTrimming.Ellipsis },
                                        new Text { Content = $"v{file.Version} · {file.SizeDisplay} · {file.CategoryName}", FontSize = 11, Color = p.TextSecondary, TextWrap = TextWrap.NoWrap, TextMaxLines = 1, TextTrimming = TextTrimming.Ellipsis }
                                    ]
                                },
                                SkylightUi.Tip(
                                    new ActionButton("Queue", (Action)(() => _ = AddFileToQueueAsync(file)), ButtonVariant.Outline) { Density = Density.Compact },
                                    "Add this file to the download queue (free accounts)"),
                                SkylightUi.Tip(
                                    new ActionButton("Direct", (Action)(() => _ = DownloadFileAsync(file)), ButtonVariant.Primary) { Density = Density.Compact },
                                    "Download and install immediately via API key (requires Nexus Premium)")
                            ]
                        }
                    ]
                }, file.Name, isSelected));
            }

            children.Add(new Container
            {
                DefaultStyle = new Style { Flex = 1, MinHeight = 60, Width = Length.Percent(100), OverflowY = Overflow.Scroll },
                Children = [new Column { Gap = 5, Width = Length.Percent(100), Children = fileRows }]
            });
        }

        return new Container
        {
            DefaultStyle = GooThemeService.CardStyle(p, new Edges(12)),
            Width = Length.Percent(100),
            Height = Length.Percent(100),
            Children = [new Column { Gap = 8, Width = Length.Percent(100), Height = Length.Percent(100), Children = children }]
        };
    }

    private Blob BuildQueueCard(GooUiContext ui, SkylightThemePalette p, List<QueueRow> queueRows)
    {
        var listChildren = new List<Blob>();
        if (queueRows.Count == 0)
        {
            listChildren.Add(new Container
            {
                DefaultStyle = new Style { Padding = new Edges(18, 10), Width = Length.Percent(100) },
                Children =
                [
                    new EmptyState
                    {
                        Title = "The queue is empty.",
                        Description = "Queue a file or open the Mini-Browser."
                    }
                ]
            });
        }
        else
        {
            foreach (var q in queueRows)
            {
                var item = q;
                var raw = item.Raw;
                var (badgeBg, badgeFg) = item.Status switch
                {
                    "Pending" => (p.Warning.WithAlpha(0.16), p.Warning),
                    "Downloading" or "Installing" => (p.DownloadBlue.WithAlpha(0.18), p.DownloadBlue),
                    "Completed" => (p.Win.WithAlpha(0.16), p.Win),
                    "Failed" => (p.Loss.WithAlpha(0.16), p.Loss),
                    _ => (p.Header, p.TextSecondary)
                };

                var rowChildren = new List<Blob>
                {
                    new Column
                    {
                        Flex = 1,
                        MinWidth = 0,
                        Gap = 1,
                        Children =
                        [
                            new Text { Content = string.IsNullOrWhiteSpace(item.ModName) ? $"Mod #{item.ModId}" : item.ModName, FontSize = 12, FontWeight = 600, Color = p.TextPrimary, TextWrap = TextWrap.NoWrap, TextMaxLines = 1, TextTrimming = TextTrimming.Ellipsis },
                            new Text
                            {
                                Content = $"#{item.ModId} · file {item.FileId}" + (item.Category != "General" ? $" · {item.Category}" : string.Empty) + (string.IsNullOrWhiteSpace(item.Details) ? string.Empty : $" · {item.Details}"),
                                FontSize = 11,
                                Color = p.TextSecondary,
                                TextWrap = TextWrap.NoWrap,
                                TextMaxLines = 1,
                                TextTrimming = TextTrimming.Ellipsis
                            }
                        ]
                    }
                };

                if (item.Status == "Pending")
                {
                    rowChildren.Add(SkylightUi.Tip(
                        new ActionButton("Install", (Action)(() => _ = InstallQueueItemAsync(raw)), ButtonVariant.Primary) { Density = Density.Compact },
                        "Download and install this queued file now"));
                    rowChildren.Add(SkylightUi.Tip(
                        new ActionButton("Skip", (Action)(() => _ = SetQueueStatusAsync(raw, "Skipped")), ButtonVariant.Outline) { Density = Density.Compact },
                        "Mark this queue item as skipped"));
                }
                else if (item.Status == "Failed")
                {
                    rowChildren.Add(SkylightUi.Tip(
                        new ActionButton("Retry", (Action)(() => _ = SetQueueStatusAsync(raw, "Pending")), ButtonVariant.Primary) { Density = Density.Compact },
                        "Return this failed item to Pending so you can install it again"));
                }

                listChildren.Add(new Container
                {
                    DefaultStyle = new Style
                    {
                        Width = Length.Percent(100),
                        Padding = new Edges(8, 9),
                        BackgroundColor = p.Input,
                        BorderColor = p.SubtleBorder,
                        BorderWidth = 1,
                        BorderRadius = p.Radius(9)
                    },
                    Children =
                    [
                        new Row
                        {
                            Gap = 8,
                            AlignItems = AlignItems.Center,
                            Width = Length.Percent(100),
                            Children =
                            [
                                new Container
                                {
                                    DefaultStyle = new Style
                                    {
                                        Padding = new Edges(2, 6),
                                        BackgroundColor = badgeBg,
                                        BorderRadius = p.Radius(5),
                                        FlexShrink = 0
                                    },
                                    Children =
                                    [
                                        new Text { Content = item.Status.ToUpperInvariant(), FontSize = 9.5, FontWeight = 700, Color = badgeFg, TextWrap = TextWrap.NoWrap, TextMaxLines = 1 }
                                    ]
                                },
                                .. rowChildren
                            ]
                        }
                    ]
                });
            }
        }

        return new Container
        {
            DefaultStyle = GooThemeService.CardStyle(p, new Edges(12)),
            Width = Length.Percent(100),
            Height = Length.Percent(100),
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
                            Gap = 8,
                            Width = Length.Percent(100),
                            AlignItems = AlignItems.Center,
                            Children =
                            [
                                new Column
                                {
                                    Flex = 1,
                                    MinWidth = 0,
                                    Gap = 1,
                                    Children =
                                    [
                                        new Text { Content = "Download Queue", FontSize = 14, FontWeight = 600, Color = p.TextPrimary },
                                        new Text { Content = "Files waiting to download or install", FontSize = 11, Color = p.TextSecondary }
                                    ]
                                },
                                new ActionButton("Refresh", (Action)(() => { _ = Props.Controller.ReloadFromDiskAsync(); }), ButtonVariant.Outline) { Density = Density.Compact }
                            ]
                        },
                        new Container
                        {
                            DefaultStyle = new Style { Flex = 1, MinHeight = 70, Width = Length.Percent(100), OverflowY = Overflow.Scroll },
                            Children = [new Column { Gap = 5, Width = Length.Percent(100), Children = listChildren }]
                        },
                        new Row
                        {
                            Gap = 6,
                            AlignItems = AlignItems.Center,
                            Width = Length.Percent(100),
                            Children =
                            [
                                new ActionButton("Clear completed", (Action)(() => _ = ClearCompletedAsync()), ButtonVariant.Outline) { Density = Density.Compact },
                                new ActionButton("Clear all", (Action)(() => _ = ClearAllAsync()), ButtonVariant.Ghost) { Density = Density.Compact },
                                SkylightUi.Spacer()
                            ]
                        }
                    ]
                }
            ]
        };
    }

    private async Task SearchOrFetchAsync()
    {
        var input = _lookupText.Trim();
        if (string.IsNullOrWhiteSpace(input))
            return;

        if (long.TryParse(input, out var id))
        {
            await LoadModFilesAsync(id, $"Mod #{id}");
            return;
        }

        var match = Regex.Match(input, @"/mods/(\d+)", RegexOptions.IgnoreCase);
        if (match.Success && long.TryParse(match.Groups[1].Value, out var urlId))
        {
            await LoadModFilesAsync(urlId, $"Mod #{urlId}");
            return;
        }

        _searching = true;
        _searchError = null;
        _lastSearch = input;
        _searchRows = new();
        _statusText = $"Searching Nexus Mods for '{input}'...";
        Rebuild();

        try
        {
            using var client = new NexusModsClient();
            var (hits, _) = await client.SearchModsAsync(input, Props.Controller.State.Settings.GameDomain, "endorsements", 25);
            _searching = false;
            _searchRows = hits.Select(h => new SearchModRow(h.ModId, h.Name, h.Endorsements, h)).ToList();
            _statusText = $"Found {hits.Count} mods matching '{input}'.";
            if (_searchRows.Count > 0)
                await LoadModFilesAsync(_searchRows[0].ModId, _searchRows[0].Name);
        }
        catch (Exception ex)
        {
            _searching = false;
            _searchError = ex.Message;
            _statusText = "Search failed.";
        }
        Props.MainWindow.Post(Rebuild);
    }

    private async Task LoadModFilesAsync(long modId, string fallbackName)
    {
        _selectedModId = modId;
        _selectedFileId = null;
        _loadingFiles = true;
        _filesError = null;
        _fileRows = new();
        _selectedModTitle = fallbackName;
        _statusText = $"Fetching files for Mod #{modId}...";
        Props.MainWindow.Post(Rebuild);

        try
        {
            var key = Props.Controller.State.Settings.NexusApiKey;
            using var client = new NexusModsClient();
            NexusModInfo info;
            List<NexusModFileInfo> files;
            if (!string.IsNullOrWhiteSpace(key))
            {
                info = await client.GetModInfoAsync(key, Props.Controller.State.Settings.GameDomain, modId);
                files = await client.GetModFilesAsync(key, Props.Controller.State.Settings.GameDomain, modId);
            }
            else
            {
                info = _searchRows.FirstOrDefault(r => r.ModId == modId)?.Raw
                       ?? new NexusModInfo { ModId = modId, Name = fallbackName, DomainName = Props.Controller.State.Settings.GameDomain };
                files = await client.GetModFilesGraphQlAsync(modId, Props.Controller.State.Settings.GameDomain);
            }

            _loadingFiles = false;
            _selectedModTitle = $"{info.Name} (#{info.ModId})";
            _fileRows = files
                .OrderByDescending(f => f.CategoryName == "MAIN")
                .ThenByDescending(f => f.FileId)
                .Select(f => new ModFileRow(f.FileId, f.Name, f.CategoryName, f.Version, $"{f.SizeInBytes / (1024.0 * 1024.0):N1} MB", f))
                .ToList();
            if (_fileRows.Count > 0)
                _selectedFileId = _fileRows[0].FileId;
            _statusText = $"Loaded {_fileRows.Count} files for {info.Name}.";
        }
        catch (Exception ex)
        {
            _selectedModTitle = fallbackName;
            _fileRows = new List<ModFileRow>();
            _loadingFiles = false;
            _filesError = $"Could not load files: {ex.Message}";
            _statusText = "Could not load files.";
        }
        Props.MainWindow.Post(Rebuild);
    }

    private async Task AddFileToQueueAsync(ModFileRow file)
    {
        if (_selectedModId == null)
            return;

        await Props.Controller.AddToDownloadQueueAsync(new QueuedNexusDownload
        {
            ModId = _selectedModId.Value,
            FileId = file.FileId,
            ModName = _selectedModTitle,
            FileName = file.Name,
            GameDomain = Props.Controller.State.Settings.GameDomain
        });
        _statusText = $"Queued {file.Name}. Click 'Open Mini-Browser Queue' to install.";
        Props.ShowToast("Added to queue", $"{_selectedModTitle} — {file.Name}", Tone.Info);
        Rebuild();
    }

    private void OpenSelectedInMiniBrowser()
    {
        if (_selectedModId == null)
            return;
        Props.LaunchMiniBrowser($"https://www.nexusmods.com/{Props.Controller.State.Settings.GameDomain}/mods/{_selectedModId}?tab=files");
    }

    private async Task DownloadFileAsync(ModFileRow file)
    {
        if (_selectedModId == null)
            return;

        var apiKey = Props.Controller.State.Settings.NexusApiKey;
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            await Props.ShowInfoAsync("Nexus API Key Missing", "Direct downloads require a Nexus Mods Premium API Key in Settings.\n\nFor free accounts, click 'Queue' and 'Open Mini-Browser Queue'.", Tone.Warning);
            return;
        }

        try
        {
            _selectedFileId = file.FileId;
            _progress = 0;
            using var client = new NexusModsClient();
            var links = await client.GetDownloadLinksAsync(apiKey, Props.Controller.State.Settings.GameDomain, _selectedModId.Value, file.FileId);
            if (links.Count == 0)
                throw new InvalidOperationException("No download mirrors returned.");

            System.IO.Directory.CreateDirectory(Props.Controller.State.Settings.DownloadsPath);
            var safeFileName = string.IsNullOrWhiteSpace(file.Raw.FileName) ? $"nexus_{_selectedModId}_{file.FileId}.zip" : file.Raw.FileName;
            var prg = new Progress<double>(pct => Props.MainWindow.Post(() => { _progress = pct; Rebuild(); }));

            _statusText = $"Downloading {safeFileName}...";
            Props.MainWindow.Post(Rebuild);
            var destPath = await client.DownloadFileAsync(links[0].Uri, Props.Controller.State.Settings.DownloadsPath, safeFileName, prg);

            var mod = await Props.Controller.InstallDownloadedArchiveWithQueueMetaAsync(
                destPath,
                null,
                Props.PromptFomodAsync,
                knownName: _selectedModTitle,
                knownVersion: file.Version,
                modId: _selectedModId,
                fileId: file.FileId);

            _statusText = mod != null ? $"Installed '{mod.Name}'." : "Cancelled.";
            if (mod != null)
                Props.ShowToast("Mod installed", mod.Name, Tone.Success);
        }
        catch (Exception ex)
        {
            _statusText = $"Direct download error: {ex.Message}";
            await Props.ShowInfoAsync("Direct Install Failed", $"{ex.Message}\n\nFor non-Premium Nexus accounts, click 'Queue' and 'Open Mini-Browser Queue'.", Tone.Warning);
        }
        Props.MainWindow.Post(Rebuild);
    }

    private async Task InstallQueueItemAsync(QueuedNexusDownload item)
    {
        var apiKey = Props.Controller.State.Settings.NexusApiKey;
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            await Props.ShowInfoAsync("Nexus API Key Missing", "In-app install needs a Nexus Mods Premium API Key.\n\nFor free accounts, click 'Open Mini-Browser Queue' to install queued files.", Tone.Warning);
            return;
        }

        try
        {
            var nxm = $"nxm://{item.GameDomain}/mods/{item.ModId}/files/{item.FileId}";
            _statusText = $"Installing '{item.ModName}' from queue...";
            Rebuild();
            var mod = await Props.Controller.DownloadAndInstallNxmAsync(
                nxm,
                item,
                Props.PromptFomodAsync,
                new Progress<double>(pct => Props.MainWindow.Post(() => { _progress = pct; Rebuild(); })),
                msg => Props.MainWindow.Post(() => { _statusText = msg; Rebuild(); }));
            _statusText = mod != null ? $"Installed '{mod.Name}'." : "Cancelled.";
            if (mod != null)
                Props.ShowToast("Mod installed", mod.Name, Tone.Success);
        }
        catch (Exception ex)
        {
            _statusText = $"Queue install error: {ex.Message}";
            await Props.ShowInfoAsync("Queue Install Failed", ex.Message, Tone.Warning);
        }
        Props.MainWindow.Post(Rebuild);
    }

    private async Task SetQueueStatusAsync(QueuedNexusDownload item, string status)
    {
        item.Status = status;
        if (status != "Failed")
            item.ErrorMessage = null;
        await Props.Controller.SaveOnlyAsync();
        _statusText = $"Queue item '{item.ModName}' marked {status}.";
        Rebuild();
    }

    public async Task ProcessNxmUriAsync(string nxmUri)
    {
        if (string.IsNullOrWhiteSpace(nxmUri))
            return;
        _nxmText = nxmUri;
        _statusText = $"Processing {nxmUri}...";
        Rebuild();

        try
        {
            _progress = 0;
            var prg = new Progress<double>(pct =>
            {
                Props.MainWindow.Post(() => { _progress = pct; Rebuild(); });
            });
            var mod = await Props.Controller.DownloadAndInstallNxmAsync(
                nxmUri,
                null,
                Props.PromptFomodAsync,
                prg,
                msg => Props.MainWindow.Post(() => { _statusText = msg; Rebuild(); }));

            _statusText = mod != null ? $"Installed '{mod.Name}'." : "Cancelled.";
        }
        catch (Exception ex)
        {
            _statusText = $"NXM error: {ex.Message}";
            await Props.ShowInfoAsync("NXM Error", ex.Message, Tone.Danger);
        }
        Props.MainWindow.Post(Rebuild);
    }

    private async Task ClearCompletedAsync()
    {
        await Props.Controller.ClearCompletedQueueAsync(all: false);
        _statusText = "Cleared completed/skipped downloads.";
        Rebuild();
    }

    private async Task ClearAllAsync()
    {
        if (!await Props.ShowConfirmAsync("Clear download queue?", "Remove every item from the download queue.", "Clear all", Tone.Warning))
            return;
        await Props.Controller.ClearCompletedQueueAsync(all: true);
        _statusText = "Download queue cleared.";
        Rebuild();
    }
}
