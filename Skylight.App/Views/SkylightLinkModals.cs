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

public sealed class InstallLinkModalCell : Cell<GooUiContext>
{
    private string _link = string.Empty;
    private string _error = string.Empty;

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

        return SkylightModalFrame.Build(
            ui,
            p,
            "Install Mod",
            620,
            260,
            () => ui.CloseInstallLinkModal(),
            (w, h, compact) =>
            {
                var body = new Column
                {
                    Gap = 10,
                    Width = Length.Percent(100),
                    Children =
                    [
                        new Text
                        {
                            Content = "Paste a Nexus Mods link or an nxm:// link",
                            FontSize = 13,
                            FontWeight = 600,
                            Color = p.TextPrimary
                        },
                        new Row
                        {
                            Gap = 7,
                            AlignItems = AlignItems.Center,
                            Width = Length.Percent(100),
                            Children =
                            [
                                new TextField
                                {
                                    AccessibilityName = "Nexus Mods or nxm link",
                                    Value = _link,
                                    Placeholder = "nexusmods.com/skyrimspecialedition/mods/3863  or  nxm://…",
                                    Clearable = true,
                                    Density = Density.Compact,
                                    Style = new Style { Flex = 1, MinWidth = 140 },
                                    OnChange = (Action<string>)(v => { _link = v; _error = string.Empty; Rebuild(); }),
                                    OnSubmit = (Action<string>)(_ => Submit())
                                },
                                new ActionButton("Open", (Action)Submit, ButtonVariant.Primary)
                                {
                                    Leading = SkylightIcons.External(p.OnAccent, 13),
                                    Density = Density.Compact
                                }
                            ]
                        },
                        !string.IsNullOrWhiteSpace(_error)
                            ? new Text { Content = _error, FontSize = 12, Color = p.Loss, TextWrap = TextWrap.Wrap }
                            : new Text
                            {
                                Content = "A Nexus page link opens the mod in the Mini-Browser. An nxm:// link also selects the file from the link. Closing the Mini-Browser adds the file to the download queue.",
                                FontSize = 11.5,
                                Color = p.TextSecondary,
                                TextWrap = TextWrap.Wrap
                            },
                        new Container { DefaultStyle = new Style { Height = 1, BackgroundColor = p.SubtleBorder, Width = Length.Percent(100) } },
                        new Row
                        {
                            Gap = 8,
                            AlignItems = AlignItems.Center,
                            FlexWrap = FlexWrap.Wrap,
                            Width = Length.Percent(100),
                            Children =
                            [
                                new ActionButton("Install from archive...", (Action)(() => _ = PickArchiveAsync()), ButtonVariant.Outline)
                                {
                                    Leading = SkylightIcons.Folder(p.TextPrimary, 13),
                                    Density = Density.Compact
                                },
                                new Text
                                {
                                    Content = "Or pick a downloaded .zip / .7z / .rar with FOMOD support.",
                                    FontSize = 11.5,
                                    Color = p.TextSecondary,
                                    Flex = 1,
                                    MinWidth = 120,
                                    TextWrap = TextWrap.Wrap
                                }
                            ]
                        }
                    ]
                };
                return body;
            });
    }

    private void Submit()
    {
        var ui = Props;
        if (!NexusLinkHelper.TryParse(_link, out var parsed, out var error) || parsed == null)
        {
            _error = error;
            Rebuild();
            ui.ShowToast("Link not recognised", error, Tone.Warning);
            return;
        }

        string fileName = parsed.FileId > 0 ? $"File #{parsed.FileId}" : "Main file";
        var target = new MiniBrowserTarget(
            GameDomain: parsed.GameDomain,
            ModId: parsed.ModId,
            FileId: parsed.FileId,
            ModName: $"Nexus Mod #{parsed.ModId}",
            Author: "Nexus Mods",
            FileName: fileName,
            Version: "—",
            SizeDisplay: "—",
            NormalizedUrl: parsed.NormalizedUrl,
            RawLink: parsed.RawLink,
            FromNxm: parsed.FromNxm);

        ui.OpenMiniBrowserModal(target);
    }

    private async Task PickArchiveAsync()
    {
        var ui = Props;
        var path = await ui.PickOpenFileAsync(
            "Select Skyrim Mod Archive",
            ui.Controller.State.Settings.DownloadsPath,
            new FileDialogFilter("Archives (*.zip, *.7z, *.rar)", "*.zip;*.7z;*.rar"));
        if (string.IsNullOrWhiteSpace(path))
            return;

        try
        {
            ui.CloseInstallLinkModal();
            var mod = await ui.Controller.InstallArchiveInteractiveAsync(
                path,
                ui.PromptFomodAsync);
            if (mod != null)
                ui.ShowToast("Mod installed", $"{mod.Name} ({mod.FileCount} files). It will deploy when you launch the game.", Tone.Success);
        }
        catch (Exception ex)
        {
            await ui.ShowInfoAsync("Install Failed", ex.Message, Tone.Danger);
        }
    }
}

public sealed class MiniBrowserModalCell : Cell<GooUiContext>
{
    private bool _busy;
    private string _status = string.Empty;
    private string? _fetchModKey;

    protected override void Mounted()
    {
        base.Mounted();
        Props.MainWindow.MetricsChanged += OnMetricsChanged;
        Props.RootChanged += OnRootChanged;
    }

    protected override void Unmounting()
    {
        Props.MainWindow.MetricsChanged -= OnMetricsChanged;
        Props.RootChanged -= OnRootChanged;
        base.Unmounting();
    }

    private void OnMetricsChanged(WindowMetrics _) => Props.MainWindow.Post(Rebuild);
    private void OnRootChanged() => Props.MainWindow.Post(Rebuild);

    protected override Blob Build()
    {
        var ui = Props;
        var p = GooThemeService.Current;
        var t = ui.MiniBrowserTarget;
        if (t == null)
            return new Container();

        var modKey = $"{t.GameDomain}:{t.ModId}";
        if (_fetchModKey != modKey)
        {
            _fetchModKey = modKey;
            _status = string.Empty;
            _ = FetchFilesAsync(t);
        }

        var selected = ui.MiniBrowserFiles.FirstOrDefault(f => f.FileId == t.FileId);

        Blob body = new Column
        {
            Gap = 10,
            Width = Length.Percent(100),
            Children =
            [
                new Container
                {
                    DefaultStyle = new Style
                    {
                        BackgroundColor = p.Input,
                        BorderColor = p.Border,
                        BorderWidth = 1,
                        BorderRadius = p.Radius(7),
                        Padding = new Edges(4, 9)
                    },
                    Children =
                    [
                        new Row
                        {
                            Gap = 6,
                            AlignItems = AlignItems.Center,
                            Width = Length.Percent(100),
                            Children =
                            [
                                SkylightIcons.Shield(p.Win, 13),
                                new Text
                                {
                                    Content = t.FromNxm ? t.RawLink : t.FilesPageUrl,
                                    FontFamily = "Consolas",
                                    FontSize = 11,
                                    Color = p.TextSecondary,
                                    Flex = 1,
                                    MinWidth = 0,
                                    TextWrap = TextWrap.NoWrap,
                                    TextMaxLines = 1,
                                    TextTrimming = TextTrimming.Ellipsis
                                }
                            ]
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
                        new Container
                        {
                            DefaultStyle = new Style
                            {
                                Width = 40,
                                Height = 40,
                                BorderRadius = p.Radius(10),
                                BackgroundColor = p.Accent.WithAlpha(0.18),
                                AlignItems = AlignItems.Center,
                                JustifyContent = JustifyContent.Center,
                                FlexShrink = 0
                            },
                            Children = [new Text { Content = (t.ModName.Length > 0 ? t.ModName[..1] : "N").ToUpperInvariant(), FontSize = 16, FontWeight = 700, Color = p.AccentText }]
                        },
                        new Column
                        {
                            Gap = 2,
                            Flex = 1,
                            MinWidth = 0,
                            Children =
                            [
                                new Text { Content = t.ModName, FontSize = 16, FontWeight = 700, Color = p.TextPrimary, TextWrap = TextWrap.NoWrap, TextMaxLines = 1, TextTrimming = TextTrimming.Ellipsis },
                                new Text { Content = $"by {t.Author} · Mod #{t.ModId} · {t.SizeDisplay}", FontSize = 11.5, Color = p.TextSecondary, TextWrap = TextWrap.NoWrap, TextMaxLines = 1, TextTrimming = TextTrimming.Ellipsis }
                            ]
                        },
                        new Container
                        {
                            DefaultStyle = new Style
                            {
                                Padding = new Edges(2, 8),
                                BorderRadius = p.Radius(10),
                                BackgroundColor = t.FromNxm ? p.Accent.WithAlpha(0.18) : p.Header,
                                BorderColor = t.FromNxm ? p.Accent.WithAlpha(0.4) : p.Border,
                                BorderWidth = 1,
                                FlexShrink = 0
                            },
                            Children = [new Text { Content = t.FromNxm ? "nxm:// link" : "Nexus page", FontSize = 11, FontWeight = 600, Color = t.FromNxm ? p.Accent : p.TextSecondary }]
                        }
                    ]
                },
                !string.IsNullOrWhiteSpace(_status)
                    ? new Text { Content = _status, FontSize = 11.5, Color = p.TextSecondary, TextWrap = TextWrap.Wrap }
                    : new Container(),
                BuildFileList(ui, p, t, selected),
                new Container
                {
                    DefaultStyle = new Style
                    {
                        BackgroundColor = p.Header,
                        BorderColor = p.SubtleBorder,
                        BorderWidth = 1,
                        BorderRadius = p.Radius(9),
                        Padding = new Edges(8, 10)
                    },
                    Children =
                    [
                        new Row
                        {
                            Gap = 7,
                            AlignItems = AlignItems.Center,
                            Width = Length.Percent(100),
                            Children =
                            [
                                SkylightIcons.Info(p.TextSecondary, 14),
                                new Text
                                {
                                    Content = "Free accounts use Slow Download. If you close this window, the selected file is added to the download queue.",
                                    FontSize = 11.5,
                                    Color = p.TextSecondary,
                                    Flex = 1,
                                    TextWrap = TextWrap.Wrap
                                }
                            ]
                        }
                    ]
                }
            ]
        };

        var footerChildren = new List<Blob>
        {
            new Text
            {
                Content = selected?.Name ?? t.FileName,
                FontSize = 11.5,
                Color = p.TextSecondary,
                Flex = 1,
                MinWidth = 100,
                TextWrap = TextWrap.NoWrap,
                TextMaxLines = 1,
                TextTrimming = TextTrimming.Ellipsis
            },
            SkylightUi.Tip(
                new ActionButton("Open in Mini-Browser", (Action)(() => ui.LaunchMiniBrowser(t.FilesPageUrl)), ButtonVariant.Outline)
                {
                    Leading = SkylightIcons.External(p.TextPrimary, 13),
                    Density = Density.Compact
                },
                "Open this page in the Mini-Browser"),
            SkylightUi.Tip(
                new ActionButton("Slow Download", (Action)(() => _ = ui.CloseMiniBrowserModalAsync(queueDownload: true)), ButtonVariant.Outline)
                {
                    Leading = SkylightIcons.Download(p.TextPrimary, 13),
                    Density = Density.Compact,
                    Disabled = _busy
                },
                "Add the selected file to the download queue and close"),
            SkylightUi.Tip(
                new ActionButton(_busy ? "Downloading..." : "Fast Download", (Action)(() => _ = FastDownloadAsync()), ButtonVariant.Primary)
                {
                    Leading = SkylightIcons.Bolt(p.OnAccent, 13),
                    Density = Density.Compact,
                    Disabled = _busy
                },
                "Download and install now with your Nexus Premium API key")
        };

        Blob footer = new Row
        {
            Gap = 7,
            AlignItems = AlignItems.Center,
            Width = Length.Percent(100),
            Children = footerChildren
        };

        return SkylightModalFrame.Build(
            ui,
            p,
            $"Mini-Browser — {t.ModName}",
            760,
            580,
            () => _ = ui.CloseMiniBrowserModalAsync(queueDownload: true),
            (w, h, compact) => body,
            footer);
    }

    private static Blob BuildFileList(GooUiContext ui, SkylightThemePalette p, MiniBrowserTarget t, MiniBrowserFile? selected)
    {
        var rows = new List<Blob>();

        if (ui.MiniBrowserFiles.Count > 0)
        {
            foreach (var f in ui.MiniBrowserFiles)
            {
                var file = f;
                bool pick = f.FileId == t.FileId;
                rows.Add(SkylightUi.Press(new Container
                {
                    DefaultStyle = new Style
                    {
                        Width = Length.Percent(100),
                        Padding = new Edges(8, 10),
                        BackgroundColor = pick ? p.Accent.WithAlpha(0.16) : p.Input,
                        BorderColor = pick ? p.Accent.WithAlpha(0.5) : p.SubtleBorder,
                        BorderWidth = 1,
                        BorderRadius = p.Radius(10),
                        Cursor = Cursor.Pointer
                    },
                    HoverStyle = pick ? null : new Style { BackgroundColor = p.Hover },
                    OnClick = (Action)(() =>
                    {
                        ui.MiniBrowserTarget = t with
                        {
                            FileId = file.FileId,
                            FileName = file.FileName,
                            Version = file.Version,
                            SizeDisplay = file.SizeDisplay
                        };
                        ui.NotifyChanged();
                    }),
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
                                    Gap = 1,
                                    Flex = 1,
                                    MinWidth = 0,
                                    Children =
                                    [
                                        new Text { Content = file.Name, FontSize = 12.5, FontWeight = 600, Color = p.TextPrimary, TextWrap = TextWrap.NoWrap, TextMaxLines = 1, TextTrimming = TextTrimming.Ellipsis },
                                        new Text { Content = $"v{file.Version} · {file.SizeDisplay}", FontSize = 11, Color = p.TextSecondary, TextWrap = TextWrap.NoWrap, TextMaxLines = 1 }
                                    ]
                                },
                                new Container
                                {
                                    DefaultStyle = new Style
                                    {
                                        Padding = new Edges(2, 8),
                                        BorderRadius = p.Radius(6),
                                        BackgroundColor = pick ? p.Accent : p.Header,
                                        BorderColor = pick ? Color.Transparent : p.Border,
                                        BorderWidth = 1,
                                        FlexShrink = 0
                                    },
                                    Children = [new Text { Content = pick ? "Selected" : "Select", FontSize = 11, FontWeight = 600, Color = pick ? p.OnAccent : p.TextPrimary }]
                                }
                            ]
                        }
                    ]
                }, file.Name, pick));
            }
        }
        else
        {
            rows.Add(new Container
            {
                DefaultStyle = new Style
                {
                    Width = Length.Percent(100),
                    Padding = new Edges(8, 10),
                    BackgroundColor = p.Accent.WithAlpha(0.16),
                    BorderColor = p.Accent.WithAlpha(0.5),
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
                            new Column
                            {
                                Gap = 1,
                                Flex = 1,
                                MinWidth = 0,
                                Children =
                                [
                                    new Text { Content = selected?.Name ?? t.FileName, FontSize = 12.5, FontWeight = 600, Color = p.TextPrimary, TextWrap = TextWrap.NoWrap, TextMaxLines = 1, TextTrimming = TextTrimming.Ellipsis },
                                    new Text
                                    {
                                        Content = string.IsNullOrWhiteSpace(t.SizeDisplay) || t.SizeDisplay == "—"
                                            ? "File details load from Nexus Mods when an API key is set"
                                            : $"v{t.Version} · {t.SizeDisplay}",
                                        FontSize = 11,
                                        Color = p.TextSecondary,
                                        TextWrap = TextWrap.NoWrap,
                                        TextMaxLines = 1
                                    }
                                ]
                            },
                            new Container
                            {
                                DefaultStyle = new Style
                                {
                                    Padding = new Edges(2, 8),
                                    BorderRadius = p.Radius(6),
                                    BackgroundColor = p.Accent,
                                    FlexShrink = 0
                                },
                                Children = [new Text { Content = "Selected", FontSize = 11, FontWeight = 600, Color = p.OnAccent }]
                            }
                        ]
                    }
                ]
            });
        }

        return new Column { Gap = 6, Width = Length.Percent(100), Children = rows };
    }

    private async Task FetchFilesAsync(MiniBrowserTarget t)
    {
        var ui = Props;
        var apiKey = ui.Controller.State.Settings.NexusApiKey;
        if (string.IsNullOrWhiteSpace(apiKey))
            return;

        try
        {
            using var client = new NexusModsClient();
            var (updated, files) = await LoadFromNexusAsync(client, apiKey, t);
            ui.MainWindow.Post(() =>
            {
                var cur = ui.MiniBrowserTarget;
                if (cur == null || cur.ModId != t.ModId)
                    return;
                if (files.Count > 0)
                    ui.MiniBrowserFiles = files;
                ui.MiniBrowserTarget = cur with
                {
                    ModName = updated.ModName,
                    Author = updated.Author,
                    FileId = cur.FileId > 0 ? cur.FileId : updated.FileId,
                    FileName = cur.FileId > 0 ? cur.FileName : updated.FileName,
                    Version = cur.FileId > 0 ? cur.Version : updated.Version,
                    SizeDisplay = cur.FileId > 0 ? cur.SizeDisplay : updated.SizeDisplay
                };
                _status = string.Empty;
                ui.NotifyChanged();
            });
        }
        catch (Exception ex)
        {
            ui.MainWindow.Post(() =>
            {
                _status = $"Could not load files from Nexus Mods: {ex.Message}";
                Rebuild();
            });
        }
    }

    private static async Task<(MiniBrowserTarget Target, List<MiniBrowserFile> Files)> LoadFromNexusAsync(
        NexusModsClient client,
        string apiKey,
        MiniBrowserTarget t)
    {
        var info = await client.GetModInfoAsync(apiKey, t.GameDomain, t.ModId);
        var rawFiles = await client.GetModFilesAsync(apiKey, t.GameDomain, t.ModId);
        var files = rawFiles.Select(f => new MiniBrowserFile(
            f.FileId,
            string.IsNullOrWhiteSpace(f.Name) ? f.FileName : f.Name,
            string.IsNullOrWhiteSpace(f.FileName) ? f.Name : f.FileName,
            string.IsNullOrWhiteSpace(f.Version) ? "—" : f.Version,
            FormatSize(f.SizeInBytes))).ToList();
        var chosen = files.FirstOrDefault(f => f.FileId == t.FileId) ?? files.FirstOrDefault();
        var updated = t with
        {
            ModName = string.IsNullOrWhiteSpace(info.Name) ? t.ModName : info.Name,
            Author = string.IsNullOrWhiteSpace(info.Author) ? t.Author : info.Author,
            FileId = chosen?.FileId ?? t.FileId,
            FileName = chosen?.FileName ?? t.FileName,
            Version = chosen?.Version ?? t.Version,
            SizeDisplay = chosen?.SizeDisplay ?? t.SizeDisplay
        };
        return (updated, files);
    }

    private static string FormatSize(long bytes)
    {
        if (bytes <= 0)
            return "—";
        if (bytes >= 1024L * 1024 * 1024)
            return $"{bytes / (1024.0 * 1024 * 1024):0.0} GB";
        if (bytes >= 1024L * 1024)
            return $"{bytes / (1024.0 * 1024):0} MB";
        if (bytes >= 1024)
            return $"{bytes / 1024.0:0} KB";
        return $"{bytes} B";
    }

    private async Task FastDownloadAsync()
    {
        if (_busy)
            return;
        var ui = Props;
        var t = ui.MiniBrowserTarget;
        if (t == null)
            return;

        var apiKey = ui.Controller.State.Settings.NexusApiKey;
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            ui.ShowToast("Nexus API Key Missing", "Fast Download needs a Nexus Premium API key. Use Slow Download to queue the file instead.", Tone.Warning);
            return;
        }

        _busy = true;
        _status = "Preparing download...";
        Rebuild();

        try
        {
            if (t.FromNxm)
            {
                var nxmMod = await ui.Controller.DownloadAndInstallNxmAsync(
                    t.RawLink,
                    null,
                    ui.PromptFomodAsync);
                _busy = false;
                if (nxmMod != null)
                {
                    ui.ShowToast("Mod installed", $"{nxmMod.Name} — deploys when you launch the game.", Tone.Success);
                    await ui.CloseMiniBrowserModalAsync(queueDownload: false);
                }
                else
                {
                    _status = string.Empty;
                    Rebuild();
                }
                return;
            }

            using var client = new NexusModsClient();
            if (t.FileId <= 0 || ui.MiniBrowserFiles.Count == 0)
            {
                var (updated, files) = await LoadFromNexusAsync(client, apiKey, t);
                ui.MiniBrowserFiles = files;
                t = updated;
                ui.MiniBrowserTarget = updated;
            }

            if (t.FileId <= 0)
                throw new InvalidOperationException("No file is selected for this mod.");

            var links = await client.GetDownloadLinksAsync(apiKey, t.GameDomain, t.ModId, t.FileId);
            if (links.Count == 0)
                throw new InvalidOperationException("No download mirrors returned by Nexus Mods.");

            Directory.CreateDirectory(ui.Controller.State.Settings.DownloadsPath);
            var safeFileName = string.IsNullOrWhiteSpace(t.FileName) ? $"nexus_{t.ModId}_{t.FileId}.zip" : t.FileName;
            if (!safeFileName.Contains('.'))
                safeFileName += ".zip";

            _status = $"Downloading {safeFileName}...";
            Rebuild();
            var progress = new Progress<double>(pct =>
            {
                ui.Controller.ReportActivity(ActivityKind.Downloading, pct * 0.9, $"Downloading '{t.ModName}'... {pct:N0}%");
            });
            var destPath = await client.DownloadFileAsync(links[0].Uri, ui.Controller.State.Settings.DownloadsPath, safeFileName, progress);

            var mod = await ui.Controller.InstallDownloadedArchiveWithQueueMetaAsync(
                destPath,
                null,
                ui.PromptFomodAsync,
                knownName: t.ModName.StartsWith("Nexus Mod #") ? null : t.ModName,
                knownAuthor: t.Author == "Nexus Mods" ? null : t.Author,
                knownVersion: t.Version == "—" ? null : t.Version,
                modId: t.ModId,
                fileId: t.FileId);

            _busy = false;
            if (mod != null)
            {
                ui.ShowToast("Mod installed", $"{mod.Name} — deploys when you launch the game.", Tone.Success);
                await ui.CloseMiniBrowserModalAsync(queueDownload: false);
            }
            else
            {
                _status = string.Empty;
                Rebuild();
            }
        }
        catch (Exception ex)
        {
            _busy = false;
            _status = string.Empty;
            Rebuild();
            await ui.ShowInfoAsync("Fast Download Failed", $"{ex.Message}\n\nUse Slow Download to queue the file, or check your Nexus API key in Settings & Themes.", Tone.Warning);
        }
    }
}
