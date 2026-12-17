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

internal static class SkylightModalFrame
{
    public static Blob Build(
        GooUiContext ui,
        SkylightThemePalette p,
        string title,
        double preferredWidth,
        double preferredHeight,
        Action onClose,
        Func<double, double, bool, Blob> bodyBuilder,
        Blob? footer = null,
        bool closeOnBackdropClick = true)
    {
        double winW = ui.MainWindow.NativeWidth > 0 ? ui.MainWindow.NativeWidth : 1280;
        double winH = ui.MainWindow.NativeHeight > 0 ? ui.MainWindow.NativeHeight : 800;

        double modalW = Math.Clamp(winW - 48, 300, preferredWidth);
        double modalH = Math.Clamp(winH - 72, 240, preferredHeight);
        bool compactModal = modalW < 540;

        var innerChildren = new List<Blob>
        {
            new Row
            {
                Gap = 8,
                AlignItems = AlignItems.Center,
                Width = Length.Percent(100),
                Children =
                [
                    new Text
                    {
                        Content = title,
                        FontSize = 15.5,
                        FontWeight = 600,
                        Color = p.TextPrimary,
                        Flex = 1,
                        MinWidth = 0,
                        TextWrap = TextWrap.NoWrap,
                        TextMaxLines = 1,
                        TextTrimming = TextTrimming.Ellipsis
                    },
                    SkylightUi.Tip(
                        new IconButton
                        {
                            Icon = SkylightIcons.Remove(p.TextSecondary, 14),
                            Variant = ButtonVariant.Outline,
                            Density = Density.Compact,
                            AccessibilityName = "Close Dialog",
                            OnClick = onClose
                        },
                        "Close (Esc)")
                ]
            },
            new Container
            {
                DefaultStyle = new Style
                {
                    Flex = 1,
                    MinHeight = 0,
                    Width = Length.Percent(100),
                    Overflow = Overflow.Hidden
                },
                Children = [bodyBuilder(modalW - 32, modalH - (footer != null ? 102 : 68), compactModal)]
            }
        };

        if (footer != null)
        {
            innerChildren.Add(new Container
            {
                DefaultStyle = new Style { Width = Length.Percent(100) },
                Children = [footer]
            });
        }

        bool swallowCardClick = false;
        var card = new Container
        {
            DefaultStyle = new Style
            {
                Width = modalW,
                Height = modalH,
                MaxWidth = Length.Percent(95),
                MaxHeight = Length.Percent(92),
                BackgroundColor = p.Card,
                BorderColor = p.Border,
                BorderWidth = 1,
                BorderRadius = p.Radius(10),
                Padding = new Edges(14, 16),
                Overflow = Overflow.Hidden
            },
            OnPointerDown = (Action<PointerEvent>)(_ => { swallowCardClick = true; }),
            Children =
            [
                new Column
                {
                    Gap = 10,
                    Width = Length.Percent(100),
                    Height = Length.Percent(100),
                    Children = innerChildren
                }
            ]
        };

        return new Container
        {
            DefaultStyle = new Style
            {
                Position = PositionType.Absolute,
                Inset = 0,
                Width = Length.Percent(100),
                Height = Length.Percent(100),
                BackgroundColor = Color.Black.WithAlpha(0.58),
                AlignItems = AlignItems.Center,
                JustifyContent = JustifyContent.Center
            },
            OnPointerDown = (Action<PointerEvent>)(pe =>
            {
                if (closeOnBackdropClick && pe.Button == PointerButton.Primary && !swallowCardClick)
                    onClose();
                swallowCardClick = false;
            }),
            Children = [card]
        };
    }
}

public sealed class LaunchConfigModalCell : Cell<GooUiContext>
{
    private bool _loaded;
    private List<LaunchTarget> _targets = new();
    private string? _selectedId;

    protected override void Mounted()
    {
        base.Mounted();
        Props.MainWindow.MetricsChanged += OnMetricsChanged;
    }

    protected override void Unmounting()
    {
        Props.MainWindow.MetricsChanged -= OnMetricsChanged;
        base.Unmounting();
    }

    private void OnMetricsChanged(WindowMetrics _) => Props.MainWindow.Post(Rebuild);

    protected override Blob Build()
    {
        var ui = Props;
        var p = GooThemeService.Current;

        if (!_loaded)
        {
            _loaded = true;
            _targets = ui.Controller.State.Settings.LaunchTargets
                .Select(t => new LaunchTarget
                {
                    Id = t.Id,
                    Name = t.Name,
                    ExecutablePath = t.ExecutablePath,
                    Arguments = t.Arguments,
                    WorkingDirectory = t.WorkingDirectory,
                    ShowInQuickLaunch = t.ShowInQuickLaunch,
                    IsPrimary = t.IsPrimary,
                    IconName = t.IconName
                })
                .ToList();
            _selectedId = _targets.FirstOrDefault()?.Id;
        }

        var items = _targets.Select(t => new ListViewItem
        {
            Id = t.Id,
            Label = (string.IsNullOrWhiteSpace(t.Name) ? "(Unnamed)" : t.Name) + (t.IsPrimary ? " [Primary]" : ""),
            Caption = string.IsNullOrWhiteSpace(t.ExecutablePath) ? "(Path not set)" : t.ExecutablePath
        }).ToList();

        var cur = _targets.FirstOrDefault(t => t.Id == _selectedId);

        Blob footer = new Row
        {
            Gap = 8,
            FlexWrap = FlexWrap.Wrap,
            Width = Length.Percent(100),
            Children =
            [
                SkylightUi.Tip(new ActionButton("Detect Defaults", (Action)DetectDefaults, ButtonVariant.Outline) { Density = Density.Compact }, "Auto-add SKSE64, SkyrimSE.exe, and LOOT if found"),
                SkylightUi.Spacer(),
                SkylightUi.Tip(new ActionButton("Save & Close", (Action)(() => _ = SaveAndCloseAsync()), ButtonVariant.Primary) { Density = Density.Compact }, "Save changes and update Quick Launch immediately"),
                new ActionButton("Cancel", (Action)CloseOnly, ButtonVariant.Outline) { Density = Density.Compact }
            ]
        };

        return SkylightModalFrame.Build(
            ui,
            p,
            "Configure Launch Executables",
            720,
            450,
            CloseOnly,
            (innerW, innerH, compactModal) =>
            {
                Blob listCol = new Column
                {
                    Gap = 8,
                    Width = compactModal ? Length.Percent(100) : Math.Min(230, innerW * 0.36),
                    Height = compactModal ? 145 : Length.Percent(100),
                    Children =
                    [
                        new Container
                        {
                            DefaultStyle = new Style { Flex = 1, MinHeight = 0, BackgroundColor = p.Input, BorderColor = p.Border, BorderWidth = 1, BorderRadius = p.Radius(6) },
                            Children =
                            [
                                new ListView
                                {
                                    Items = items,
                                    SelectedId = _selectedId,
                                    SelectionMode = SelectionMode.Single,
                                    Density = Density.Compact,
                                    Style = SkylightUi.FramelessList(),
                                    OnSelect = (Action<string?>)(id => { _selectedId = id; Rebuild(); })
                                }
                            ]
                        },
                        new Row
                        {
                            Gap = 4,
                            FlexWrap = FlexWrap.Wrap,
                            Children =
                            [
                                SkylightUi.Tip(new ActionButton("Add .exe", (Action)(() => _ = AddExeAsync()), ButtonVariant.Outline) { Density = Density.Compact }, "Browse for a game launcher or tool .exe"),
                                SkylightUi.Tip(new ActionButton("Remove", (Action)RemoveCurrent, ButtonVariant.Danger) { Density = Density.Compact, Disabled = cur == null }, "Remove selected launch target"),
                                SkylightUi.Tip(new ActionButton("Up", (Action)(() => MoveCurrent(-1)), ButtonVariant.Outline) { Density = Density.Compact, Disabled = cur == null }, "Move launch target earlier"),
                                SkylightUi.Tip(new ActionButton("Down", (Action)(() => MoveCurrent(+1)), ButtonVariant.Outline) { Density = Density.Compact, Disabled = cur == null }, "Move launch target later")
                            ]
                        }
                    ]
                };

                Blob editorFields = cur == null
                    ? new Text { Content = "Select or add a launch target.", Color = p.TextSecondary }
                    : new Column
                    {
                        Gap = 8,
                        Width = Length.Percent(100),
                        Children =
                        [
                            new TextField { Label = "Display Name", Value = cur.Name, Density = Density.Compact, Style = new Style { Width = Length.Percent(100) }, OnChange = (Action<string>)(v => { cur.Name = v; Rebuild(); }) },
                            new Row
                            {
                                Gap = 6,
                                AlignItems = AlignItems.End,
                                Width = Length.Percent(100),
                                Children =
                                [
                                    new TextField { Label = "Executable (.exe) Path", Value = cur.ExecutablePath, Density = Density.Compact, Style = new Style { Flex = 1, MinWidth = 0 }, OnChange = (Action<string>)(v => { cur.ExecutablePath = v; Rebuild(); }) },
                                    new ActionButton("Browse", (Action)(() => _ = BrowseExeAsync(cur)), ButtonVariant.Outline) { Density = Density.Compact }
                                ]
                            },
                            new TextField { Label = "Arguments (Optional)", Value = cur.Arguments ?? "", Density = Density.Compact, Style = new Style { Width = Length.Percent(100) }, OnChange = (Action<string>)(v => { cur.Arguments = string.IsNullOrWhiteSpace(v) ? null : v; Rebuild(); }) },
                            new Row
                            {
                                Gap = 6,
                                AlignItems = AlignItems.End,
                                Width = Length.Percent(100),
                                Children =
                                [
                                    new TextField { Label = "Working Directory (Optional)", Value = cur.WorkingDirectory ?? "", Density = Density.Compact, Style = new Style { Flex = 1, MinWidth = 0 }, OnChange = (Action<string>)(v => { cur.WorkingDirectory = string.IsNullOrWhiteSpace(v) ? null : v; Rebuild(); }) },
                                    new ActionButton("Browse", (Action)(() => _ = BrowseWorkDirAsync(cur)), ButtonVariant.Outline) { Density = Density.Compact }
                                ]
                            },
                            new Checkbox { Value = cur.ShowInQuickLaunch, Label = "Show in Quick Launch rail", Density = Density.Compact, OnChange = (Action<bool>)(v => { cur.ShowInQuickLaunch = v; Rebuild(); }) },
                            new Checkbox
                            {
                                Value = cur.IsPrimary,
                                Label = "Primary launch button (accent)",
                                Density = Density.Compact,
                                OnChange = (Action<bool>)(v =>
                                {
                                    foreach (var other in _targets)
                                        other.IsPrimary = v && other.Id == cur.Id;
                                    Rebuild();
                                })
                            }
                        ]
                    };

                Blob rightCard = new Container
                {
                    DefaultStyle = new Style
                    {
                        Flex = compactModal ? 0 : 1,
                        MinWidth = 0,
                        Width = compactModal ? Length.Percent(100) : Length.Auto,
                        Height = compactModal ? Length.Auto : Length.Percent(100),
                        OverflowY = compactModal ? Overflow.Hidden : Overflow.Scroll,
                        BackgroundColor = p.Surface,
                        BorderColor = p.Border,
                        BorderWidth = 1,
                        BorderRadius = p.Radius(8),
                        Padding = 12
                    },
                    Children = [editorFields]
                };

                return compactModal
                    ? new Container
                    {
                        DefaultStyle = new Style { Width = Length.Percent(100), Height = Length.Percent(100), OverflowY = Overflow.Scroll },
                        Children = [new Column { Gap = 10, Width = Length.Percent(100), Children = [listCol, rightCard] }]
                    }
                    : new Row
                    {
                        Gap = 12,
                        Width = Length.Percent(100),
                        Height = Length.Percent(100),
                        Children = [listCol, rightCard]
                    };
            },
            footer);
    }

    private async Task AddExeAsync()
    {
        var path = await Props.PickOpenFileAsync("Select Executable", Props.Controller.State.Settings.GamePath, new FileDialogFilter("Executables (*.exe)", "*.exe"));
        if (string.IsNullOrWhiteSpace(path))
            return;

        var name = Path.GetFileNameWithoutExtension(path);
        var added = new LaunchTarget
        {
            Name = name.Equals("skse64_loader", StringComparison.OrdinalIgnoreCase) ? "SKSE64" : name,
            ExecutablePath = path,
            WorkingDirectory = Path.GetDirectoryName(path),
            ShowInQuickLaunch = true,
            IsPrimary = _targets.Count == 0
        };
        _targets.Add(added);
        _selectedId = added.Id;
        Props.MainWindow.Post(Rebuild);
    }

    private void RemoveCurrent()
    {
        if (_selectedId == null)
            return;
        _targets.RemoveAll(t => t.Id == _selectedId);
        if (_targets.Count > 0 && _targets.All(t => !t.IsPrimary))
            _targets[0].IsPrimary = true;
        _selectedId = _targets.FirstOrDefault()?.Id;
        Rebuild();
    }

    private void MoveCurrent(int delta)
    {
        int idx = _targets.FindIndex(t => t.Id == _selectedId);
        if (idx < 0)
            return;
        int next = Math.Clamp(idx + delta, 0, _targets.Count - 1);
        if (next == idx)
            return;
        var item = _targets[idx];
        _targets.RemoveAt(idx);
        _targets.Insert(next, item);
        Rebuild();
    }

    private async Task BrowseExeAsync(LaunchTarget cur)
    {
        var path = await Props.PickOpenFileAsync("Select Executable", Props.Controller.State.Settings.GamePath, new FileDialogFilter("Executables (*.exe)", "*.exe"));
        if (!string.IsNullOrWhiteSpace(path))
        {
            cur.ExecutablePath = path;
            if (string.IsNullOrWhiteSpace(cur.WorkingDirectory))
                cur.WorkingDirectory = Path.GetDirectoryName(path);
            Props.MainWindow.Post(Rebuild);
        }
    }

    private async Task BrowseWorkDirAsync(LaunchTarget cur)
    {
        var dir = await Props.PickFolderAsync("Select Working Directory", cur.WorkingDirectory ?? Props.Controller.State.Settings.GamePath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            cur.WorkingDirectory = dir;
            Props.MainWindow.Post(Rebuild);
        }
    }

    private void DetectDefaults()
    {
        foreach (var d in PathDetector.DetectDefaultLaunchTargets(Props.Controller.State.Settings))
        {
            var existing = _targets.FirstOrDefault(t => t.Id == d.Id || t.Name.Equals(d.Name, StringComparison.OrdinalIgnoreCase));
            if (existing == null)
                _targets.Add(d);
            else if (string.IsNullOrWhiteSpace(existing.ExecutablePath) && !string.IsNullOrWhiteSpace(d.ExecutablePath))
                existing.ExecutablePath = d.ExecutablePath;
        }
        _selectedId ??= _targets.FirstOrDefault()?.Id;
        Rebuild();
    }

    private async Task SaveAndCloseAsync()
    {
        Props.Controller.State.Settings.LaunchTargets = _targets;
        await Props.Controller.SaveOnlyAsync();
        CloseOnly();
        Props.ShowToast("Launch targets saved", "Quick Launch bar updated.", Tone.Success);
    }

    private void CloseOnly()
    {
        Props.LaunchConfigOpen = false;
        Props.NotifyChanged();
    }
}

public sealed class CategoryEditorModalCell : Cell<GooUiContext>
{
    private static readonly string[] SwatchHexes =
    [
        "#3B82F6", "#06B6D4", "#10B981", "#22C55E",
        "#F59E0B", "#F97316", "#EF4444", "#EC4899",
        "#A855F7", "#8B5CF6", "#64748B", "#94A3B8"
    ];

    private bool _loaded;
    private List<ModCategoryDefinition> _cats = new();
    private string? _selectedName;

    protected override void Mounted()
    {
        base.Mounted();
        Props.MainWindow.MetricsChanged += OnMetricsChanged;
    }

    protected override void Unmounting()
    {
        Props.MainWindow.MetricsChanged -= OnMetricsChanged;
        base.Unmounting();
    }

    private void OnMetricsChanged(WindowMetrics _) => Props.MainWindow.Post(Rebuild);

    protected override Blob Build()
    {
        var ui = Props;
        var p = GooThemeService.Current;

        if (!_loaded)
        {
            _loaded = true;
            _cats = ui.Controller.State.Settings.Categories
                .OrderBy(c => c.SortOrder)
                .Select(c => new ModCategoryDefinition { Name = c.Name, ColorHex = c.ColorHex, SortOrder = c.SortOrder })
                .ToList();
            _selectedName = _cats.FirstOrDefault()?.Name;
        }

        var cur = _cats.FirstOrDefault(c => c.Name == _selectedName);

        var listItems = _cats.Select(c => new ListViewItem
        {
            Id = c.Name,
            Label = c.Name,
            Leading = new Container { DefaultStyle = new Style { Width = 12, Height = 12, BorderRadius = p.Radius(6), BackgroundColor = GooThemeService.ParseHex(c.ColorHex, p.Accent) } }
        }).ToList();

        var swatches = SwatchHexes.Select(hex =>
        {
            var c = GooThemeService.ParseHex(hex, p.Accent);
            return (Blob)SkylightUi.Press(new Container
            {
                DefaultStyle = new Style
                {
                    Width = 26,
                    Height = 26,
                    BorderRadius = p.Radius(6),
                    BackgroundColor = c,
                    BorderColor = string.Equals(cur?.ColorHex, hex, StringComparison.OrdinalIgnoreCase) ? p.TextPrimary : p.Border,
                    BorderWidth = string.Equals(cur?.ColorHex, hex, StringComparison.OrdinalIgnoreCase) ? 2 : 1,
                    Cursor = Cursor.Pointer
                },
                OnClick = (Action)(() => { if (cur != null) { cur.ColorHex = hex; Rebuild(); } })
            }, $"Use color {hex}", string.Equals(cur?.ColorHex, hex, StringComparison.OrdinalIgnoreCase));
        }).ToList();

        Blob footer = new Row
        {
            Gap = 8,
            FlexWrap = FlexWrap.Wrap,
            Width = Length.Percent(100),
            Children =
            [
                SkylightUi.Spacer(),
                new ActionButton("Save & Close", (Action)(() => _ = SaveAsync()), ButtonVariant.Primary) { Density = Density.Compact },
                new ActionButton("Cancel", (Action)CloseOnly, ButtonVariant.Outline) { Density = Density.Compact }
            ]
        };

        return SkylightModalFrame.Build(
            ui,
            p,
            "Manage Categories & Color Tags",
            600,
            400,
            CloseOnly,
            (innerW, innerH, compactModal) =>
            {
                Blob leftCol = new Column
                {
                    Gap = 8,
                    Width = compactModal ? Length.Percent(100) : Math.Min(210, innerW * 0.38),
                    Height = compactModal ? 135 : Length.Percent(100),
                    Children =
                    [
                        new Container
                        {
                            DefaultStyle = new Style { Flex = 1, MinHeight = 0, BackgroundColor = p.Input, BorderColor = p.Border, BorderWidth = 1, BorderRadius = p.Radius(6) },
                            Children =
                            [
                                new ListView
                                {
                                    Items = listItems,
                                    SelectedId = _selectedName,
                                    SelectionMode = SelectionMode.Single,
                                    Density = Density.Compact,
                                    Style = SkylightUi.FramelessList(),
                                    OnSelect = (Action<string?>)(n => { _selectedName = n; Rebuild(); })
                                }
                            ]
                        },
                        new Row
                        {
                            Gap = 6,
                            Children =
                            [
                                SkylightUi.Tip(new ActionButton("Add", (Action)AddCategory, ButtonVariant.Outline) { Density = Density.Compact }, "Create a new custom mod category & color tag"),
                                SkylightUi.Tip(new ActionButton("Delete", (Action)DeleteCategory, ButtonVariant.Danger) { Density = Density.Compact, Disabled = cur == null }, "Delete selected category")
                            ]
                        }
                    ]
                };

                Blob rightCard = new Container
                {
                    DefaultStyle = new Style
                    {
                        Flex = compactModal ? 0 : 1,
                        MinWidth = 0,
                        Width = compactModal ? Length.Percent(100) : Length.Auto,
                        Height = compactModal ? Length.Auto : Length.Percent(100),
                        OverflowY = compactModal ? Overflow.Hidden : Overflow.Scroll,
                        BackgroundColor = p.Surface,
                        BorderColor = p.Border,
                        BorderWidth = 1,
                        BorderRadius = p.Radius(8),
                        Padding = 12
                    },
                    Children =
                    [
                        cur == null
                            ? new Text { Content = "Select a category.", Color = p.TextSecondary }
                            : new Column
                            {
                                Gap = 10,
                                Width = Length.Percent(100),
                                Children =
                                [
                                    new TextField
                                    {
                                        Label = "Category Name",
                                        Value = cur.Name,
                                        Density = Density.Compact,
                                        Style = new Style { Width = Length.Percent(100) },
                                        OnChange = (Action<string>)(v => { cur.Name = v; _selectedName = v; Rebuild(); })
                                    },
                                    new Row
                                    {
                                        Gap = 8,
                                        AlignItems = AlignItems.End,
                                        Width = Length.Percent(100),
                                        Children =
                                        [
                                            new TextField { Label = "Color Hex (#RRGGBB)", Value = cur.ColorHex, Density = Density.Compact, Style = new Style { Flex = 1, MinWidth = 0 }, OnChange = (Action<string>)(v => { cur.ColorHex = v; Rebuild(); }) },
                                            new Container { DefaultStyle = new Style { Width = 32, Height = 32, BorderRadius = p.Radius(6), BackgroundColor = GooThemeService.ParseHex(cur.ColorHex, p.Accent), BorderColor = p.Border, BorderWidth = 1 } }
                                        ]
                                    },
                                    new Text { Content = "Preset Swatches", FontSize = 12, FontWeight = 500, Color = p.TextSecondary },
                                    new Row { Gap = 6, FlexWrap = FlexWrap.Wrap, Width = Length.Percent(100), Children = swatches }
                                ]
                            }
                    ]
                };

                return compactModal
                    ? new Container
                    {
                        DefaultStyle = new Style { Width = Length.Percent(100), Height = Length.Percent(100), OverflowY = Overflow.Scroll },
                        Children = [new Column { Gap = 10, Width = Length.Percent(100), Children = [leftCol, rightCard] }]
                    }
                    : new Row
                    {
                        Gap = 12,
                        Width = Length.Percent(100),
                        Height = Length.Percent(100),
                        Children = [leftCol, rightCard]
                    };
            },
            footer);
    }

    private void AddCategory()
    {
        var idx = _cats.Count + 1;
        var added = new ModCategoryDefinition { Name = $"Custom {idx}", ColorHex = SwatchHexes[idx % SwatchHexes.Length], SortOrder = idx };
        _cats.Add(added);
        _selectedName = added.Name;
        Rebuild();
    }

    private void DeleteCategory()
    {
        if (_selectedName == null || _cats.Count <= 1)
            return;
        _cats.RemoveAll(c => c.Name == _selectedName);
        _selectedName = _cats.FirstOrDefault()?.Name;
        Rebuild();
    }

    private async Task SaveAsync()
    {
        for (int i = 0; i < _cats.Count; i++)
            _cats[i].SortOrder = i;
        Props.Controller.State.Settings.Categories = _cats;
        await Props.Controller.SaveOnlyAsync();
        CloseOnly();
        Props.ShowToast("Categories saved", $"{_cats.Count} categories active.", Tone.Success);
    }

    private void CloseOnly()
    {
        Props.CategoryEditorOpen = false;
        Props.NotifyChanged();
    }
}

public sealed class ProfileManagerModalCell : Cell<GooUiContext>
{
    private string? _selectedProfile;
    private string _newName = string.Empty;
    private string _newTheme = "Midnight";
    private bool _copyCurrent = true;
    private string _renameText = string.Empty;
    private string? _lastSelectedForRename;

    protected override void Mounted()
    {
        base.Mounted();
        Props.MainWindow.MetricsChanged += OnWindowMetricsChanged;
    }

    protected override void Unmounting()
    {
        Props.MainWindow.MetricsChanged -= OnWindowMetricsChanged;
        base.Unmounting();
    }

    private void OnWindowMetricsChanged(WindowMetrics _) => Props.MainWindow.Post(Rebuild);

    protected override Blob Build()
    {
        var ui = Props;
        var ctrl = ui.Controller;
        var p = GooThemeService.Current;

        var profiles = ctrl.State.Profiles;
        _selectedProfile ??= ctrl.State.ActiveProfileName;
        var selected = profiles.FirstOrDefault(pr => pr.Name.Equals(_selectedProfile, StringComparison.OrdinalIgnoreCase))
            ?? profiles.FirstOrDefault();

        if (selected != null && !string.Equals(_lastSelectedForRename, selected.Name, StringComparison.Ordinal))
        {
            _lastSelectedForRename = selected.Name;
            _renameText = selected.Name;
            _selectedProfile = selected.Name;
        }

        if (string.IsNullOrWhiteSpace(_newTheme))
            _newTheme = ctrl.State.Settings.Theme;

        var listItems = profiles.Select(pr =>
        {
            bool isActive = pr.Name.Equals(ctrl.State.ActiveProfileName, StringComparison.OrdinalIgnoreCase);
            var th = GooThemeService.Resolve(pr.Theme);
            int enabledCount = pr.ModStates.Count(m => m.Enabled);
            return new ListViewItem
            {
                Id = pr.Name,
                Label = isActive ? $"{pr.Name} (Active)" : pr.Name,
                Caption = $"{enabledCount} mods • Theme: {th.DisplayName}",
                Leading = new Container
                {
                    DefaultStyle = new Style
                    {
                        Width = 12,
                        Height = 12,
                        BorderRadius = p.Radius(6),
                        BackgroundColor = th.Accent,
                        BorderColor = isActive ? p.TextPrimary : th.Border,
                        BorderWidth = isActive ? 2 : 1
                    }
                }
            };
        }).ToList();

        var themeItems = GooThemeService.BuiltInThemes
            .Select(t => new SelectionItem(t.Id, $"{t.DisplayName} ({(t.IsLight ? "Light" : "Dark")})"))
            .ToList();

        Blob rightPane;
        if (selected == null)
        {
            rightPane = new Text { Content = "No profile selected.", Color = p.TextSecondary };
        }
        else
        {
            bool isActive = selected.Name.Equals(ctrl.State.ActiveProfileName, StringComparison.OrdinalIgnoreCase);
            var selectedTheme = GooThemeService.Resolve(selected.Theme);

            rightPane = new Column
            {
                Gap = 10,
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
                            new Text { Content = selected.Name, FontSize = 15.5, FontWeight = 600, Color = p.TextPrimary, Flex = 1, MinWidth = 0, TextTrimming = TextTrimming.Ellipsis },
                            SkylightUi.Tip(
                                new ActionButton(isActive ? "Active" : "Switch To", (Action)(() => _ = ActivateAsync(selected.Name)), ButtonVariant.Primary)
                                {
                                    Density = Density.Compact,
                                    Disabled = isActive
                                },
                                "Activate this profile, restore its mod/plugin order, and apply its theme")
                        ]
                    },
                    new Text
                    {
                        Content = $"{selected.ModStates.Count(m => m.Enabled)} active mods • {selected.PluginOrder.Count} plugins • Updated {selected.UpdatedAtUtc.ToLocalTime():MMM dd HH:mm}",
                        FontSize = 11.5,
                        Color = p.TextSecondary,
                        TextWrap = TextWrap.Wrap
                    },
                    new Row
                    {
                        Gap = 6,
                        AlignItems = AlignItems.End,
                        FlexWrap = FlexWrap.Wrap,
                        Width = Length.Percent(100),
                        Children =
                        [
                            SkylightUi.Tip(
                                new TextField
                                {
                                    Label = "Rename Profile",
                                    Value = _renameText,
                                    Density = Density.Compact,
                                    Style = new Style { Width = Length.Percent(100) },
                                    OnChange = (Action<string>)(v => { _renameText = v; Rebuild(); })
                                },
                                "Enter a new name for the selected profile",
                                wrapperStyle: new Style { Flex = 1, MinWidth = 120 }),
                            SkylightUi.Tip(
                                new ActionButton("Rename", (Action)(() => _ = RenameSelectedAsync(selected.Name)), ButtonVariant.Outline) { Density = Density.Compact },
                                "Save the new profile name")
                        ]
                    },
                    new Column
                    {
                        Gap = 4,
                        Width = Length.Percent(100),
                        Children =
                        [
                            new Text { Content = "Profile Theme", FontSize = 12, FontWeight = 500, Color = p.TextSecondary },
                            SkylightUi.Tip(
                                new ComboBox
                                {
                                    AccessibilityName = "Profile theme",
                                    Items = themeItems,
                                    SelectedId = selectedTheme.Id,
                                    Density = Density.Compact,
                                    Style = new Style { Width = Length.Percent(100) },
                                    OnSelect = (Action<string>)(tid => _ = SetThemeAsync(selected.Name, tid))
                                },
                                "Assign a theme specifically to this profile (applied automatically when switched)",
                                wrapperStyle: new Style { Width = Length.Percent(100) })
                        ]
                    },
                    new Container { DefaultStyle = new Style { Height = 1, Width = Length.Percent(100), BackgroundColor = p.Border, Margin = new Edges(2, 0) } },
                    new Text { Content = "Create New Profile", FontSize = 12.5, FontWeight = 600, Color = p.TextPrimary },
                    new Row
                    {
                        Gap = 6,
                        Width = Length.Percent(100),
                        FlexWrap = FlexWrap.Wrap,
                        AlignItems = AlignItems.Center,
                        Children =
                        [
                            SkylightUi.Tip(
                                new TextField
                                {
                                    AccessibilityName = "New profile name",
                                    Value = _newName,
                                    Placeholder = "New profile name...",
                                    Density = Density.Compact,
                                    Style = new Style { Width = Length.Percent(100) },
                                    OnChange = (Action<string>)(v => { _newName = v; Rebuild(); })
                                },
                                "Name for the new mod & theme profile",
                                wrapperStyle: new Style { Flex = 1, MinWidth = 130 }),
                            SkylightUi.Tip(
                                new ComboBox
                                {
                                    AccessibilityName = "New profile theme",
                                    Items = themeItems,
                                    SelectedId = _newTheme,
                                    Density = Density.Compact,
                                    Style = new Style { Width = 148 },
                                    OnSelect = (Action<string>)(tid => { _newTheme = tid; Rebuild(); })
                                },
                                "Initial color theme for the new profile")
                        ]
                    },
                    new Row
                    {
                        Gap = 8,
                        FlexWrap = FlexWrap.Wrap,
                        AlignItems = AlignItems.Center,
                        Width = Length.Percent(100),
                        Children =
                        [
                            SkylightUi.Tip(
                                new Checkbox
                                {
                                    Value = _copyCurrent,
                                    Label = "Copy current mods & load order",
                                    Density = Density.Compact,
                                    OnChange = (Action<bool>)(v => { _copyCurrent = v; Rebuild(); })
                                },
                                "Checked: clone active mods/priorities. Unchecked: start with all mods disabled."),
                            SkylightUi.Spacer(),
                            SkylightUi.Tip(
                                new ActionButton("Create & Switch", (Action)(() => _ = CreateAsync()), ButtonVariant.Primary) { Density = Density.Compact },
                                "Create this profile and immediately switch to it")
                        ]
                    }
                ]
            };
        }

        Blob footer = new Row
        {
            Gap = 8,
            FlexWrap = FlexWrap.Wrap,
            AlignItems = AlignItems.Center,
            Width = Length.Percent(100),
            Children =
            [
                new Text { Content = "Esc to close • Profiles share Staging files cleanly.", FontSize = 11.5, Color = p.TextSecondary, Flex = 1, MinWidth = 0, TextTrimming = TextTrimming.Ellipsis },
                SkylightUi.Tip(new ActionButton("Close", (Action)CloseOnly, ButtonVariant.Outline) { Density = Density.Compact }, "Close Manage Profiles dialog (Esc)")
            ]
        };

        return SkylightModalFrame.Build(
            ui,
            p,
            "Manage Profiles & Per-Profile Themes",
            720,
            490,
            CloseOnly,
            (innerW, innerH, compactModal) =>
            {
                Blob leftPane = new Column
                {
                    Gap = 8,
                    Width = compactModal ? Length.Percent(100) : Math.Min(230, innerW * 0.35),
                    Height = compactModal ? 138 : Length.Percent(100),
                    Children =
                    [
                        new Container
                        {
                            DefaultStyle = new Style { Flex = 1, MinHeight = 0, BackgroundColor = p.Input, BorderColor = p.Border, BorderWidth = 1, BorderRadius = p.Radius(6) },
                            Children =
                            [
                                new ListView
                                {
                                    Items = listItems,
                                    SelectedId = selected?.Name,
                                    SelectionMode = SelectionMode.Single,
                                    Density = Density.Compact,
                                    RowHeight = 44,
                                    Style = SkylightUi.FramelessList(),
                                    OnSelect = (Action<string?>)(n => { _selectedProfile = n; Rebuild(); })
                                }
                            ]
                        },
                        new Row
                        {
                            Gap = 6,
                            Children =
                            [
                                SkylightUi.Tip(
                                    new ActionButton("Delete", (Action)(() => { if (selected != null) _ = DeleteAsync(selected.Name); }), ButtonVariant.Danger)
                                    {
                                        Density = Density.Compact,
                                        Disabled = selected == null || profiles.Count <= 1
                                    },
                                    "Delete selected profile (shared mod files remain on disk)")
                            ]
                        }
                    ]
                };

                Blob rightCard = new Container
                {
                    DefaultStyle = new Style
                    {
                        Flex = compactModal ? 0 : 1,
                        MinWidth = 0,
                        Width = compactModal ? Length.Percent(100) : Length.Auto,
                        Height = compactModal ? Length.Auto : Length.Percent(100),
                        OverflowY = compactModal ? Overflow.Hidden : Overflow.Scroll,
                        BackgroundColor = p.Surface,
                        BorderColor = p.Border,
                        BorderWidth = 1,
                        BorderRadius = p.Radius(8),
                        Padding = 12
                    },
                    Children = [rightPane]
                };

                return compactModal
                    ? new Container
                    {
                        DefaultStyle = new Style { Width = Length.Percent(100), Height = Length.Percent(100), OverflowY = Overflow.Scroll },
                        Children = [new Column { Gap = 10, Width = Length.Percent(100), Children = [leftPane, rightCard] }]
                    }
                    : new Row
                    {
                        Gap = 12,
                        Width = Length.Percent(100),
                        Height = Length.Percent(100),
                        Children = [leftPane, rightCard]
                    };
            },
            footer);
    }

    private async Task ActivateAsync(string name)
    {
        await Props.Controller.SwitchProfileAsync(name);
        Props.MainWindow.Post(() =>
        {
            GooThemeService.ApplyToWindow(Props.MainWindow, Props.Controller.State.Settings.Theme, Props.Controller.State.Settings.DisableRounding);
            _selectedProfile = name;
            Props.ShowToast("Profile switched", $"Now using '{name}'.", Tone.Info);
            Rebuild();
        });
    }

    private async Task RenameSelectedAsync(string oldName)
    {
        try
        {
            var next = _renameText.Trim();
            await Props.Controller.RenameProfileAsync(oldName, next);
            _selectedProfile = next;
            _lastSelectedForRename = next;
            Props.ShowToast("Profile renamed", $"Renamed '{oldName}' -> '{next}'.", Tone.Success);
            Props.MainWindow.Post(Rebuild);
        }
        catch (Exception ex)
        {
            await Props.ShowInfoAsync("Rename Profile Failed", ex.Message, Tone.Warning);
        }
    }

    private async Task SetThemeAsync(string profileName, string themeId)
    {
        await Props.Controller.SetProfileThemeAsync(profileName, themeId);
        Props.MainWindow.Post(() =>
        {
            if (profileName.Equals(Props.Controller.State.ActiveProfileName, StringComparison.OrdinalIgnoreCase))
                GooThemeService.ApplyToWindow(Props.MainWindow, themeId, Props.Controller.State.Settings.DisableRounding);
            Rebuild();
        });
    }

    private async Task CreateAsync()
    {
        try
        {
            var created = await Props.Controller.CreateProfileAsync(_newName, _newTheme, _copyCurrent, switchTo: true);
            Props.MainWindow.Post(() =>
            {
                _selectedProfile = created.Name;
                _newName = string.Empty;
                GooThemeService.ApplyToWindow(Props.MainWindow, created.Theme, Props.Controller.State.Settings.DisableRounding);
                Props.ShowToast("Profile created", $"Switched to '{created.Name}' ({created.Theme}).", Tone.Success);
                Rebuild();
            });
        }
        catch (Exception ex)
        {
            await Props.ShowInfoAsync("Create Profile Failed", ex.Message, Tone.Warning);
        }
    }

    private async Task DeleteAsync(string profileName)
    {
        if (!await Props.ShowConfirmAsync("Delete Profile", $"Delete profile '{profileName}'?\n\nInstalled mod folders remain intact.", "Delete", Tone.Danger))
            return;

        try
        {
            var active = await Props.Controller.DeleteProfileAsync(profileName);
            Props.MainWindow.Post(() =>
            {
                _selectedProfile = active;
                GooThemeService.ApplyToWindow(Props.MainWindow, Props.Controller.State.Settings.Theme, Props.Controller.State.Settings.DisableRounding);
                Rebuild();
            });
        }
        catch (Exception ex)
        {
            await Props.ShowInfoAsync("Cannot Delete Profile", ex.Message, Tone.Warning);
        }
    }

    private void CloseOnly()
    {
        Props.ProfileManagerOpen = false;
        Props.NotifyChanged();
    }
}

public sealed class ColumnVisibilityModalCell : Cell<GooUiContext>
{
    public static readonly (string Id, string Label, string Description)[] OptionalColumns =
    [
        ("prio", "Priority (#)", "Numeric load priority bar & index"),
        ("ver", "Version (Ver)", "Installed mod version string"),
        ("cat", "Category", "Color-coded category badge pills"),
        ("files", "Files", "Total deployed file count per mod"),
        ("over", "Overrides", "File conflict wins / overridden edge counters"),
        ("plugins", "Plugins", ".esm / .esl / .esp files included with the mod"),
        ("source", "Source", "Install origin (Local, Nexus Mods, Vortex, etc.)")
    ];

    protected override void Mounted()
    {
        base.Mounted();
        Props.MainWindow.MetricsChanged += OnMetricsChanged;
    }

    protected override void Unmounting()
    {
        Props.MainWindow.MetricsChanged -= OnMetricsChanged;
        base.Unmounting();
    }

    private void OnMetricsChanged(WindowMetrics _) => Props.MainWindow.Post(Rebuild);

    protected override Blob Build()
    {
        var ui = Props;
        var p = GooThemeService.Current;
        var hidden = ui.Controller.State.Settings.HiddenModColumns;

        var checks = OptionalColumns.Select(col =>
        {
            bool visible = !hidden.Contains(col.Id, StringComparer.OrdinalIgnoreCase);
            return SkylightUi.Tip(
                new Container
                {
                    DefaultStyle = new Style
                    {
                        Width = Length.Percent(100),
                        BackgroundColor = p.Surface,
                        BorderColor = p.Border,
                        BorderWidth = 1,
                        BorderRadius = p.Radius(6),
                        Padding = new Edges(6, 10)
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
                                new Checkbox
                                {
                                    Value = visible,
                                    Label = col.Label,
                                    Density = Density.Compact,
                                    OnChange = (Action<bool>)(show => _ = SetColumnVisibleAsync(col.Id, show))
                                },
                                SkylightUi.Spacer(),
                                new Text
                                {
                                    Content = col.Description,
                                    FontSize = 11.5,
                                    Color = p.TextSecondary,
                                    FlexShrink = 1,
                                    MinWidth = 0,
                                    TextWrap = TextWrap.NoWrap,
                                    TextMaxLines = 1,
                                    TextTrimming = TextTrimming.Ellipsis
                                }
                            ]
                        }
                    ]
                },
                col.Description,
                wrapperStyle: new Style { Width = Length.Percent(100) });
        }).ToList();

        Blob footer = new Row
        {
            Gap = 8,
            FlexWrap = FlexWrap.Wrap,
            Width = Length.Percent(100),
            Children =
            [
                SkylightUi.Tip(new ActionButton("Show All", (Action)(() => _ = ApplyPresetAsync(Array.Empty<string>())), ButtonVariant.Outline) { Density = Density.Compact }, "Show every column in the Mods list"),
                SkylightUi.Tip(new ActionButton("Minimal View", (Action)(() => _ = ApplyPresetAsync(new[] { "ver", "cat", "files", "plugins", "source" })), ButtonVariant.Outline) { Density = Density.Compact }, "Keep only Priority, Enabled, Mod Name, and Overrides visible"),
                SkylightUi.Spacer(),
                new ActionButton("Done", (Action)CloseOnly, ButtonVariant.Primary) { Density = Density.Compact }
            ]
        };

        return SkylightModalFrame.Build(
            ui,
            p,
            "Customize Mods Table Columns",
            540,
            490,
            CloseOnly,
            (_, innerH, _) => new Container
            {
                DefaultStyle = new Style { Width = Length.Percent(100), Height = Length.Percent(100), OverflowY = Overflow.Scroll },
                Children =
                [
                    new Column
                    {
                        Gap = 6,
                        Width = Length.Percent(100),
                        Children =
                        [
                            new Text
                            {
                                Content = "Toggle which optional columns are shown in the Mods grid. Enabled ('On') and 'Mod Name' remain pinned.",
                                FontSize = 12,
                                Color = p.TextSecondary,
                                TextWrap = TextWrap.Wrap
                            },
                            .. checks
                        ]
                    }
                ]
            },
            footer);
    }

    private async Task SetColumnVisibleAsync(string id, bool show)
    {
        var s = Props.Controller.State.Settings;
        s.HiddenModColumns.RemoveAll(c => c.Equals(id, StringComparison.OrdinalIgnoreCase));
        if (!show)
            s.HiddenModColumns.Add(id);
        if (id.Equals("cat", StringComparison.OrdinalIgnoreCase))
            s.ShowModCategories = show;
        await Props.Controller.SaveOnlyAsync();
    }

    private async Task ApplyPresetAsync(IEnumerable<string> hiddenIds)
    {
        var s = Props.Controller.State.Settings;
        s.HiddenModColumns = hiddenIds.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        s.ShowModCategories = !s.HiddenModColumns.Contains("cat", StringComparer.OrdinalIgnoreCase);
        await Props.Controller.SaveOnlyAsync();
    }

    private void CloseOnly()
    {
        Props.ColumnManagerOpen = false;
        Props.NotifyChanged();
    }
}

public sealed class ModDetailsModalCell : Cell<GooUiContext>
{
    private string? _lastModId;
    private string _name = string.Empty;
    private string _version = string.Empty;
    private string _category = "General";
    private string _notes = string.Empty;

    protected override void Mounted()
    {
        base.Mounted();
        Props.MainWindow.MetricsChanged += OnMetricsChanged;
    }

    protected override void Unmounting()
    {
        Props.MainWindow.MetricsChanged -= OnMetricsChanged;
        base.Unmounting();
    }

    private void OnMetricsChanged(WindowMetrics _) => Props.MainWindow.Post(Rebuild);

    protected override Blob Build()
    {
        var ui = Props;
        var mod = ui.EditingModDetails;
        var p = GooThemeService.Current;
        if (mod == null)
            return new Container();

        if (!string.Equals(_lastModId, mod.Id, StringComparison.Ordinal))
        {
            _lastModId = mod.Id;
            _name = mod.Name;
            _version = mod.Version;
            _category = mod.Category;
            _notes = mod.Notes ?? string.Empty;
        }

        var catItems = ui.Controller.State.Settings.Categories
            .OrderBy(c => c.SortOrder)
            .Select(c => new SelectionItem(c.Name, c.Name))
            .ToList();

        Blob footer = new Row
        {
            Gap = 8,
            FlexWrap = FlexWrap.Wrap,
            Width = Length.Percent(100),
            Children =
            [
                SkylightUi.Spacer(),
                new ActionButton("Save & Close", (Action)(() => _ = SaveAsync(mod)), ButtonVariant.Primary) { Density = Density.Compact },
                new ActionButton("Cancel", (Action)CloseOnly, ButtonVariant.Outline) { Density = Density.Compact }
            ]
        };

        return SkylightModalFrame.Build(
            ui,
            p,
            $"Mod Properties — {mod.Name}",
            520,
            400,
            CloseOnly,
            (_, _, _) => new Container
            {
                DefaultStyle = new Style { Width = Length.Percent(100), Height = Length.Percent(100), OverflowY = Overflow.Scroll },
                Children =
                [
                    new Column
                    {
                        Gap = 10,
                        Width = Length.Percent(100),
                        Children =
                        [
                            new TextField { Label = "Display Name", Value = _name, Density = Density.Compact, Style = new Style { Width = Length.Percent(100) }, OnChange = (Action<string>)(v => { _name = v; Rebuild(); }) },
                            new Row
                            {
                                Gap = 10,
                                Width = Length.Percent(100),
                                FlexWrap = FlexWrap.Wrap,
                                Children =
                                [
                                    new TextField { Label = "Version", Value = _version, Density = Density.Compact, Style = new Style { Flex = 1, MinWidth = 120 }, OnChange = (Action<string>)(v => { _version = v; Rebuild(); }) },
                                    new Column
                                    {
                                        Gap = 4,
                                        Flex = 1,
                                        MinWidth = 150,
                                        Children =
                                        [
                                            new Text { Content = "Category", FontSize = 12, FontWeight = 500, Color = p.TextSecondary },
                                            new ComboBox
                                            {
                                                AccessibilityName = "Category",
                                                Items = catItems,
                                                SelectedId = _category,
                                                Density = Density.Compact,
                                                Style = new Style { Width = Length.Percent(100) },
                                                OnSelect = (Action<string>)(c => { _category = c; Rebuild(); })
                                            }
                                        ]
                                    }
                                ]
                            },
                            new Text { Content = "Notes", FontSize = 12, FontWeight = 500, Color = p.TextSecondary },
                            new TextArea
                            {
                                AccessibilityName = "Notes",
                                Value = _notes,
                                Placeholder = "Add load order notes, compatibility reminders, or FOMOD choices...",
                                MinimumRows = 4,
                                Style = new Style { Width = Length.Percent(100), Height = 96 },
                                OnChange = (Action<string>)(v => { _notes = v; Rebuild(); })
                            },
                            new Text
                            {
                                Content = $"Staging: {mod.SourcePath}",
                                FontSize = 11,
                                Color = p.TextSecondary,
                                TextWrap = TextWrap.Wrap
                            }
                        ]
                    }
                ]
            },
            footer);
    }

    private async Task SaveAsync(ModEntry mod)
    {
        if (!string.IsNullOrWhiteSpace(_name))
            mod.Name = _name.Trim();
        if (!string.IsNullOrWhiteSpace(_version))
            mod.Version = _version.Trim();
        var catDef = Props.Controller.State.Settings.Categories.FirstOrDefault(c => c.Name.Equals(_category, StringComparison.OrdinalIgnoreCase));
        mod.Category = _category;
        if (catDef != null)
            mod.ColorHex = catDef.ColorHex;
        mod.Notes = string.IsNullOrWhiteSpace(_notes) ? null : _notes.Trim();

        await Props.Controller.SaveOnlyAsync();
        CloseOnly();
        Props.ShowToast("Mod updated", $"Saved properties for '{mod.Name}'.", Tone.Success);
    }

    private void CloseOnly()
    {
        Props.EditingModDetails = null;
        Props.NotifyChanged();
    }
}

public sealed class FomodWizardModalCell : Cell<GooUiContext>
{
    private readonly HashSet<string> _selectedPluginIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<int> _initializedSteps = new();
    private readonly List<int> _history = new();
    private int _stepIndex;
    private FomodPackage? _lastPackage;
    private FomodPluginOption? _previewPlugin;

    protected override void Mounted()
    {
        base.Mounted();
        Props.MainWindow.MetricsChanged += OnMetricsChanged;
    }

    protected override void Unmounting()
    {
        Props.MainWindow.MetricsChanged -= OnMetricsChanged;
        base.Unmounting();
    }

    private static string DescribeGroup(FomodGroupType type) => type switch
    {
        FomodGroupType.SelectExactlyOne => "choose one",
        FomodGroupType.SelectAtMostOne => "choose one or none",
        FomodGroupType.SelectAtLeastOne => "choose at least one",
        FomodGroupType.SelectAll => "all included",
        _ => "choose any"
    };

    private void OnMetricsChanged(WindowMetrics _) => Props.MainWindow.Post(Rebuild);

    protected override Blob Build()
    {
        var ui = Props;
        var pkg = ui.ActiveFomodPackage!;
        var env = ui.ActiveFomodEnv!;
        var p = GooThemeService.Current;

        if (!ReferenceEquals(_lastPackage, pkg))
        {
            _lastPackage = pkg;
            _selectedPluginIds.Clear();
            _initializedSteps.Clear();
            _history.Clear();
            _stepIndex = 0;
            _previewPlugin = null;
            var visible = VisibleSteps(pkg, env);
            if (visible.Count > 0)
            {
                _stepIndex = visible[0];
                InitStepDefaults(pkg, env, _stepIndex);
            }
        }

        var visibleSteps = VisibleSteps(pkg, env);
        var currentStep = visibleSteps.Count > 0 && _stepIndex < pkg.Steps.Count ? pkg.Steps[_stepIndex] : null;
        int pos = visibleSteps.IndexOf(_stepIndex);
        bool isLast = pos < 0 || pos == visibleSteps.Count - 1;
        var flags = FomodService.ComputeFlags(pkg, _selectedPluginIds, env);

        var groupBlobs = new List<Blob>();
        if (currentStep != null)
        {
            foreach (var group in currentStep.Groups)
            {
                bool multi = group.Type is FomodGroupType.SelectAny or FomodGroupType.SelectAtLeastOne;
                var optBlobs = new List<Blob>();

                foreach (var plugin in group.Plugins)
                {
                    var pluginType = FomodService.ResolvePluginType(plugin, flags, env);
                    bool disabled = pluginType == FomodPluginType.NotUsable || group.Type == FomodGroupType.SelectAll;
                    bool isChecked = _selectedPluginIds.Contains(plugin.Id);

                    var capPlugin = plugin;
                    var capGroup = group;
                    var rowBadges = new List<Blob>();
                    if (pluginType == FomodPluginType.Recommended)
                        rowBadges.Add(new Badge { Content = "Recommended", Tone = Tone.Success });
                    else if (pluginType == FomodPluginType.Required)
                        rowBadges.Add(new Badge { Content = "Required", Tone = Tone.Info });
                    else if (pluginType == FomodPluginType.NotUsable)
                        rowBadges.Add(new Badge { Content = "Unavailable", Tone = Tone.Danger });

                    var toggle = new Checkbox
                    {
                        Value = isChecked,
                        Label = plugin.Name,
                        Disabled = disabled,
                        Density = Density.Compact,
                        OnChange = (Action<bool>)(val =>
                        {
                            _previewPlugin = capPlugin;
                            ApplyPluginToggle(capGroup, capPlugin, val);
                            Rebuild();
                        })
                    };

                    var rowChildren = new List<Blob> { toggle };
                    rowChildren.AddRange(rowBadges);

                    optBlobs.Add(new Container
                    {
                        DefaultStyle = new Style { Padding = new Edges(3, 6), BorderRadius = p.Radius(6), BackgroundColor = ReferenceEquals(_previewPlugin, plugin) ? p.Hover : Color.Transparent },
                        OnClick = (Action)(() => { _previewPlugin = capPlugin; Rebuild(); }),
                        Children = [new Row { Gap = 8, AlignItems = AlignItems.Center, FlexWrap = FlexWrap.Wrap, Children = rowChildren }]
                    });
                }

                groupBlobs.Add(new Container
                {
                    DefaultStyle = GooThemeService.CardStyle(p, new Edges(10)),
                    Width = Length.Percent(100),
                    Children =
                    [
                        new Column
                        {
                            Gap = 6,
                            Width = Length.Percent(100),
                            Children =
                            [
                                new Text { Content = $"{group.Name}  ·  {DescribeGroup(group.Type)}", FontSize = 13, FontWeight = 600, Color = p.TextPrimary },
                                .. optBlobs
                            ]
                        }
                    ]
                });
            }
        }

        Blob previewImageBlob;
        if (!string.IsNullOrWhiteSpace(_previewPlugin?.ImagePath) && File.Exists(_previewPlugin.ImagePath))
        {
            previewImageBlob = new Image
            {
                Source = ImageSource.Load(_previewPlugin.ImagePath),
                Fit = ContentFit.Contain,
                DefaultStyle = new Style { Width = Length.Percent(100), Height = Length.Percent(100) }
            };
        }
        else
        {
            previewImageBlob = new Text { Content = "No preview image for selected option", FontSize = 11.5, Color = p.TextSecondary };
        }

        Blob footer = new Row
        {
            Gap = 8,
            FlexWrap = FlexWrap.Wrap,
            Width = Length.Percent(100),
            Children =
            [
                new ActionButton("Reset Recommended", (Action)(() => { if (currentStep != null) { _initializedSteps.Remove(_stepIndex); InitStepDefaults(pkg, env, _stepIndex); Rebuild(); } }), ButtonVariant.Outline) { Density = Density.Compact },
                SkylightUi.Spacer(),
                new ActionButton("Back", (Action)GoBack, ButtonVariant.Outline) { Density = Density.Compact, Disabled = _history.Count == 0 },
                new ActionButton(isLast ? "Install" : "Next", (Action)(() => GoNext(pkg, env, isLast)), ButtonVariant.Primary) { Density = Density.Compact },
                new ActionButton("Cancel", (Action)(() => ui.ResolveFomod(null)), ButtonVariant.Outline) { Density = Density.Compact }
            ]
        };

        return SkylightModalFrame.Build(
            ui,
            p,
            $"FOMOD Installer — {pkg.ModuleName}",
            780,
            540,
            () => ui.ResolveFomod(null),
            (_, innerH, compactModal) => new Column
            {
                Gap = 10,
                Width = Length.Percent(100),
                Height = Length.Percent(100),
                Children =
                [
                    new Row
                    {
                        Gap = 10,
                        AlignItems = AlignItems.Center,
                        Width = Length.Percent(100),
                        Children =
                        [
                            new Column
                            {
                                Flex = 1,
                                MinWidth = 0,
                                Children =
                                [
                                    new Text { Content = pkg.ModuleName, FontSize = 15, FontWeight = 600, Color = p.TextPrimary, TextTrimming = TextTrimming.Ellipsis },
                                    new Text { Content = currentStep?.Name ?? "Configure Options", FontSize = 12, Color = p.TextSecondary, TextTrimming = TextTrimming.Ellipsis }
                                ]
                            },
                            new Column
                            {
                                Gap = 4,
                                Width = 140,
                                Children =
                                [
                                    new Text { Content = $"Step {Math.Max(1, pos + 1)} of {Math.Max(1, visibleSteps.Count)}", FontSize = 11.5, Color = p.AccentText },
                                    new ProgressBar { Value = visibleSteps.Count > 0 ? (double)(pos + 1) / visibleSteps.Count * 100.0 : 100, Tone = Tone.Info }
                                ]
                            }
                        ]
                    },
                    new Row
                    {
                        Gap = 12,
                        Flex = 1,
                        MinHeight = 0,
                        Width = Length.Percent(100),
                        Children = compactModal
                            ? [
                                new Container
                                {
                                    DefaultStyle = new Style { Flex = 1, MinWidth = 0, Height = Length.Percent(100), OverflowY = Overflow.Scroll, Padding = new Edges(0, 6, 0, 0) },
                                    Children = [new Column { Gap = 10, Width = Length.Percent(100), Children = groupBlobs }]
                                }
                              ]
                            : [
                                new Container
                                {
                                    DefaultStyle = new Style { Flex = 1.2, MinWidth = 0, Height = Length.Percent(100), OverflowY = Overflow.Scroll, Padding = new Edges(0, 6, 0, 0) },
                                    Children = [new Column { Gap = 10, Width = Length.Percent(100), Children = groupBlobs }]
                                },
                                new Container
                                {
                                    DefaultStyle = new Style { Flex = 1.0, MinWidth = 0, Height = Length.Percent(100), BackgroundColor = p.Surface, BorderColor = p.Border, BorderWidth = 1, BorderRadius = p.Radius(8), Padding = 12 },
                                    Children =
                                    [
                                        new Column
                                        {
                                            Gap = 8,
                                            Width = Length.Percent(100),
                                            Height = Length.Percent(100),
                                            Children =
                                            [
                                                new Container
                                                {
                                                    DefaultStyle = new Style { Height = 175, Width = Length.Percent(100), BackgroundColor = p.Console, BorderColor = p.Border, BorderWidth = 1, BorderRadius = p.Radius(6), AlignItems = AlignItems.Center, JustifyContent = JustifyContent.Center },
                                                    Children = [previewImageBlob]
                                                },
                                                new Text { Content = _previewPlugin?.Name ?? "Select an option", FontSize = 14, FontWeight = 600, Color = p.TextPrimary, TextWrap = TextWrap.Wrap },
                                                new Container
                                                {
                                                    DefaultStyle = new Style { Flex = 1, MinHeight = 0, OverflowY = Overflow.Scroll },
                                                    Children =
                                                    [
                                                        new Text
                                                        {
                                                            Content = string.IsNullOrWhiteSpace(_previewPlugin?.Description) ? "Hover or select an option on the left to view its description." : _previewPlugin!.Description,
                                                            FontSize = 12,
                                                            Color = p.TextSecondary,
                                                            TextWrap = TextWrap.Wrap
                                                        }
                                                    ]
                                                }
                                            ]
                                        }
                                    ]
                                }
                              ]
                    }
                ]
            },
            footer,
            closeOnBackdropClick: false);
    }

    private List<int> VisibleSteps(FomodPackage pkg, FomodEnvironmentContext env)
    {
        var flags = FomodService.ComputeFlags(pkg, _selectedPluginIds, env);
        return Enumerable.Range(0, pkg.Steps.Count)
            .Where(i => FomodService.EvaluateDependency(pkg.Steps[i].Visible, flags, env))
            .ToList();
    }

    private void InitStepDefaults(FomodPackage pkg, FomodEnvironmentContext env, int stepIdx)
    {
        if (_initializedSteps.Contains(stepIdx) || stepIdx < 0 || stepIdx >= pkg.Steps.Count)
            return;
        _initializedSteps.Add(stepIdx);
        var step = pkg.Steps[stepIdx];
        var flags = FomodService.ComputeFlags(pkg, _selectedPluginIds, env);
        foreach (var group in step.Groups)
        {
            if (group.Type == FomodGroupType.SelectAll)
            {
                foreach (var pl in group.Plugins)
                    _selectedPluginIds.Add(pl.Id);
                continue;
            }

            if (group.Type == FomodGroupType.SelectExactlyOne || group.Type == FomodGroupType.SelectAtMostOne)
            {
                var def = group.Plugins.FirstOrDefault(pl => FomodService.ResolvePluginType(pl, flags, env) is FomodPluginType.Required or FomodPluginType.Recommended)
                          ?? (group.Type == FomodGroupType.SelectExactlyOne ? group.Plugins.FirstOrDefault() : null);
                if (def != null)
                {
                    _selectedPluginIds.Add(def.Id);
                    _previewPlugin ??= def;
                }
            }
            else if (group.Type == FomodGroupType.SelectAtLeastOne)
            {
                var defs = group.Plugins.Where(pl => FomodService.ResolvePluginType(pl, flags, env) is FomodPluginType.Required or FomodPluginType.Recommended).ToList();
                if (defs.Count == 0 && group.Plugins.Count > 0)
                    defs.Add(group.Plugins[0]);
                foreach (var d in defs)
                {
                    _selectedPluginIds.Add(d.Id);
                    _previewPlugin ??= d;
                }
            }
            else
            {
                foreach (var pl in group.Plugins.Where(pl => FomodService.ResolvePluginType(pl, flags, env) is FomodPluginType.Required or FomodPluginType.Recommended))
                {
                    _selectedPluginIds.Add(pl.Id);
                    _previewPlugin ??= pl;
                }
            }
        }
    }

    private void ApplyPluginToggle(FomodGroup group, FomodPluginOption plugin, bool desired)
    {
        if (group.Type is FomodGroupType.SelectExactlyOne or FomodGroupType.SelectAtMostOne)
        {
            if (desired)
            {
                foreach (var p in group.Plugins)
                    _selectedPluginIds.Remove(p.Id);
                _selectedPluginIds.Add(plugin.Id);
            }
            else if (group.Type == FomodGroupType.SelectAtMostOne)
            {
                _selectedPluginIds.Remove(plugin.Id);
            }
        }
        else if (group.Type == FomodGroupType.SelectAtLeastOne)
        {
            if (desired)
                _selectedPluginIds.Add(plugin.Id);
            else if (group.Plugins.Count(p => _selectedPluginIds.Contains(p.Id)) > 1)
                _selectedPluginIds.Remove(plugin.Id);
        }
        else if (group.Type == FomodGroupType.SelectAny)
        {
            if (desired)
                _selectedPluginIds.Add(plugin.Id);
            else
                _selectedPluginIds.Remove(plugin.Id);
        }
    }

    private void GoNext(FomodPackage pkg, FomodEnvironmentContext env, bool isLast)
    {
        if (isLast)
        {
            Props.ResolveFomod(new HashSet<string>(_selectedPluginIds, StringComparer.OrdinalIgnoreCase));
            return;
        }

        var visible = VisibleSteps(pkg, env);
        int idx = visible.IndexOf(_stepIndex);
        if (idx >= 0 && idx + 1 < visible.Count)
        {
            _history.Add(_stepIndex);
            _stepIndex = visible[idx + 1];
            InitStepDefaults(pkg, env, _stepIndex);
            Rebuild();
        }
    }

    private void GoBack()
    {
        if (_history.Count == 0)
            return;
        _stepIndex = _history[^1];
        _history.RemoveAt(_history.Count - 1);
        Rebuild();
    }
}
