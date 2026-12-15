using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Skylight.Core.Models;
using Wpf.Ui.Controls;

namespace Skylight.App.Views;

public sealed class CategoryRowViewModel
{
    public ModCategoryDefinition Category { get; }
    public string Name => Category.Name;
    public Brush ColorBrush => TryBrush(Category.ColorHex);

    public CategoryRowViewModel(ModCategoryDefinition cat) => Category = cat;

    public static Brush TryBrush(string? hex)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(hex) && ColorConverter.ConvertFromString(hex) is Color c)
                return new SolidColorBrush(c);
        }
        catch
        {
            // Fallback
        }
        return new SolidColorBrush(Color.FromRgb(100, 116, 139));
    }
}

public partial class CategoryEditorWindow : FluentWindow
{
    private static readonly string[] Swatches =
    {
        "#3B82F6", "#6366F1", "#8B5CF6", "#EC4899",
        "#EF4444", "#F97316", "#F59E0B", "#EAB308",
        "#22C55E", "#10B981", "#14B8A6", "#06B6D4",
        "#64748B", "#94A3B8"
    };

    private readonly List<ModCategoryDefinition> _working;
    private bool _suppress;

    public List<ModCategoryDefinition> ResultingCategories => _working;

    public CategoryEditorWindow(IEnumerable<ModCategoryDefinition> existing)
    {
        _working = existing
            .OrderBy(c => c.SortOrder)
            .Select((c, i) => new ModCategoryDefinition { Name = c.Name, ColorHex = c.ColorHex, SortOrder = i })
            .ToList();

        InitializeComponent();
        BuildSwatches();
        RefreshList(0);
    }

    private void BuildSwatches()
    {
        foreach (var hex in Swatches)
        {
            var btn = new System.Windows.Controls.Button
            {
                Width = 28,
                Height = 28,
                Margin = new Thickness(0, 0, 6, 6),
                Background = CategoryRowViewModel.TryBrush(hex),
                BorderBrush = new SolidColorBrush(Color.FromArgb(90, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                ToolTip = hex
            };
            btn.Click += (_, _) =>
            {
                TxtColorHex.Text = hex;
            };
            PanelSwatches.Children.Add(btn);
        }
    }

    private void RefreshList(int index = -1)
    {
        var items = _working.Select(c => new CategoryRowViewModel(c)).ToList();
        LstCategories.ItemsSource = items;
        if (index >= 0 && index < items.Count)
            LstCategories.SelectedIndex = index;
        else if (items.Count > 0)
            LstCategories.SelectedIndex = 0;

        PanelEditor.IsEnabled = LstCategories.SelectedItem != null;
    }

    private void OnCategorySelected(object sender, SelectionChangedEventArgs e)
    {
        if (LstCategories.SelectedItem is not CategoryRowViewModel vm)
        {
            PanelEditor.IsEnabled = false;
            return;
        }

        _suppress = true;
        try
        {
            PanelEditor.IsEnabled = true;
            TxtName.Text = vm.Category.Name;
            TxtColorHex.Text = vm.Category.ColorHex;
            ColorPreview.Background = CategoryRowViewModel.TryBrush(vm.Category.ColorHex);
        }
        finally
        {
            _suppress = false;
        }
    }

    private void OnFieldEdited(object sender, TextChangedEventArgs e)
    {
        if (_suppress || LstCategories.SelectedItem is not CategoryRowViewModel vm)
            return;

        vm.Category.Name = TxtName.Text.Trim();
        vm.Category.ColorHex = TxtColorHex.Text.Trim();
        ColorPreview.Background = CategoryRowViewModel.TryBrush(vm.Category.ColorHex);
        LstCategories.Items.Refresh();
    }

    private void OnAddClick(object sender, RoutedEventArgs e)
    {
        _working.Add(new ModCategoryDefinition
        {
            Name = $"Custom {_working.Count + 1}",
            ColorHex = "#3B82F6",
            SortOrder = _working.Count
        });
        RefreshList(_working.Count - 1);
    }

    private void OnDeleteClick(object sender, RoutedEventArgs e)
    {
        if (LstCategories.SelectedItem is not CategoryRowViewModel vm)
            return;
        _working.Remove(vm.Category);
        for (int i = 0; i < _working.Count; i++)
            _working[i].SortOrder = i;
        RefreshList(0);
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        for (int i = 0; i < _working.Count; i++)
            _working[i].SortOrder = i;
        DialogResult = true;
        Close();
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
