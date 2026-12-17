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

public sealed class ImportExportView : PageCell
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
        var ctrl = ui.Controller;
        var p = GooThemeService.Current;

        if (!_initialDetected)
        {
            _initialDetected = true;
            AutoDetectVortex();
            _jsonText = JsonProfileService.ExportProfileToJson(ctrl.State, ctrl.Plugins);
        }

        int enabledMods = ctrl.State.Mods.Count(m => m.Enabled);
        int activePlugins = ctrl.Plugins.Count(pl => pl.Enabled);
        var settings = ctrl.State.Settings;

        var detectedItems = _detectedVortex.Select(d => new ListViewItem
        {
            Id = d.Path,
            Label = d.Path,
            Caption = d.Kind switch { "StagingFolder" => "Vortex staging folder", _ => d.Kind }
        }).ToList();

        double winW = ui.MainWindow.NativeWidth > 0 ? ui.MainWindow.NativeWidth : 1280;
        bool narrow = winW < 1040;

        Blob jsonCard = SkylightUi.PanelCard(
            p,
            "Portable Skylight JSON Profile",
            $"{ctrl.State.Mods.Count} mods · {activePlugins} active plugins · current priorities included",
            new Column
            {
                Gap = 9,
                Width = Length.Percent(100),
                Children =
                [
                    new TextArea
                    {
                        AccessibilityName = "Profile JSON",
                        Value = _jsonText,
                        MinimumRows = 8,
                        MaximumRows = 18,
                        Style = new Style { Width = Length.Percent(100), Height = narrow ? 190 : 300 },
                        EditorStyle = GooThemeService.ConsoleBoxStyle(p),
                        OnChange = (Action<string>)(v => { _jsonText = v; })
                    },
                    new Row
                    {
                        Gap = 6,
                        FlexWrap = FlexWrap.Wrap,
                        AlignItems = AlignItems.Center,
                        Width = Length.Percent(100),
                        Children =
                        [
                            SkylightUi.Tip(
                                new ActionButton("Copy JSON", (Action)(() =>
                                {
                                    ui.CopyToClipboard(_jsonText);
                                    Props.ShowToast("Profile JSON copied", "Current profile JSON copied to clipboard.", Tone.Info);
                                }), ButtonVariant.Outline) { Density = Density.Compact },
                                "Copy the JSON editor text to the clipboard"),
                            SkylightUi.Tip(
                                new ActionButton("Preview", (Action)PreviewJson, ButtonVariant.Outline) { Density = Density.Compact },
                                "Regenerate the profile JSON from the current workspace"),
                            SkylightUi.Tip(
                                new ActionButton("Export .json", (Action)(() => _ = ExportJsonAsync()), ButtonVariant.Outline) { Density = Density.Compact },
                                "Save the active mod/plugin/LOOT profile to a portable .json file"),
                            SkylightUi.Tip(
                                new ActionButton("Import JSON...", (Action)(() => _ = ImportJsonFileAsync()), ButtonVariant.Primary) { Density = Density.Compact },
                                "Load and apply a saved Skylight JSON profile file"),
                            SkylightUi.Tip(
                                new ActionButton("Import Editor Text", (Action)(() => _ = ImportJsonTextAsync()), ButtonVariant.Outline) { Density = Density.Compact },
                                "Apply the JSON currently edited in the text box above"),
                            SkylightUi.Tip(
                                new Checkbox { Value = _jsonReplace, Label = "Replace existing mods", Density = Density.Compact, OnChange = (Action<bool>)(v => { _jsonReplace = v; Rebuild(); }) },
                                "Checked: replace active mod list. Unchecked: merge with current mods.")
                        ]
                    },
                    new Text
                    {
                        Content = "Paste or edit JSON above, then Import Editor Text. Imported profiles are saved and can be switched at any time.",
                        FontSize = 11,
                        Color = p.TextSecondary,
                        TextWrap = TextWrap.Wrap
                    }
                ]
            });

        Blob vortexCard = SkylightUi.PanelCard(
            p,
            "Migrate from Vortex",
            "Keep your existing downloads and staging folders",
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
                                new ActionButton("Auto-Detect Vortex", (Action)(() => { AutoDetectVortex(); _vortexStatus = _detectedVortex.Count > 0 ? $"Found {_detectedVortex.Count} Vortex source(s)." : "No Vortex sources found."; Rebuild(); }), ButtonVariant.Outline) { Density = Density.Compact },
                                "Scan AppData and ProgramData for Vortex staging and deployment manifests")
                        ]
                    },
                    new Column
                    {
                        Gap = 6,
                        Width = Length.Percent(100),
                        Children = _detectedVortex.Count == 0
                            ? new Blob[]
                            {
                                new Text { Content = "No Vortex install detected yet. Browse for a backup, deployment JSON, or staging folder.", FontSize = 11.5, Color = p.TextSecondary, TextWrap = TextWrap.Wrap }
                            }
                            : new Blob[]
                            {
                                new Container
                                {
                                    DefaultStyle = new Style { Height = 92, Width = Length.Percent(100), BackgroundColor = p.Input, BorderColor = p.Border, BorderWidth = 1, BorderRadius = p.Radius(6) },
                                    Children =
                                    [
                                        new ListView
                                        {
                                            Items = detectedItems,
                                            SelectedId = _vortexPath,
                                            SelectionMode = SelectionMode.Single,
                                            Density = Density.Compact,
                                            Style = SkylightUi.FramelessList(),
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
                                }
                            }
                    },
                    new Row
                    {
                        Gap = 6,
                        Width = Length.Percent(100),
                        Children =
                        [
                            new TextField
                            {
                                AccessibilityName = "Vortex backup or staging path",
                                Value = _vortexPath,
                                Placeholder = "Path to Vortex backup JSON, vortex.deployment.json, or staging folder",
                                Density = Density.Compact,
                                Style = new Style { Flex = 1, MinWidth = 130 },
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
                        FlexWrap = FlexWrap.Wrap,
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
                    new Text { Content = _vortexStatus, FontSize = 11.5, Color = p.TextSecondary, TextWrap = TextWrap.Wrap },
                    new Container
                    {
                        DefaultStyle = new Style { Height = 150, Width = Length.Percent(100) },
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
                                            Children = [new Checkbox { AccessibilityName = r.Name, Value = r.Enabled, Disabled = true, Density = Density.Compact }]
                                        }
                                    },
                                    new DataGridColumn<VortexPreviewRow> { Id = "files", Header = "Files", Width = 66, Value = r => r.FileCount.ToString() },
                                    new DataGridColumn<VortexPreviewRow> { Id = "src", Header = "Staging Path", Flex = 2.0, Value = r => r.SourcePath }
                                ]
                            }
                        ]
                    }
                ]
            });

        Blob snapshotCard = SkylightUi.PanelCard(
            p,
            "Current Profile Snapshot",
            "What is saved in state.json right now",
            new Column
            {
                Gap = 6,
                Width = Length.Percent(100),
                Children =
                [
                    SnapshotRow(p, "Active profile", ctrl.State.ActiveProfileName, mono: false),
                    SnapshotRow(p, "Theme", GooThemeService.Current.DisplayName, mono: false),
                    SnapshotRow(p, "Mods enabled", $"{enabledMods} / {ctrl.State.Mods.Count}", mono: true),
                    SnapshotRow(p, "Plugins active", activePlugins.ToString(), mono: true),
                    SnapshotRow(p, "Overrides detected", ctrl.Graph.Conflicts.Count.ToString(), mono: true),
                    SnapshotRow(p, "Git checkpoints", ctrl.Checkpoints.Count.ToString(), mono: true),
                    SnapshotRow(p, "Category palette", $"{settings.Categories.Count} categories", mono: true)
                ]
            });

        Blob leftCol = new Column
        {
            Flex = 1.1,
            MinWidth = 280,
            Gap = 12,
            Children = [jsonCard]
        };

        Blob rightCol = new Column
        {
            Flex = 0.9,
            MinWidth = 280,
            Gap = 12,
            Children = [snapshotCard, vortexCard]
        };

        Blob body = narrow
            ? new Column { Gap = 12, Width = Length.Percent(100), Children = [jsonCard, snapshotCard, vortexCard] }
            : new Row { Gap = 12, Width = Length.Percent(100), AlignItems = AlignItems.Start, Children = [leftCol, rightCol] };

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
                    Width = Length.Percent(100),
                    Children =
                    [
                        SkylightUi.PageHeader(
                            p,
                            "Import / Export",
                            "Move setups between machines with portable Skylight JSON profiles, or bring an existing Vortex install across.",
                            "skylight-profile-v1"),
                        body
                    ]
                }
            ]
        };
    }

    private static Blob SnapshotRow(SkylightThemePalette p, string key, string value, bool mono)
    {
        return new Row
        {
            Gap = 8,
            Width = Length.Percent(100),
            AlignItems = AlignItems.Center,
            Children =
            [
                new Text { Content = key, FontSize = 11.5, Color = p.TextSecondary, Flex = 1, MinWidth = 0, TextWrap = TextWrap.NoWrap, TextMaxLines = 1, TextTrimming = TextTrimming.Ellipsis },
                new Text
                {
                    Content = value,
                    FontSize = 11.5,
                    FontWeight = 600,
                    FontFamily = mono ? "Consolas" : null,
                    Color = p.TextPrimary,
                    TextWrap = TextWrap.NoWrap,
                    TextMaxLines = 1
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
