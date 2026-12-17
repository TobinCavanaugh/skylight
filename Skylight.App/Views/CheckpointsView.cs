using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Goo;
using Goo.Widgets;
using Skylight.App.Services;
using Skylight.Core.Models;

namespace Skylight.App.Views;

public sealed class CheckpointsView : PageCell
{
    private string _labelInput = string.Empty;
    private string? _selectedHash;
    private GitCheckpointDiffResult? _selectedDiff;
    private bool _deployOnRevert = true;
    private double _splitRatio = 0.34;

    protected override Blob Build()
    {
        var ui = Props;
        var ctrl = ui.Controller;
        var p = GooThemeService.Current;

        if (_selectedHash == null && ctrl.Checkpoints.Count > 0)
            _ = SelectCheckpointAsync(ctrl.Checkpoints[0]);

        var listItems = ctrl.Checkpoints.Select(cp => new ListViewItem
        {
            Id = cp.CommitHash,
            Label = cp.Message,
            Caption = $"{cp.ShortHash} • {(cp.IsAutoDeploy ? "Auto-Deploy" : "Manual")} • {cp.CommittedAtUtc.ToLocalTime():MMM dd HH:mm}",
            Leading = new Container
            {
                DefaultStyle = new Style
                {
                    Padding = new Edges(2, 6),
                    BackgroundColor = (cp.IsAutoDeploy ? p.ReadyGreen : p.Accent).WithAlpha(0.18),
                    BorderColor = cp.IsAutoDeploy ? p.ReadyGreen : p.Accent,
                    BorderWidth = 1,
                    BorderRadius = p.Radius(4),
                    FlexShrink = 0
                },
                Children =
                [
                    new Text
                    {
                        Content = cp.ShortHash,
                        FontFamily = "Consolas",
                        FontSize = 11,
                        FontWeight = 600,
                        Color = cp.IsAutoDeploy ? p.ReadyGreen : p.Accent,
                        TextWrap = TextWrap.NoWrap,
                        TextMaxLines = 1
                    }
                ]
            }
        }).ToList();

        var selectedInfo = ctrl.Checkpoints.FirstOrDefault(c => c.CommitHash == _selectedHash);
        var summaryItems = (_selectedDiff?.SummaryChanges ?? new List<string>())
            .Select((s, i) =>
            {
                var lower = s.ToLowerInvariant();
                var tone = lower.Contains("add") || lower.Contains("enabled") || lower.Contains("restored")
                    ? Tone.Success
                    : (lower.Contains("remov") || lower.Contains("delet") || lower.Contains("disabled"))
                        ? Tone.Danger
                        : Tone.Info;
                return new ListViewItem
                {
                    Id = $"sum-{i}",
                    Label = s,
                    Leading = new Badge { Content = tone == Tone.Success ? "+" : tone == Tone.Danger ? "−" : "~", Tone = tone }
                };
            })
            .ToList();

        Blob historyPane = new Container
        {
            DefaultStyle = new Style
            {
                BackgroundColor = p.Card,
                BorderColor = p.Border,
                BorderWidth = 1,
                BorderRadius = p.Radius(8),
                Padding = 4,
                Width = Length.Percent(100),
                Height = Length.Percent(100)
            },
            Children =
            [
                listItems.Count == 0
                ? new EmptyState
                {
                    Title = "No checkpoints yet.",
                    Description = "Create one above, or deploy to save one automatically."
                }
                : new ListView
                {
                    Items = listItems,
                    SelectedId = _selectedHash,
                    SelectionMode = SelectionMode.Single,
                    Density = Density.Compact,
                    RowHeight = 52,
                    Style = SkylightUi.FramelessList(),
                    OnSelect = (Action<string?>)(hash =>
                    {
                        var match = ctrl.Checkpoints.FirstOrDefault(c => c.CommitHash == hash);
                        if (match != null)
                            _ = SelectCheckpointAsync(match);
                    })
                }
            ]
        };

        Blob diffPane = new Container
        {
            DefaultStyle = GooThemeService.CardStyle(p),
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
                            AlignItems = AlignItems.Center,
                            FlexWrap = FlexWrap.Wrap,
                            Width = Length.Percent(100),
                            Children =
                            [
                                new Column
                                {
                                    Gap = 2,
                                    Flex = 1,
                                    MinWidth = 160,
                                    Children =
                                    [
                                        new Text
                                        {
                                            Content = selectedInfo == null ? "Select a checkpoint" : $"{selectedInfo.ShortHash} — {selectedInfo.Message}",
                                            FontSize = 15,
                                            FontWeight = 600,
                                            Color = p.TextPrimary,
                                            TextTrimming = TextTrimming.Ellipsis
                                        },
                                        new Text
                                        {
                                            Content = selectedInfo == null ? "Inspect configuration changes and revert safely." : $"Committed {selectedInfo.CommittedAtUtc.ToLocalTime():F}",
                                            FontSize = 12,
                                            Color = p.TextSecondary
                                        }
                                    ]
                                },
                                SkylightUi.Tip(
                                    new Checkbox
                                    {
                                        Value = _deployOnRevert,
                                        Label = "Deploy after revert",
                                        Density = Density.Compact,
                                        OnChange = (Action<bool>)(v => { _deployOnRevert = v; Rebuild(); })
                                    },
                                    "Automatically sync Skyrim Data links and plugins.txt right after reverting"),
                                SkylightUi.Tip(
                                    new ActionButton("Revert", (Action)(() => _ = RevertSelectedAsync()), ButtonVariant.Primary)
                                    {
                                        Disabled = selectedInfo == null,
                                        Density = Density.Compact
                                    },
                                    "Restore mod list, priorities, and plugins to this Git checkpoint")
                            ]
                        },
                        new Text { Content = "What changed", FontSize = 11.5, FontWeight = 600, Color = p.TextSecondary },
                        new Container
                        {
                            DefaultStyle = new Style { Height = 135, Width = Length.Percent(100), BackgroundColor = p.Input, BorderColor = p.Border, BorderWidth = 1, BorderRadius = p.Radius(6) },
                            Children =
                            [
                                .. summaryItems.Count == 0
                                    ? new Blob[]
                                    {
                                        new Container
                                        {
                                            DefaultStyle = new Style { Padding = new Edges(10, 12), Width = Length.Percent(100) },
                                            Children = [new Text { Content = selectedInfo == null ? "Pick a checkpoint to see what it changed." : "No mod or plugin changes recorded.", FontSize = 12, Color = p.TextSecondary, TextWrap = TextWrap.Wrap }]
                                        }
                                    }
                                    : new Blob[]
                                    {
                                        new ListView
                                        {
                                            Items = summaryItems,
                                            SelectionMode = SelectionMode.None,
                                            Density = Density.Compact,
                                            Style = SkylightUi.FramelessList()
                                        }
                                    }
                            ]
                        },
                        new Text { Content = "Raw Config Diff (profile.json / plugins.txt / loadorder.txt)", FontSize = 11.5, FontWeight = 600, Color = p.TextSecondary },
                        new Container
                        {
                            DefaultStyle = new Style { Flex = 1, MinHeight = 120, Width = Length.Percent(100) },
                            Children =
                            [
                                new TextArea
                                {
                                    AccessibilityName = "Raw config diff",
                                    Value = _selectedDiff?.RawDiff ?? string.Empty,
                                    ReadOnly = true,
                                    Style = new Style { Width = Length.Percent(100), Height = Length.Percent(100) },
                                    EditorStyle = GooThemeService.ConsoleBoxStyle(p)
                                }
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
            Padding = new Edges(16, 16, 12, 16),
            Gap = 10,
            Children =
            [
                SkylightUi.PageHeader(
                    p,
                    "Config Checkpoints",
                    "Version history for load order, mod priorities, categories, and settings. Revert any checkpoint safely.",
                    ctrl.IsGitAvailable ? SkylightUi.Count(ctrl.Checkpoints.Count, "checkpoint") : "Git not found",
                    SkylightUi.Tip(
                        new Checkbox
                        {
                            Value = ctrl.State.Settings.AutoGitCheckpointOnDeploy,
                            Label = "Auto-checkpoint on Deploy",
                            Density = Density.Compact,
                            OnChange = (Action<bool>)(v => _ = ToggleAutoCheckpointAsync(v))
                        },
                        "Automatically record a Git config snapshot every time you Deploy"),
                    SkylightUi.Tip(
                        new ActionButton("Open Git Folder", (Action)OpenRepoFolder, ButtonVariant.Outline) { Density = Density.Compact },
                        "Open the config-history Git repository folder in Windows Explorer")),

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
                                        AccessibilityName = "Checkpoint label",
                                        Value = _labelInput,
                                        Placeholder = "Checkpoint label (e.g. 'Stable 45fps load order')",
                                        Density = Density.Compact,
                                        Style = new Style { Width = Length.Percent(100) },
                                        OnChange = (Action<string>)(v => { _labelInput = v; Rebuild(); })
                                    },
                                    "Describe the current mod & plugin configuration before creating a Git commit",
                                    wrapperStyle: new Style { Flex = 1, MinWidth = 140 }),
                                SkylightUi.Tip(
                                    new ActionButton("Create Checkpoint", (Action)(() => _ = CreateCheckpointAsync()), ButtonVariant.Primary) { Density = Density.Compact },
                                    "Commit current mod list, plugin order, and settings to Git history")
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
                            First = historyPane,
                            Second = diffPane,
                            Value = _splitRatio,
                            MinimumFirst = 200,
                            MinimumSecond = 260,
                            OnChange = (Action<double>)(r => { _splitRatio = r; Rebuild(); }),
                            Style = new Style { Width = Length.Percent(100), Height = Length.Percent(100) }
                        }
                    ]
                }
            ]
        };
    }

    private async Task SelectCheckpointAsync(GitCheckpointInfo cp)
    {
        _selectedHash = cp.CommitHash;
        _selectedDiff = await Props.Controller.GetCheckpointDiffAsync(cp.CommitHash);
        Props.MainWindow.Post(Rebuild);
    }

    private async Task CreateCheckpointAsync()
    {
        var msg = string.IsNullOrWhiteSpace(_labelInput)
            ? $"Manual checkpoint ({DateTime.Now:yyyy-MM-dd HH:mm})"
            : _labelInput.Trim();

        var created = await Props.Controller.CreateManualCheckpointAsync(msg);
        if (created == null)
        {
            await Props.ShowInfoAsync("Git Not Available", "Git executable was not found on PATH.", Tone.Warning);
            return;
        }

        _labelInput = string.Empty;
        await SelectCheckpointAsync(created);
        Props.ShowToast("Checkpoint saved", $"{created.ShortHash}: {created.Message}", Tone.Success);
    }

    private async Task RevertSelectedAsync()
    {
        if (_selectedHash == null)
            return;
        var cp = Props.Controller.Checkpoints.FirstOrDefault(c => c.CommitHash == _selectedHash);
        if (cp == null)
            return;

        if (!await Props.ShowConfirmAsync("Revert Configuration", $"Revert mod configuration & load order to checkpoint {cp.ShortHash}?\n\n\"{cp.Message}\"", "Revert", Tone.Warning))
            return;

        await Props.Controller.RevertToCheckpointAsync(cp.CommitHash, _deployOnRevert);
        Props.ShowToast("Reverted checkpoint", $"Restored {cp.ShortHash}.", Tone.Success);
    }

    private async Task ToggleAutoCheckpointAsync(bool enabled)
    {
        Props.Controller.State.Settings.AutoGitCheckpointOnDeploy = enabled;
        await Props.Controller.SaveOnlyAsync();
    }

    private void OpenRepoFolder()
    {
        var dir = Props.Controller.State.Settings.ConfigHistoryPath;
        if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
            Process.Start(new ProcessStartInfo { FileName = dir, UseShellExecute = true });
    }
}
