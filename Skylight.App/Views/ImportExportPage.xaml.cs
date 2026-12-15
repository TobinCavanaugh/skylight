using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Skylight.App.Services;
using Skylight.Core.Services;

namespace Skylight.App.Views;

public partial class ImportExportPage : UserControl
{
    private readonly AppController _controller;

    public ImportExportPage(AppController controller)
    {
        _controller = controller;
        InitializeComponent();
        _ = RefreshDetectedVortexAsync();
    }

    private async System.Threading.Tasks.Task RefreshDetectedVortexAsync()
    {
        var sources = await VortexImporter.AutoDetectSourcesAsync(_controller.State.Settings);
        LstDetectedVortex.ItemsSource = sources;
        if (sources.Count > 0 && string.IsNullOrWhiteSpace(TxtVortexPath.Text))
            TxtVortexPath.Text = sources[0].Path;
    }

    private async void OnExportJsonFileClick(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog
        {
            Title = "Export Skylight JSON Profile",
            Filter = "JSON Profile (*.json)|*.json",
            FileName = $"skylight-{_controller.State.ActiveProfileName}.json"
        };

        if (dlg.ShowDialog() == true)
        {
            await JsonProfileService.ExportProfileToFileAsync(_controller.State, dlg.FileName, _controller.Plugins);
            TxtJsonEditor.Text = await File.ReadAllTextAsync(dlg.FileName);
            await LogService.AppendAppLogAsync(_controller.State.Settings, "Export", $"Exported JSON profile to {dlg.FileName}");
            MessageBox.Show("Profile exported successfully.", "Skylight", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private void OnPreviewJsonClick(object sender, RoutedEventArgs e)
    {
        var json = JsonProfileService.ExportProfileToJson(_controller.State, _controller.Plugins);
        TxtJsonEditor.Text = json;
        Clipboard.SetText(json);
    }

    private async void OnImportJsonFileClick(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Import Skylight JSON Profile",
            Filter = "JSON Files (*.json)|*.json|All Files (*.*)|*.*"
        };

        if (dlg.ShowDialog() == true)
        {
            try
            {
                var doc = await JsonProfileService.ImportProfileFromFileAsync(dlg.FileName);
                var (mods, plugins, missing) = JsonProfileService.ApplyImportedProfile(_controller.State, doc, ChkJsonReplace.IsChecked == true);
                await _controller.SaveAndRefreshAsync();
                TxtJsonEditor.Text = await File.ReadAllTextAsync(dlg.FileName);
                MessageBox.Show($"Imported {mods} mod(s) and {plugins} plugin order entries." +
                                (missing.Count > 0 ? $"\n\nMissing source folders: {missing.Count}" : string.Empty),
                    "JSON Import Complete", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"JSON import failed:\n{ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    private async void OnImportJsonTextClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var doc = JsonProfileService.ImportProfileFromJson(TxtJsonEditor.Text);
            var (mods, plugins, _) = JsonProfileService.ApplyImportedProfile(_controller.State, doc, ChkJsonReplace.IsChecked == true);
            await _controller.SaveAndRefreshAsync();
            MessageBox.Show($"Imported {mods} mod(s) and {plugins} plugin entries from JSON editor.", "JSON Import Complete", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Invalid JSON profile:\n{ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void OnAutoDetectVortexClick(object sender, RoutedEventArgs e)
    {
        await RefreshDetectedVortexAsync();
        var count = (LstDetectedVortex.ItemsSource as System.Collections.ICollection)?.Count ?? 0;
        TxtVortexStatus.Text = count > 0
            ? $"Detected {count} Vortex source(s). Select one above or click Preview."
            : "No Vortex files auto-detected. Browse to a Vortex backup JSON, vortex.deployment.json, or staging folder.";
    }

    private void OnDetectedVortexSelected(object sender, SelectionChangedEventArgs e)
    {
        if (LstDetectedVortex.SelectedItem is VortexDetectedSource src)
            TxtVortexPath.Text = src.Path;
    }

    private void OnBrowseVortexFileClick(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Select Vortex Backup JSON or vortex.deployment.json",
            Filter = "Vortex JSON (*.json)|*.json|All Files (*.*)|*.*"
        };
        if (dlg.ShowDialog() == true)
            TxtVortexPath.Text = dlg.FileName;
    }

    private void OnBrowseVortexFolderClick(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Select Vortex Staging Mods Folder" };
        if (dlg.ShowDialog() == true)
            TxtVortexPath.Text = dlg.FolderName;
    }

    private async void OnPreviewVortexClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var res = await VortexImporter.PreviewAsync(TxtVortexPath.Text.Trim(), _controller.State.Settings);
            GridVortexPreview.ItemsSource = res.Mods;
            TxtVortexStatus.Text = $"Preview ({res.SourceKind}): {res.Mods.Count} mods, {res.Plugins.Count} plugins" +
                                   (res.Warnings.Count > 0 ? $" | {res.Warnings.Count} warning(s)" : ".");
        }
        catch (Exception ex)
        {
            TxtVortexStatus.Text = $"Preview error: {ex.Message}";
        }
    }

    private async void OnImportVortexClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var copy = ChkVortexCopy.IsChecked == true;
            var replace = ChkVortexReplace.IsChecked == true;
            var res = await VortexImporter.ImportIntoWorkspaceAsync(TxtVortexPath.Text.Trim(), _controller.State, copy, replace);
            GridVortexPreview.ItemsSource = res.Mods;
            await LogService.AppendAppLogAsync(_controller.State.Settings, "VortexImport", $"Imported {res.Mods.Count} mods from {res.SourceKind}.");
            await _controller.SaveAndRefreshAsync();
            TxtVortexStatus.Text = $"Successfully imported {res.Mods.Count} mods and {res.Plugins.Count} plugins from Vortex ({res.SourceKind})!";
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Vortex import failed:\n{ex.Message}", "Vortex Import Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
