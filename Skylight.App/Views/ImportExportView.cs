using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Goo;
using Goo.Widgets;
using Skylight.App.Services;
using Skylight.Core.Models;
using Skylight.Core.Services;

namespace Skylight.App.Views;

public sealed record VortexPreviewRow(string Name, bool Enabled, int FileCount, string SourcePath);

public sealed class ImportExportView : Cell<GooUiContext>
{
    private string _jsonText = string.Empty;
    private bool _jsonReplace = true;

    private List<(string Kind, string Path)> _detectedVortex = new();
    private string _vortexPath = string.Empty;
    private bool _vortexCopy;
    private bool _vortexReplace;
    private string _vortexStatus = "Click Auto-Detect Vortex or browse for a Vortex source.";
    private List<VortexPreviewRow> _previewRows = new();
    private bool _initialDetected;

    protected override Blob Build()
    {
        var ui = Props;
        var p = GooThemeService.Current;

        if (!_initialDetected)
        {
            _initialDetected = true;
            AutoDetectVortex();
        }

        var detectedItems = _detectedVortex.Select((d, i) => new ListViewItem
        {
            Id = d.Path,
            Label = d.Path,
            Caption = d.Kind,
            Leading = new Badge { Content = d.Kind, Tone = Tone.Info }
        }).ToList();

        return new Container
        {
            DefaultStyle = new Style
            {
                Width = Length.Percent(100),
                Height = Length.Percent(100),
                OverflowY = Overflow.Scroll,
                Padding = new Edges(16, 16, 14, 16)
            },
            Children =
            [
                new Column
                {
                    Gap = 12,
                    MaxWidth = 960,
                    Width = Length.Percent(100),
                    Children =
                    [
                        new Text { Content = "Import & Export", FontSize = 20, FontWeight = 600, Color = p.TextPrimary },
                        new Text { Content = "Export/import portable Skylight JSON profiles or migrate from Vortex.", FontSize = 12, Color = p.TextSecondary },

                        SkylightUi.PanelCard(
                            p,
                            "Skylight JSON Profile",
                            "Includes mod list, priorities, enabled state, Nexus metadata, plugin load order, and LOOT rules.",
                            new Column
                            {
                                Gap = 8,
                                Width = Length.Percent(100),
                                Children =
                                [
                                    new Row
                                    {
                                        Gap = 6,
                                        FlexWrap = FlexWrap.Wrap,
                                        AlignItems = AlignItems.Center,
                                        Children =
                                        [
                                            SkylightUi.Tip(
                                                new ActionButton("Export JSON...", (Action)(() => _ = ExportJsonAsync()), ButtonVariant.Primary) { Density = Density.Compact },
                                                "Save the active mod/plugin/LOOT profile to a portable .json file"),
                                            SkylightUi.Tip(
                                                new ActionButton("Generate Preview", (Action)PreviewJson, ButtonVariant.Outline) { Density = Density.Compact },
                                                "Render the current profile JSON into the editor below"),
                                            SkylightUi.Tip(
                                                new ActionButton("Import JSON...", (Action)(() => _ = ImportJsonFileAsync()), ButtonVariant.Outline) { Density = Density.Compact },
                                                "Load and apply a saved Skylight JSON profile file"),
                                            SkylightUi.Tip(
                                                new ActionButton("Import Editor Text", (Action)(() => _ = ImportJsonTextAsync()), ButtonVariant.Outline) { Density = Density.Compact },
                                                "Apply the JSON currently edited in the text box below"),
                                            SkylightUi.Tip(
                                                new Checkbox { Value = _jsonReplace, Label = "Replace existing mods", Density = Density.Compact, OnChange = (Action<bool>)(v => { _jsonReplace = v; Rebuild(); }) },
                                                "Checked: replace active mod list. Unchecked: merge with current mods.")
                                        ]
                                    },
                                    new TextArea
                                    {
                                        Value = _jsonText,
                                        MinimumRows = 6,
                                        MaximumRows = 12,
                                        Style = new Style { Width = Length.Percent(100), Height = 165 },
                                        EditorStyle = GooThemeService.ConsoleBoxStyle(p),
                                        OnChange = (Action<string>)(v => { _jsonText = v; Rebuild(); })
                                    }
                                ]
                            },
                            maxWidth: 960),

                        SkylightUi.PanelCard(
                            p,
                            "Import from Vortex",
                            "Supports Vortex state backup JSON, Data\\vortex.deployment.json, or Vortex staging folders.",
                            new Column
                            {
                                Gap = 8,
                                Width = Length.Percent(100),
                                Children =
                                [
                                    new Container
                                    {
                                        DefaultStyle = new Style { Height = 96, Width = Length.Percent(100), BackgroundColor = p.Input, BorderColor = p.Border, BorderWidth = 1, BorderRadius = 6 },
                                        Children =
                                        [
                                            new ListView
                                            {
                                                Items = detectedItems,
                                                SelectedId = _vortexPath,
                                                SelectionMode = SelectionMode.Single,
                                                Density = Density.Compact,
                                                Style = new Style { Width = Length.Percent(100), Height = Length.Percent(100) },
                                                OnSelect = (Action<string?>)(path =>
                                                {
                                                    if (!string.IsNullOrWhiteSpace(path))
                                                    {
                                                        _vortexPath = path;
                                                        Rebuild();
                                                    }
                                                })
                                            }
                                        ]
                                    },
                                    new Row
                                    {
                                        Gap = 6,
                                        Width = Length.Percent(100),
                                        Children =
                                        [
                                            new TextField
                                            {
                                                Value = _vortexPath,
                                                Placeholder = "Path to Vortex backup JSON, vortex.deployment.json, or staging folder",
                                                Density = Density.Compact,
                                                Style = new Style { Flex = 1, MinWidth = 140 },
                                                OnChange = (Action<string>)(v => { _vortexPath = v; Rebuild(); })
                                            },
                                            SkylightUi.Tip(
                                                new ActionButton("File...", (Action)(() => _ = BrowseVortexFileAsync()), ButtonVariant.Outline) { Density = Density.Compact },
                                                "Browse for a Vortex state backup JSON or vortex.deployment.json file"),
                                            SkylightUi.Tip(
                                                new ActionButton("Folder...", (Action)(() => _ = BrowseVortexFolderAsync()), ButtonVariant.Outline) { Density = Density.Compact },
                                                "Browse for your Vortex Skyrim SE mod staging directory")
                                        ]
                                    },
                                    new Row
                                    {
                                        Gap = 14,
                                        FlexWrap = FlexWrap.Wrap,
                                        Children =
                                        [
                                            SkylightUi.Tip(
                                                new Checkbox { Value = _vortexCopy, Label = "Copy files into Skylight staging (unchecked = link non-destructively)", Density = Density.Compact, OnChange = (Action<bool>)(v => { _vortexCopy = v; Rebuild(); }) },
                                                "Checked: duplicate files into Skylight staging. Unchecked: reference Vortex staging in place."),
                                            SkylightUi.Tip(
                                                new Checkbox { Value = _vortexReplace, Label = "Replace current mods", Density = Density.Compact, OnChange = (Action<bool>)(v => { _vortexReplace = v; Rebuild(); }) },
                                                "Checked: replace existing mods in current profile. Unchecked: append imported mods.")
                                        ]
                                    },
                                    new Row
                                    {
                                        Gap = 6,
                                        Children =
                                        [
                                            SkylightUi.Tip(
                                                new ActionButton("Preview Import", (Action)(() => _ = PreviewVortexAsync()), ButtonVariant.Outline) { Density = Density.Compact },
                                                "Inspect mods found in the selected Vortex source without changing your workspace"),
                                            SkylightUi.Tip(
                                                new ActionButton("Import from Vortex", (Action)(() => _ = ImportVortexAsync()), ButtonVariant.Primary) { Density = Density.Compact },
                                                "Import mods and enabled states from Vortex into the active Skylight profile")
                                        ]
                                    },
                                    new Text { Content = _vortexStatus, FontSize = 12, Color = p.TextSecondary, TextWrap = TextWrap.Wrap },
                                    new Container
                                    {
                                        DefaultStyle = new Style { Height = 180, Width = Length.Percent(100) },
                                        Children =
                                        [
                                            new DataGrid<VortexPreviewRow>
                                            {
                                                Rows = _previewRows,
                                                RowKey = r => r.SourcePath + "|" + r.Name,
                                                FitColumnsToViewport = true,
                                                Density = Density.Compact,
                                                RowHeight = 32,
                                                Style = new Style { Width = Length.Percent(100), Height = Length.Percent(100) },
                                                Columns =
                                                [
                                                    new DataGridColumn<VortexPreviewRow> { Id = "name", Header = "Mod Name", Flex = 2.0, Value = r => r.Name },
                                                    new DataGridColumn<VortexPreviewRow>
                                                    {
                                                        Id = "on", Header = "On", Width = 42, MinWidth = 42, MaxWidth = 42, Resizable = false, Alignment = TextAlign.Center,
                                                        Cell = r => new Container
                                                        {
                                                            DefaultStyle = new Style { Width = Length.Percent(100), Padding = 0, AlignItems = AlignItems.Center, JustifyContent = JustifyContent.Center },
                                                            Children = [new Checkbox { Value = r.Enabled, Disabled = true, Density = Density.Compact }]
                                                        }
                                                    },
                                                    new DataGridColumn<VortexPreviewRow> { Id = "files", Header = "Files", Width = 66, Value = r => r.FileCount.ToString() },
                                                    new DataGridColumn<VortexPreviewRow> { Id = "src", Header = "Staging Path", Flex = 2.0, Value = r => r.SourcePath }
                                                ]
                                            }
                                        ]
                                    }
                                ]
                            },
                            headerAction: SkylightUi.Tip(
                                new ActionButton("Auto-Detect Vortex", (Action)(() => { AutoDetectVortex(); Rebuild(); }), ButtonVariant.Outline) { Density = Density.Compact },
                                "Scan AppData and ProgramData for Vortex staging and deployment manifests"),
                            maxWidth: 960)
                    ]
                }
            ]
        };
    }

    private void AutoDetectVortex()
    {
        var list = VortexImporter.AutoDetectSources(Props.Controller.State.Settings)
            .Select(s => (s.Kind, s.Path))
            .ToList();

        _detectedVortex = list;
        if (_detectedVortex.Count > 0 && string.IsNullOrWhiteSpace(_vortexPath))
            _vortexPath = _detectedVortex[0].Path;
    }

    private void PreviewJson()
    {
        _jsonText = JsonProfileService.ExportProfileToJson(Props.Controller.State, Props.Controller.Plugins);
        Props.CopyToClipboard(_jsonText);
        Props.ShowToast("Profile JSON copied", "Export preview generated & copied to clipboard.", Tone.Info);
        Rebuild();
    }

    private async Task ExportJsonAsync()
    {
        var path = await Props.PickSaveFileAsync("Export Skylight JSON Profile", "skylight-profile.json", new FileDialogFilter("JSON (*.json)", "*.json"));
        if (string.IsNullOrWhiteSpace(path))
            return;

        await JsonProfileService.ExportProfileToFileAsync(Props.Controller.State, path, Props.Controller.Plugins);
        _jsonText = await File.ReadAllTextAsync(path);
        Props.ShowToast("Profile exported", path, Tone.Success);
        Rebuild();
    }

    private async Task ImportJsonFileAsync()
    {
        var path = await Props.PickOpenFileAsync("Import Skylight JSON Profile", Props.Controller.State.Settings.DownloadsPath, new FileDialogFilter("JSON (*.json)", "*.json"));
        if (string.IsNullOrWhiteSpace(path))
            return;

        var profile = await JsonProfileService.ImportProfileFromFileAsync(path);
        var (modsCount, _, _) = JsonProfileService.ApplyImportedProfile(Props.Controller.State, profile, _jsonReplace);
        await Props.Controller.SaveAndRefreshAsync();
        Props.ShowToast("Profile imported", $"Loaded {modsCount} mods.", Tone.Success);
    }

    private async Task ImportJsonTextAsync()
    {
        if (string.IsNullOrWhiteSpace(_jsonText))
            return;

        try
        {
            var profile = JsonProfileService.ImportProfileFromJson(_jsonText);
            var (modsCount, _, _) = JsonProfileService.ApplyImportedProfile(Props.Controller.State, profile, _jsonReplace);
            await Props.Controller.SaveAndRefreshAsync();
            Props.ShowToast("JSON imported", $"Imported {modsCount} mods.", Tone.Success);
        }
        catch (Exception ex)
        {
            await Props.ShowInfoAsync("Invalid JSON", ex.Message, Tone.Danger);
        }
    }

    private async Task BrowseVortexFileAsync()
    {
        var path = await Props.PickOpenFileAsync("Select Vortex Backup or vortex.deployment.json", Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), new FileDialogFilter("JSON (*.json)", "*.json"));
        if (!string.IsNullOrWhiteSpace(path))
        {
            _vortexPath = path;
            Rebuild();
        }
    }

    private async Task BrowseVortexFolderAsync()
    {
        var folder = await Props.PickFolderAsync("Select Vortex Staging Folder", Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));
        if (!string.IsNullOrWhiteSpace(folder))
        {
            _vortexPath = folder;
            Rebuild();
        }
    }

    private async Task PreviewVortexAsync()
    {
        if (string.IsNullOrWhiteSpace(_vortexPath))
            return;
        try
        {
            var preview = await VortexImporter.PreviewAsync(_vortexPath.Trim(), Props.Controller.State.Settings);
            _previewRows = preview.Mods.Select(m => new VortexPreviewRow(m.Name, m.Enabled, m.FileCount, m.SourcePath)).ToList();
            _vortexStatus = $"Preview ready: {preview.Mods.Count} mods detected from '{_vortexPath.Trim()}'.";
        }
        catch (Exception ex)
        {
            _vortexStatus = $"Preview failed: {ex.Message}";
        }
        Props.MainWindow.Post(Rebuild);
    }

    private async Task ImportVortexAsync()
    {
        if (string.IsNullOrWhiteSpace(_vortexPath))
            return;
        try
        {
            var res = await VortexImporter.ImportIntoWorkspaceAsync(_vortexPath.Trim(), Props.Controller.State, _vortexCopy, _vortexReplace);
            await Props.Controller.SaveAndRefreshAsync();
            _previewRows = res.Mods.Select(m => new VortexPreviewRow(m.Name, m.Enabled, m.FileCount, m.SourcePath)).ToList();
            _vortexStatus = $"Imported {res.Mods.Count} mods from Vortex.";
            Props.ShowToast("Vortex import complete", $"{res.Mods.Count} mods imported.", Tone.Success);
        }
        catch (Exception ex)
        {
            await Props.ShowInfoAsync("Vortex Import Failed", ex.Message, Tone.Danger);
        }
        Props.MainWindow.Post(Rebuild);
    }
}
