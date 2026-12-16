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

public sealed class NexusView : Cell<GooUiContext>
{
    private string _lookupText = string.Empty;
    private string _nxmText = string.Empty;
    private string _statusText = "Idle.";
    private double _progress;
    private long? _selectedModId;
    private string _selectedModTitle = "Files";
    private long? _selectedFileId;

    private List<SearchModRow> _searchRows = new();
    private List<ModFileRow> _fileRows = new();

    private double _topBottomSplit = 0.54;
    private double _searchFilesSplit = 0.44;

    protected override Blob Build()
    {
        var ui = Props;
        var ctrl = ui.Controller;
        var p = GooThemeService.Current;

        var queueRows = ctrl.State.DownloadQueue
            .Select(q => new QueueRow(q.Id, q.Status, q.ModName, q.ModId, q.FileId, q.Category ?? "General", q.ErrorMessage ?? string.Empty, q))
            .ToList();

        Blob topPane = new SplitPane
        {
            Value = _searchFilesSplit,
            MinimumFirst = 200,
            MinimumSecond = 240,
            OnChange = (Action<double>)(r => { _searchFilesSplit = r; Rebuild(); }),
            Style = new Style { Width = Length.Percent(100), Height = Length.Percent(100) },
            First = new Column
            {
                Gap = 5,
                Width = Length.Percent(100),
                Height = Length.Percent(100),
                Children =
                [
                    new Text { Content = "Search Results", FontSize = 12.5, FontWeight = 600, Color = p.TextPrimary },
                    new Container
                    {
                        DefaultStyle = new Style { Flex = 1, MinHeight = 100, Width = Length.Percent(100) },
                        Children =
                        [
                            new DataGrid<SearchModRow>
                            {
                                Rows = _searchRows,
                                RowKey = r => r.ModId.ToString(),
                                SelectedId = _selectedModId?.ToString(),
                                SelectionMode = SelectionMode.Single,
                                FitColumnsToViewport = true,
                                Density = Density.Compact,
                                RowHeight = 32,
                                Style = new Style { Width = Length.Percent(100), Height = Length.Percent(100) },
                                Columns =
                                [
                                    new DataGridColumn<SearchModRow> { Id = "id", Header = "ID", Width = 66, Value = r => r.ModId.ToString() },
                                    new DataGridColumn<SearchModRow> { Id = "name", Header = "Mod Name", Flex = 2.0, Value = r => r.Name },
                                    new DataGridColumn<SearchModRow> { Id = "end", Header = "Endorse", Width = 76, Value = r => r.Endorsements.ToString() }
                                ],
                                OnSelect = (Action<string?>)(id =>
                                {
                                    if (long.TryParse(id, out var mid))
                                    {
                                        var hit = _searchRows.FirstOrDefault(r => r.ModId == mid);
                                        if (hit != null)
                                            _ = LoadModFilesAsync(hit.ModId, hit.Name);
                                    }
                                })
                            }
                        ]
                    }
                ]
            },
            Second = new Column
            {
                Gap = 5,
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
                            new Text { Content = _selectedModTitle, FontSize = 12.5, FontWeight = 600, Color = p.TextPrimary, Flex = 1, MinWidth = 80, TextTrimming = TextTrimming.Ellipsis },
                            SkylightUi.Tip(
                                new ActionButton("Queue", (Action)(() => _ = AddSelectedToQueueAsync()), ButtonVariant.Outline) { Density = Density.Compact, Disabled = _selectedFileId == null },
                                "Add the selected file to the Guided Queue for free Mini-Browser downloading"),
                            SkylightUi.Tip(
                                new ActionButton("Mini-Browser", (Action)OpenSelectedInMiniBrowser, ButtonVariant.Outline) { Density = Density.Compact, Disabled = _selectedModId == null },
                                "Open this mod's Nexus page in Skylight's isolated WebView2 browser"),
                            SkylightUi.Tip(
                                new ActionButton("Direct Install", (Action)(() => _ = DownloadSelectedFileAsync()), ButtonVariant.Primary) { Density = Density.Compact, Disabled = _selectedFileId == null },
                                "Download and install immediately via API key (requires Nexus Premium)")
                        ]
                    },
                    new Container
                    {
                        DefaultStyle = new Style { Flex = 1, MinHeight = 100, Width = Length.Percent(100) },
                        Children =
                        [
                            new DataGrid<ModFileRow>
                            {
                                Rows = _fileRows,
                                RowKey = r => r.FileId.ToString(),
                                SelectedId = _selectedFileId?.ToString(),
                                SelectionMode = SelectionMode.Single,
                                FitColumnsToViewport = true,
                                Density = Density.Compact,
                                RowHeight = 32,
                                Style = new Style { Width = Length.Percent(100), Height = Length.Percent(100) },
                                Columns =
                                [
                                    new DataGridColumn<ModFileRow> { Id = "fid", Header = "File ID", Width = 72, Value = r => r.FileId.ToString() },
                                    new DataGridColumn<ModFileRow> { Id = "fname", Header = "Name", Flex = 2.0, Value = r => r.Name },
                                    new DataGridColumn<ModFileRow> { Id = "cat", Header = "Category", Width = 92, Value = r => r.CategoryName },
                                    new DataGridColumn<ModFileRow> { Id = "ver", Header = "Ver", Width = 66, Value = r => r.Version },
                                    new DataGridColumn<ModFileRow> { Id = "size", Header = "Size", Width = 78, Value = r => r.SizeDisplay }
                                ],
                                OnSelect = (Action<string?>)(id =>
                                {
                                    if (long.TryParse(id, out var fid))
                                    {
                                        _selectedFileId = fid;
                                        Rebuild();
                                    }
                                })
                            }
                        ]
                    }
                ]
            }
        };

        Blob bottomPane = new Column
        {
            Gap = 5,
            Width = Length.Percent(100),
            Height = Length.Percent(100),
            Children =
            [
                new Row
                {
                    Gap = 6,
                    AlignItems = AlignItems.Center,
                    Width = Length.Percent(100),
                    Children =
                    [
                        new Text { Content = "Guided Download Queue (Synced with MCP)", FontSize = 12.5, FontWeight = 600, Color = p.TextPrimary, Flex = 1 },
                        SkylightUi.Tip(
                            new ActionButton("Refresh", (Action)(() => { _ = ctrl.ReloadFromDiskAsync(); }), ButtonVariant.Outline) { Density = Density.Compact },
                            "Reload queue state synced from MCP or external nxm:// handlers"),
                        SkylightUi.Tip(
                            new ActionButton("Clear Completed", (Action)(() => _ = ClearCompletedAsync()), ButtonVariant.Outline) { Density = Density.Compact },
                            "Remove Completed and Skipped items from the download queue")
                    ]
                },
                new Container
                {
                    DefaultStyle = new Style { Flex = 1, MinHeight = 90, Width = Length.Percent(100) },
                    Children =
                    [
                        new DataGrid<QueueRow>
                        {
                            Rows = queueRows,
                            RowKey = r => r.Id,
                            SelectionMode = SelectionMode.Single,
                            FitColumnsToViewport = true,
                            Density = Density.Compact,
                            RowHeight = 32,
                            Style = new Style { Width = Length.Percent(100), Height = Length.Percent(100) },
                            Columns =
                            [
                                new DataGridColumn<QueueRow> { Id = "st", Header = "Status", Width = 92, Value = r => r.Status },
                                new DataGridColumn<QueueRow> { Id = "mod", Header = "Mod Name", Flex = 2.0, Value = r => r.ModName },
                                new DataGridColumn<QueueRow> { Id = "mid", Header = "Mod ID", Width = 70, Value = r => r.ModId.ToString() },
                                new DataGridColumn<QueueRow> { Id = "fid", Header = "File ID", Width = 72, Value = r => r.FileId.ToString() },
                                new DataGridColumn<QueueRow> { Id = "cat", Header = "Category", Width = 110, Value = r => r.Category },
                                new DataGridColumn<QueueRow> { Id = "err", Header = "Details / Error", Flex = 1.4, Value = r => r.Details }
                            ]
                        }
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
                    "Nexus Mods & Queue",
                    "Search mods, browse files, queue downloads, or launch Skylight's isolated WebView2 Mini-Browser.",
                    $"{ctrl.State.DownloadQueue.Count(q => q.Status == "Pending")} pending",
                    SkylightUi.Tip(
                        new ActionButton("Open Mini-Browser Queue", (Action)(() => ui.LaunchMiniBrowser()), ButtonVariant.Primary) { Density = Density.Compact },
                        "Launch Skylight's isolated WebView2 browser showing only Nexus Slow Download buttons for your queue")),

                new Container
                {
                    DefaultStyle = GooThemeService.ToolbarStyle(p),
                    Width = Length.Percent(100),
                    Children =
                    [
                        new Column
                        {
                            Gap = 6,
                            Width = Length.Percent(100),
                            Children =
                            [
                                new Row
                                {
                                    Gap = 8,
                                    Width = Length.Percent(100),
                                    Children =
                                    [
                                        SkylightUi.Tip(
                                            new TextField
                                            {
                                                Value = _lookupText,
                                                Placeholder = "Keyword (e.g. Engine Fixes), Nexus Mod ID, or URL...",
                                                Density = Density.Compact,
                                                Style = new Style { Flex = 1, MinWidth = 150 },
                                                OnChange = (Action<string>)(v => { _lookupText = v; Rebuild(); }),
                                                OnSubmit = (Action<string>)(txt => { _ = SearchOrFetchAsync(); })
                                            },
                                            "Enter a search keyword, numeric Nexus Mod ID, or nexusmods.com URL",
                                            wrapperStyle: new Style { Flex = 1, MinWidth = 150 }),
                                        SkylightUi.Tip(
                                            new ActionButton("Search / Fetch", (Action)(() => _ = SearchOrFetchAsync()), ButtonVariant.Primary) { Density = Density.Compact },
                                            "Search Nexus Mods or load available archive files for a Mod ID")
                                    ]
                                },
                                new Row
                                {
                                    Gap = 8,
                                    Width = Length.Percent(100),
                                    Children =
                                    [
                                        SkylightUi.Tip(
                                            new TextField
                                            {
                                                Value = _nxmText,
                                                Placeholder = "Or paste nxm://skyrimspecialedition/mods/.../files/... link directly",
                                                Density = Density.Compact,
                                                Style = new Style { Flex = 1, MinWidth = 150 },
                                                OnChange = (Action<string>)(v => { _nxmText = v; Rebuild(); })
                                            },
                                            "Paste a Mod Manager Download nxm:// URI to download and install directly",
                                            wrapperStyle: new Style { Flex = 1, MinWidth = 150 }),
                                        SkylightUi.Tip(
                                            new ActionButton("Install NXM", (Action)(() => _ = ProcessNxmUriAsync(_nxmText.Trim())), ButtonVariant.Outline) { Density = Density.Compact },
                                            "Resolve, download, and install the pasted nxm:// link")
                                    ]
                                }
                            ]
                        }
                    ]
                },

                new Container
                {
                    DefaultStyle = new Style { Flex = 1, MinHeight = 200, Width = Length.Percent(100) },
                    Children =
                    [
                        new SplitPane
                        {
                            Orientation = AccessibilityOrientation.Vertical,
                            First = topPane,
                            Second = bottomPane,
                            Value = _topBottomSplit,
                            MinimumFirst = 140,
                            MinimumSecond = 110,
                            OnChange = (Action<double>)(r => { _topBottomSplit = r; Rebuild(); }),
                            Style = new Style { Width = Length.Percent(100), Height = Length.Percent(100) }
                        }
                    ]
                },

                new Row
                {
                    Gap = 10,
                    AlignItems = AlignItems.Center,
                    Width = Length.Percent(100),
                    Children =
                    [
                        new Text { Content = _statusText, FontSize = 11.5, Color = p.TextSecondary, Flex = 1, MinWidth = 0, TextTrimming = TextTrimming.Ellipsis },
                        new ProgressBar { Value = _progress, Tone = Tone.Info, Style = new Style { Width = 150 } }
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

        _statusText = $"Searching Nexus Mods for '{input}'...";
        Rebuild();

        try
        {
            using var client = new NexusModsClient();
            var (hits, _) = await client.SearchModsAsync(input, Props.Controller.State.Settings.GameDomain, "endorsements", 25);
            _searchRows = hits.Select(h => new SearchModRow(h.ModId, h.Name, h.Endorsements, h)).ToList();
            _statusText = $"Found {hits.Count} mods matching '{input}'.";
            if (_searchRows.Count > 0)
                await LoadModFilesAsync(_searchRows[0].ModId, _searchRows[0].Name);
        }
        catch (Exception ex)
        {
            _statusText = $"Search failed: {ex.Message}";
        }
        Props.MainWindow.Post(Rebuild);
    }

    private async Task LoadModFilesAsync(long modId, string fallbackName)
    {
        _selectedModId = modId;
        _selectedFileId = null;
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
            _statusText = $"Failed loading files: {ex.Message}";
        }
        Props.MainWindow.Post(Rebuild);
    }

    private async Task AddSelectedToQueueAsync()
    {
        if (_selectedModId == null || _selectedFileId == null)
            return;

        await Props.Controller.AddToDownloadQueueAsync(new QueuedNexusDownload
        {
            ModId = _selectedModId.Value,
            FileId = _selectedFileId.Value,
            ModName = _selectedModTitle,
            GameDomain = Props.Controller.State.Settings.GameDomain
        });
        _statusText = $"Queued {_selectedModTitle}. Click 'Open Mini-Browser Queue' to install.";
        Props.ShowToast("Added to queue", _selectedModTitle, Tone.Info);
        Rebuild();
    }

    private void OpenSelectedInMiniBrowser()
    {
        if (_selectedModId == null)
            return;
        Props.LaunchMiniBrowser($"https://www.nexusmods.com/{Props.Controller.State.Settings.GameDomain}/mods/{_selectedModId}?tab=files");
    }

    private async Task DownloadSelectedFileAsync()
    {
        if (_selectedModId == null || _selectedFileId == null)
            return;

        var apiKey = Props.Controller.State.Settings.NexusApiKey;
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            await Props.ShowInfoAsync("Nexus API Key Missing", "Direct downloads require a Nexus Mods Premium API Key in Settings.\n\nFor free accounts, click 'Queue' and 'Open Mini-Browser Queue'.", Tone.Warning);
            return;
        }

        try
        {
            _progress = 0;
            var fileRow = _fileRows.FirstOrDefault(f => f.FileId == _selectedFileId.Value);
            using var client = new NexusModsClient();
            var links = await client.GetDownloadLinksAsync(apiKey, Props.Controller.State.Settings.GameDomain, _selectedModId.Value, _selectedFileId.Value);
            if (links.Count == 0)
                throw new InvalidOperationException("No download mirrors returned.");

            System.IO.Directory.CreateDirectory(Props.Controller.State.Settings.DownloadsPath);
            var safeFileName = string.IsNullOrWhiteSpace(fileRow?.Raw.FileName) ? $"nexus_{_selectedModId}_{_selectedFileId}.zip" : fileRow.Raw.FileName;
            var prg = new Progress<double>(pct => Props.MainWindow.Post(() => { _progress = pct; Rebuild(); }));

            _statusText = $"Downloading {safeFileName}...";
            Props.MainWindow.Post(Rebuild);
            var destPath = await client.DownloadFileAsync(links[0].Uri, Props.Controller.State.Settings.DownloadsPath, safeFileName, prg);

            var mod = await Props.Controller.InstallDownloadedArchiveWithQueueMetaAsync(
                destPath,
                null,
                (pkg, env) => Props.PromptFomodAsync(pkg, env).GetAwaiter().GetResult(),
                knownName: _selectedModTitle,
                knownVersion: fileRow?.Version,
                modId: _selectedModId,
                fileId: _selectedFileId);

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
                (pkg, env) => Props.PromptFomodAsync(pkg, env).GetAwaiter().GetResult(),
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
}
