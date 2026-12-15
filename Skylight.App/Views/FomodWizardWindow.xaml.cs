using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Skylight.Core.Services;
using Wpf.Ui.Controls;
using TextBlock = System.Windows.Controls.TextBlock;

namespace Skylight.App.Views;

public partial class FomodWizardWindow : FluentWindow
{
    private readonly FomodPackage _package;
    private readonly FomodEnvironmentContext _env;
    private readonly HashSet<string> _selectedPluginIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<int> _initializedStepIndices = new();
    private readonly List<int> _history = new();
    private int _currentStepIndex;

    public IReadOnlySet<string> SelectedPluginIds => _selectedPluginIds;

    public FomodWizardWindow(FomodPackage package, FomodEnvironmentContext env)
    {
        _package = package;
        _env = env;
        InitializeComponent();

        WizardTitleBar.Title = $"Configure: {package.ModuleName}";
        TxtModuleTitle.Text = string.IsNullOrWhiteSpace(package.Version)
            ? package.ModuleName
            : $"{package.ModuleName} (v{package.Version})";

        // Pre-populate recommended defaults across all steps
        foreach (var id in FomodService.GetRecommendedSelections(package, env))
            _selectedPluginIds.Add(id);

        _currentStepIndex = FindNextVisibleStepIndex(0, forward: true);
        if (_currentStepIndex < 0)
        {
            // No visible steps -> install required/conditional files directly
            Loaded += (_, _) =>
            {
                DialogResult = true;
                Close();
            };
            return;
        }

        RenderCurrentStep();
        ShowPreview(_package.ModuleName, _package.Description ?? "Configure installation options.", _package.ModuleImagePath);
    }

    private int FindNextVisibleStepIndex(int startIndex, bool forward)
    {
        int stepDelta = forward ? 1 : -1;
        for (int idx = startIndex; idx >= 0 && idx < _package.Steps.Count; idx += stepDelta)
        {
            var flags = FomodService.ComputeFlags(_package, _selectedPluginIds, _env, upToExclusiveStepIndex: idx);
            if (FomodService.EvaluateDependency(_package.Steps[idx].Visible, flags, _env))
                return idx;
        }
        return -1;
    }

    private int CountVisibleStepsEstimate()
    {
        var flags = FomodService.ComputeFlags(_package, _selectedPluginIds, _env);
        int count = 0;
        foreach (var s in _package.Steps)
        {
            if (FomodService.EvaluateDependency(s.Visible, flags, _env))
                count++;
        }
        return Math.Max(1, count);
    }

    private void RenderCurrentStep()
    {
        PanelGroups.Children.Clear();
        if (_currentStepIndex < 0 || _currentStepIndex >= _package.Steps.Count)
            return;

        var step = _package.Steps[_currentStepIndex];
        var flags = FomodService.ComputeFlags(_package, _selectedPluginIds, _env, upToExclusiveStepIndex: _currentStepIndex);

        if (!_initializedStepIndices.Contains(_currentStepIndex))
        {
            _initializedStepIndices.Add(_currentStepIndex);
            // Ensure defaults for this step are valid given current flags
            foreach (var group in step.Groups)
            {
                var currentInGroup = group.Plugins.Where(p => _selectedPluginIds.Contains(p.Id)).ToList();
                if (currentInGroup.Count == 0 &&
                    (group.Type == FomodGroupType.SelectExactlyOne ||
                     group.Type == FomodGroupType.SelectAtLeastOne ||
                     group.Type == FomodGroupType.SelectAll))
                {
                    foreach (var defId in FomodService.GetDefaultSelectionsForGroup(group, flags, _env))
                        _selectedPluginIds.Add(defId);
                }
            }
        }

        int totalVisible = CountVisibleStepsEstimate();
        int currentOrdinal = Math.Min(totalVisible, _history.Count + 1);
        TxtStepCounter.Text = $"Step {currentOrdinal} of {totalVisible}";
        PrgSteps.Maximum = totalVisible;
        PrgSteps.Value = currentOrdinal;
        TxtStepTitle.Text = step.Name;

        bool hasNext = FindNextVisibleStepIndex(_currentStepIndex + 1, forward: true) >= 0;
        BtnBack.IsEnabled = _history.Count > 0;
        BtnNext.Content = hasNext ? "Next" : "Install";

        foreach (var group in step.Groups)
        {
            var card = new Wpf.Ui.Controls.Card
            {
                Padding = new Thickness(12),
                Margin = new Thickness(0, 0, 0, 12)
            };

            var stack = new StackPanel();
            var headerRow = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var ruleHint = new TextBlock
            {
                Text = FormatGroupTypeHint(group.Type),
                FontSize = 11,
                Opacity = 0.65,
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(ruleHint, Dock.Right);
            headerRow.Children.Add(ruleHint);

            headerRow.Children.Add(new TextBlock
            {
                Text = group.Name,
                FontSize = 14.5,
                FontWeight = FontWeights.SemiBold
            });
            stack.Children.Add(headerRow);

            var radioGroupName = $"grp_{_currentStepIndex}_{group.Name}_{Guid.NewGuid():N}";

            if (group.Type == FomodGroupType.SelectAtMostOne)
            {
                bool noneSelected = group.Plugins.All(p => !_selectedPluginIds.Contains(p.Id));
                var noneRadio = new RadioButton
                {
                    GroupName = radioGroupName,
                    Content = "(None)",
                    IsChecked = noneSelected,
                    Margin = new Thickness(2, 3, 2, 3),
                    Opacity = 0.75
                };
                noneRadio.Checked += (_, _) =>
                {
                    foreach (var p in group.Plugins)
                        _selectedPluginIds.Remove(p.Id);
                };
                stack.Children.Add(noneRadio);
            }

            foreach (var plugin in group.Plugins)
            {
                var pType = FomodService.ResolvePluginType(plugin, flags, _env);
                bool isUsable = pType != FomodPluginType.NotUsable;
                bool isSelected = _selectedPluginIds.Contains(plugin.Id);

                if (pType == FomodPluginType.Required && isUsable && !isSelected)
                {
                    _selectedPluginIds.Add(plugin.Id);
                    isSelected = true;
                }
                else if (!isUsable && isSelected)
                {
                    _selectedPluginIds.Remove(plugin.Id);
                    isSelected = false;
                }

                var labelStack = new StackPanel { Orientation = Orientation.Horizontal };
                labelStack.Children.Add(new TextBlock
                {
                    Text = plugin.Name,
                    VerticalAlignment = VerticalAlignment.Center
                });

                if (pType == FomodPluginType.Recommended)
                {
                    labelStack.Children.Add(CreateTagBadge("Recommended", Color.FromRgb(27, 77, 46), Color.FromRgb(140, 233, 154)));
                }
                else if (pType == FomodPluginType.Required)
                {
                    labelStack.Children.Add(CreateTagBadge("Required", Color.FromRgb(30, 58, 95), Color.FromRgb(144, 205, 244)));
                }
                else if (pType == FomodPluginType.NotUsable)
                {
                    labelStack.Children.Add(CreateTagBadge("Unavailable", Color.FromRgb(75, 28, 34), Color.FromRgb(255, 168, 178)));
                }

                if (group.Type is FomodGroupType.SelectExactlyOne or FomodGroupType.SelectAtMostOne)
                {
                    var rb = new RadioButton
                    {
                        GroupName = radioGroupName,
                        Content = labelStack,
                        IsChecked = isSelected,
                        IsEnabled = isUsable && pType != FomodPluginType.Required,
                        Margin = new Thickness(2, 4, 2, 4)
                    };
                    rb.Checked += (_, _) =>
                    {
                        foreach (var other in group.Plugins)
                            _selectedPluginIds.Remove(other.Id);
                        _selectedPluginIds.Add(plugin.Id);
                        ShowPreview(plugin.Name, plugin.Description, plugin.ImagePath ?? _package.ModuleImagePath);
                    };
                    rb.MouseEnter += (_, _) => ShowPreview(plugin.Name, plugin.Description, plugin.ImagePath ?? _package.ModuleImagePath);
                    stack.Children.Add(rb);
                }
                else
                {
                    var cb = new CheckBox
                    {
                        Content = labelStack,
                        IsChecked = isSelected,
                        IsEnabled = isUsable && group.Type != FomodGroupType.SelectAll && pType != FomodPluginType.Required,
                        Margin = new Thickness(2, 4, 2, 4)
                    };
                    cb.Checked += (_, _) =>
                    {
                        _selectedPluginIds.Add(plugin.Id);
                        ShowPreview(plugin.Name, plugin.Description, plugin.ImagePath ?? _package.ModuleImagePath);
                    };
                    cb.Unchecked += (_, _) =>
                    {
                        _selectedPluginIds.Remove(plugin.Id);
                    };
                    cb.MouseEnter += (_, _) => ShowPreview(plugin.Name, plugin.Description, plugin.ImagePath ?? _package.ModuleImagePath);
                    stack.Children.Add(cb);
                }
            }

            card.Content = stack;
            PanelGroups.Children.Add(card);
        }
    }

    private void ShowPreview(string title, string description, string? imagePath)
    {
        TxtPreviewTitle.Text = title;
        TxtPreviewDescription.Text = string.IsNullOrWhiteSpace(description) ? "No description provided." : description;

        if (!string.IsNullOrWhiteSpace(imagePath) && File.Exists(imagePath))
        {
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.UriSource = new Uri(imagePath, UriKind.Absolute);
                bmp.EndInit();
                ImgPreview.Source = bmp;
                TxtNoImage.Visibility = Visibility.Collapsed;
                return;
            }
            catch
            {
                // Fall back to no preview if image format is unsupported (e.g. missing codec)
            }
        }

        ImgPreview.Source = null;
        TxtNoImage.Visibility = Visibility.Visible;
    }

    private bool ValidateCurrentStep()
    {
        var step = _package.Steps[_currentStepIndex];
        var flags = FomodService.ComputeFlags(_package, _selectedPluginIds, _env, upToExclusiveStepIndex: _currentStepIndex);

        foreach (var group in step.Groups)
        {
            int count = group.Plugins.Count(p => _selectedPluginIds.Contains(p.Id));
            int usableCount = group.Plugins.Count(p => FomodService.ResolvePluginType(p, flags, _env) != FomodPluginType.NotUsable);

            if (group.Type == FomodGroupType.SelectExactlyOne && usableCount > 0 && count != 1)
            {
                System.Windows.MessageBox.Show($"Please select exactly one option in '{group.Name}'.", "Selection Required", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
                return false;
            }

            if (group.Type == FomodGroupType.SelectAtLeastOne && usableCount > 0 && count < 1)
            {
                System.Windows.MessageBox.Show($"Please select at least one option in '{group.Name}'.", "Selection Required", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
                return false;
            }
        }
        return true;
    }

    private void OnNextClick(object sender, RoutedEventArgs e)
    {
        if (!ValidateCurrentStep())
            return;

        int nextIdx = FindNextVisibleStepIndex(_currentStepIndex + 1, forward: true);
        if (nextIdx >= 0)
        {
            _history.Add(_currentStepIndex);
            _currentStepIndex = nextIdx;
            RenderCurrentStep();
        }
        else
        {
            DialogResult = true;
            Close();
        }
    }

    private void OnBackClick(object sender, RoutedEventArgs e)
    {
        if (_history.Count == 0)
            return;

        _currentStepIndex = _history[^1];
        _history.RemoveAt(_history.Count - 1);
        RenderCurrentStep();
    }

    private void OnResetRecommendedClick(object sender, RoutedEventArgs e)
    {
        _selectedPluginIds.Clear();
        _initializedStepIndices.Clear();
        foreach (var id in FomodService.GetRecommendedSelections(_package, _env))
            _selectedPluginIds.Add(id);
        RenderCurrentStep();
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private static Border CreateTagBadge(string text, Color bg, Color fg) => new()
    {
        Background = new SolidColorBrush(bg),
        CornerRadius = new CornerRadius(4),
        Padding = new Thickness(6, 1, 6, 1),
        Margin = new Thickness(8, 0, 0, 0),
        Child = new TextBlock
        {
            Text = text,
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(fg)
        }
    };

    private static string FormatGroupTypeHint(FomodGroupType type) => type switch
    {
        FomodGroupType.SelectExactlyOne => "Choose one",
        FomodGroupType.SelectAtMostOne => "Choose at most one",
        FomodGroupType.SelectAtLeastOne => "Choose one or more",
        FomodGroupType.SelectAll => "All required",
        _ => "Optional"
    };
}
