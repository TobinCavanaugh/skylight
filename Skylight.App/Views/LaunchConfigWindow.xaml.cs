using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Skylight.Core.Models;
using Skylight.Core.Services;
using Wpf.Ui.Controls;

namespace Skylight.App.Views;

public sealed class LaunchTargetItemViewModel
{
    public LaunchTarget Target { get; }
    public string Name => string.IsNullOrWhiteSpace(Target.Name) ? "(Unnamed)" : Target.Name;
    public string ExecutablePath => string.IsNullOrWhiteSpace(Target.ExecutablePath) ? "(Path not set)" : Target.ExecutablePath;
    public Visibility PrimaryVisibility => Target.IsPrimary ? Visibility.Visible : Visibility.Collapsed;

    public LaunchTargetItemViewModel(LaunchTarget target) => Target = target;
}

public partial class LaunchConfigWindow : FluentWindow
{
    private readonly AppSettings _settings;
    private readonly List<LaunchTarget> _workingList;
    private bool _suppressEditEvents;

    public List<LaunchTarget> ResultingTargets => _workingList;

    public LaunchConfigWindow(AppSettings settings)
    {
        _settings = settings;
        _workingList = settings.LaunchTargets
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

        InitializeComponent();
        RefreshList(0);
    }

    private void RefreshList(int selectIndex = -1)
    {
        var selectedId = (LstTargets.SelectedItem as LaunchTargetItemViewModel)?.Target.Id;
        var items = _workingList.Select(t => new LaunchTargetItemViewModel(t)).ToList();
        LstTargets.ItemsSource = items;

        if (selectIndex >= 0 && selectIndex < items.Count)
            LstTargets.SelectedIndex = selectIndex;
        else if (selectedId != null)
            LstTargets.SelectedItem = items.FirstOrDefault(i => i.Target.Id == selectedId);
        else if (items.Count > 0)
            LstTargets.SelectedIndex = 0;

        PanelEditor.IsEnabled = LstTargets.SelectedItem != null;
    }

    private void OnTargetSelected(object sender, SelectionChangedEventArgs e)
    {
        if (LstTargets.SelectedItem is not LaunchTargetItemViewModel vm)
        {
            PanelEditor.IsEnabled = false;
            return;
        }

        _suppressEditEvents = true;
        try
        {
            PanelEditor.IsEnabled = true;
            TxtName.Text = vm.Target.Name;
            TxtExePath.Text = vm.Target.ExecutablePath;
            TxtArguments.Text = vm.Target.Arguments ?? string.Empty;
            TxtWorkDir.Text = vm.Target.WorkingDirectory ?? string.Empty;
            ChkShowInQuickLaunch.IsChecked = vm.Target.ShowInQuickLaunch;
            ChkIsPrimary.IsChecked = vm.Target.IsPrimary;
        }
        finally
        {
            _suppressEditEvents = false;
        }
    }

    private void OnFieldEdited(object sender, TextChangedEventArgs e) => CommitEditorToCurrent();
    private void OnCheckboxEdited(object sender, RoutedEventArgs e) => CommitEditorToCurrent();

    private void CommitEditorToCurrent()
    {
        if (_suppressEditEvents || LstTargets.SelectedItem is not LaunchTargetItemViewModel vm)
            return;

        vm.Target.Name = TxtName.Text.Trim();
        vm.Target.ExecutablePath = TxtExePath.Text.Trim();
        vm.Target.Arguments = string.IsNullOrWhiteSpace(TxtArguments.Text) ? null : TxtArguments.Text.Trim();
        vm.Target.WorkingDirectory = string.IsNullOrWhiteSpace(TxtWorkDir.Text) ? null : TxtWorkDir.Text.Trim();
        vm.Target.ShowInQuickLaunch = ChkShowInQuickLaunch.IsChecked == true;

        bool wantsPrimary = ChkIsPrimary.IsChecked == true;
        if (wantsPrimary)
        {
            foreach (var other in _workingList)
                other.IsPrimary = other.Id == vm.Target.Id;
        }
        else
        {
            vm.Target.IsPrimary = false;
        }

        LstTargets.Items.Refresh();
    }

    private void OnAddClick(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Select Executable to Launch (SKSE, SSEEdit, BodySlide, etc.)",
            Filter = "Executables (*.exe)|*.exe|All Files (*.*)|*.*",
            InitialDirectory = !string.IsNullOrWhiteSpace(_settings.GamePath) && Directory.Exists(_settings.GamePath)
                ? _settings.GamePath
                : Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
        };

        if (dlg.ShowDialog() == true)
        {
            var exeName = Path.GetFileNameWithoutExtension(dlg.FileName);
            var target = new LaunchTarget
            {
                Name = exeName.Equals("skse64_loader", StringComparison.OrdinalIgnoreCase) ? "SKSE64" : exeName,
                ExecutablePath = dlg.FileName,
                WorkingDirectory = Path.GetDirectoryName(dlg.FileName),
                ShowInQuickLaunch = true,
                IsPrimary = _workingList.Count == 0
            };
            _workingList.Add(target);
            RefreshList(_workingList.Count - 1);
        }
    }

    private void OnRemoveClick(object sender, RoutedEventArgs e)
    {
        if (LstTargets.SelectedItem is not LaunchTargetItemViewModel vm)
            return;

        _workingList.RemoveAll(t => t.Id == vm.Target.Id);
        if (_workingList.Count > 0 && _workingList.All(t => !t.IsPrimary))
            _workingList[0].IsPrimary = true;
        RefreshList(0);
    }

    private void OnMoveUpClick(object sender, RoutedEventArgs e) => MoveSelected(-1);
    private void OnMoveDownClick(object sender, RoutedEventArgs e) => MoveSelected(+1);

    private void MoveSelected(int delta)
    {
        int idx = LstTargets.SelectedIndex;
        if (idx < 0) return;

        int next = Math.Clamp(idx + delta, 0, _workingList.Count - 1);
        if (next == idx) return;

        var item = _workingList[idx];
        _workingList.RemoveAt(idx);
        _workingList.Insert(next, item);
        RefreshList(next);
    }

    private void OnBrowseExeClick(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Select Executable",
            Filter = "Executables (*.exe)|*.exe|All Files (*.*)|*.*"
        };
        if (dlg.ShowDialog() == true)
        {
            TxtExePath.Text = dlg.FileName;
            if (string.IsNullOrWhiteSpace(TxtWorkDir.Text))
                TxtWorkDir.Text = Path.GetDirectoryName(dlg.FileName) ?? string.Empty;
        }
    }

    private void OnBrowseWorkDirClick(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Select Working Directory" };
        if (dlg.ShowDialog() == true)
            TxtWorkDir.Text = dlg.FolderName;
    }

    private void OnDetectDefaultsClick(object sender, RoutedEventArgs e)
    {
        var defaults = PathDetector.DetectDefaultLaunchTargets(_settings);
        foreach (var d in defaults)
        {
            var existing = _workingList.FirstOrDefault(t => t.Id == d.Id || t.Name.Equals(d.Name, StringComparison.OrdinalIgnoreCase));
            if (existing == null)
                _workingList.Add(d);
            else if (string.IsNullOrWhiteSpace(existing.ExecutablePath) && !string.IsNullOrWhiteSpace(d.ExecutablePath))
                existing.ExecutablePath = d.ExecutablePath;
        }
        RefreshList(0);
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        CommitEditorToCurrent();
        DialogResult = true;
        Close();
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
