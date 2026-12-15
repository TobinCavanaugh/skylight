using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Skylight.App.Services;
using Skylight.Core.Models;
using Skylight.Core.Services;

namespace Skylight.App.Views;

public sealed class NexusFileRow
{
    public NexusModFileInfo Info { get; }
    public long FileId => Info.FileId;
    public string Name => Info.Name;
    public string CategoryName => Info.CategoryName;
    public string Version => Info.Version;
    public string FileName => Info.FileName;
    public string SizeDisplay => Info.SizeInBytes > 0 ? $"{Info.SizeInBytes / (1024.0 * 1024.0):N2} MB" : "-";

    public NexusFileRow(NexusModFileInfo info) => Info = info;
}

public partial class NexusPage : UserControl
{
    private readonly AppController _controller;
    private NexusModInfo? _currentMod;

    public NexusPage(AppController controller)
    {
        _controller = controller;
        InitializeComponent();
        _controller.StateChanged += RefreshQueue;
        RefreshQueue();

        if (!string.IsNullOrWhiteSpace(_controller.PendingNxmUri))
            TxtNxmUri.Text = _controller.PendingNxmUri;
    }

    public void RefreshQueue()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(RefreshQueue);
            return;
        }

        if (GridQueue != null)
            GridQueue.ItemsSource = _controller.State.DownloadQueue.ToList();

        if (BtnOpenMiniBrowser != null)
        {
            int pending = _controller.State.DownloadQueue.Count(q => q.Status == "Pending");
            BtnOpenMiniBrowser.Content = pending > 0
                ? $"Open Mini-Browser Queue ({pending} pending)"
                : "Open Mini-Browser Queue";
        }
    }

    public async Task ProcessNxmUriAsync(string uri)
    {
        TxtNxmUri.Text = uri;
        var parsed = NexusModsClient.ParseNxmUri(uri);
        if (parsed == null)
            return;

        await DownloadAndInstallNxmAsync(uri);
    }

    private async void OnFetchOrSearchClick(object sender, RoutedEventArgs e)
    {
        var input = TxtModLookup.Text.Trim();
        if (TryParseModId(input, out var modId))
        {
            await LoadModAndFilesAsync(modId);
            return;
        }

        try
        {
            TxtDownloadStatus.Text = string.IsNullOrWhiteSpace(input)
                ? "Fetching top endorsed mods on Nexus..."
                : $"Searching Nexus Mods for '{input}'...";

            using var client = new NexusModsClient();
            var (mods, total) = await client.SearchModsAsync(
                input,
                _controller.State.Settings.GameDomain,
                sortBy: "endorsements",
                count: 25,
                apiKey: _controller.State.Settings.NexusApiKey);

            GridSearchResults.ItemsSource = mods;
            TxtDownloadStatus.Text = $"Found {total:N0} matching mods (showing top {mods.Count}).";
            if (mods.Count > 0)
                GridSearchResults.SelectedIndex = 0;
        }
        catch (Exception ex)
        {
            TxtDownloadStatus.Text = $"Search failed: {ex.Message}";
            MessageBox.Show($"Nexus search error:\n{ex.Message}", "Nexus Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void OnSearchResultSelected(object sender, SelectionChangedEventArgs e)
    {
        if (GridSearchResults.SelectedItem is NexusModInfo info)
            await LoadModAndFilesAsync(info.ModId, info);
    }

    private async Task LoadModAndFilesAsync(long modId, NexusModInfo? preloadedInfo = null)
    {
        try
        {
            TxtDownloadStatus.Text = $"Loading files for Mod #{modId}...";
            using var client = new NexusModsClient();
            var apiKey = _controller.State.Settings.NexusApiKey;
            List<NexusModFileInfo> files;

            if (!string.IsNullOrWhiteSpace(apiKey))
            {
                _currentMod = preloadedInfo ?? await client.GetModInfoAsync(apiKey, _controller.State.Settings.GameDomain, modId);
                files = await client.GetModFilesAsync(apiKey, _controller.State.Settings.GameDomain, modId);
            }
            else
            {
                _currentMod = preloadedInfo ?? new NexusModInfo
                {
                    ModId = modId,
                    DomainName = _controller.State.Settings.GameDomain,
                    Name = $"Mod #{modId}"
                };
                files = await client.GetModFilesGraphQlAsync(modId, _controller.State.Settings.GameDomain);
            }

            TxtModTitle.Text = $"{_currentMod.Name} (#{_currentMod.ModId})";
            GridFiles.ItemsSource = files
                .OrderByDescending(f => f.CategoryName.Equals("MAIN", StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(f => f.FileId)
                .Select(f => new NexusFileRow(f))
                .ToList();
            TxtDownloadStatus.Text = $"Loaded {files.Count} files for '{_currentMod.Name}'.";
        }
        catch (Exception ex)
        {
            TxtDownloadStatus.Text = $"Load failed: {ex.Message}";
        }
    }

    private async void OnAddFileToQueueClick(object sender, RoutedEventArgs e)
    {
        if (_currentMod == null || GridFiles.SelectedItem is not NexusFileRow row)
        {
            MessageBox.Show("Select a mod and a file first.", "Select File", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        await _controller.AddToDownloadQueueAsync(new QueuedNexusDownload
        {
            GameDomain = _controller.State.Settings.GameDomain,
            ModId = _currentMod.ModId,
            FileId = row.FileId,
            ModName = _currentMod.Name,
            FileName = row.FileName,
            Status = "Pending"
        });
        TxtDownloadStatus.Text = $"Queued '{_currentMod.Name}' (File #{row.FileId}) for Mini-Browser download.";
    }

    private void OnOpenSelectedInMiniBrowserClick(object sender, RoutedEventArgs e)
    {
        if (_currentMod == null)
        {
            MessageBox.Show("Select a mod first.", "Select Mod", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var row = GridFiles.SelectedItem as NexusFileRow;
        var url = row != null
            ? $"https://www.nexusmods.com/{_controller.State.Settings.GameDomain}/mods/{_currentMod.ModId}?tab=files&file_id={row.FileId}&nmm=1"
            : $"https://www.nexusmods.com/{_controller.State.Settings.GameDomain}/mods/{_currentMod.ModId}?tab=files";

        var browser = new NexusMiniBrowserWindow(_controller, url)
        {
            Owner = Window.GetWindow(this)
        };
        browser.ShowDialog();
    }

    private async void OnOpenMiniBrowserQueueClick(object sender, RoutedEventArgs e)
    {
        if (!_controller.State.DownloadQueue.Any(q => q.Status == "Pending"))
            await _controller.ReloadFromDiskAsync();

        if (!_controller.State.DownloadQueue.Any(q => q.Status == "Pending"))
        {
            MessageBox.Show(
                "The download queue has no Pending items.\nSearch for a mod and click 'Add to Queue' (or let the MCP assistant queue mods for you).",
                "Queue Empty",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        var browser = new NexusMiniBrowserWindow(_controller)
        {
            Owner = Window.GetWindow(this)
        };
        browser.ShowDialog();
    }

    private async void OnRefreshQueueClick(object sender, RoutedEventArgs e) =>
        await _controller.ReloadFromDiskAsync();

    private async void OnClearCompletedQueueClick(object sender, RoutedEventArgs e) =>
        await _controller.ClearCompletedQueueAsync();

    private async void OnDownloadSelectedFileClick(object sender, RoutedEventArgs e)
    {
        if (_currentMod == null || GridFiles.SelectedItem is not NexusFileRow row)
        {
            MessageBox.Show("Fetch a mod and select a file first.", "Select File", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var apiKey = _controller.State.Settings.NexusApiKey;
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            MessageBox.Show("Direct install requires a Nexus API key (Premium) or use 'Open in Mini-Browser' for free accounts.", "API Key Needed", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            PrgDownload.Value = 0;
            TxtDownloadStatus.Text = $"Requesting download link for {_currentMod.Name}...";
            using var client = new NexusModsClient();
            var links = await client.GetDownloadLinksAsync(apiKey, _controller.State.Settings.GameDomain, _currentMod.ModId, row.FileId);
            if (links.Count == 0)
                throw new InvalidOperationException("No download mirrors returned (free accounts must use 'Open in Mini-Browser').");

            TxtDownloadStatus.Text = $"Downloading from {links[0].Name}...";
            var modTitle = _currentMod.Name;
            var progress = new Progress<double>(p =>
            {
                PrgDownload.Value = p;
                _controller.ReportActivity(ActivityKind.Downloading, p * 0.9, $"Downloading '{modTitle}'... {p:N0}%");
            });
            var archivePath = await client.DownloadFileAsync(links[0].Uri, _controller.State.Settings.DownloadsPath, progress: progress);

            _controller.ReportActivity(ActivityKind.Downloading, 94, $"Installing '{modTitle}'...");
            var mod = await _controller.InstallDownloadedArchiveWithQueueMetaAsync(
                archivePath,
                null,
                (pkg, env) =>
                {
                    var wizard = new FomodWizardWindow(pkg, env) { Owner = Window.GetWindow(this) };
                    return wizard.ShowDialog() == true ? wizard.SelectedPluginIds : null;
                },
                _currentMod.Name,
                _currentMod.Author,
                _currentMod.Version,
                _currentMod.ModId,
                row.FileId);

            _controller.CompleteActivity(ActivityKind.Downloading, mod != null ? $"Installed '{mod.Name}'." : "Cancelled.");
            TxtDownloadStatus.Text = mod != null ? $"Installed '{mod.Name}' ({mod.FileCount} files)!" : "Installation cancelled.";
        }
        catch (Exception ex)
        {
            TxtDownloadStatus.Text = $"Download failed: {ex.Message}";
            MessageBox.Show($"Download failed:\n{ex.Message}", "Nexus Download Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void OnDownloadNxmClick(object sender, RoutedEventArgs e) =>
        await DownloadAndInstallNxmAsync(TxtNxmUri.Text);

    private async Task DownloadAndInstallNxmAsync(string nxmUri)
    {
        try
        {
            PrgDownload.Value = 0;
            var progress = new Progress<double>(p => PrgDownload.Value = p);
            var mod = await _controller.DownloadAndInstallNxmAsync(
                nxmUri,
                null,
                (pkg, env) =>
                {
                    var wizard = new FomodWizardWindow(pkg, env) { Owner = Window.GetWindow(this) };
                    return wizard.ShowDialog() == true ? wizard.SelectedPluginIds : null;
                },
                progress,
                msg => TxtDownloadStatus.Text = msg);

            TxtDownloadStatus.Text = mod != null ? $"Installed '{mod.Name}' ({mod.FileCount} files)!" : "Installation cancelled.";
        }
        catch (Exception ex)
        {
            TxtDownloadStatus.Text = $"Download failed: {ex.Message}";
            MessageBox.Show($"Download failed:\n{ex.Message}", "Nexus Download Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static bool TryParseModId(string input, out long modId)
    {
        modId = 0;
        if (string.IsNullOrWhiteSpace(input))
            return false;

        if (long.TryParse(input.Trim(), out modId))
            return true;

        var m = Regex.Match(input, @"/mods/(\d+)", RegexOptions.IgnoreCase);
        return m.Success && long.TryParse(m.Groups[1].Value, out modId);
    }
}
