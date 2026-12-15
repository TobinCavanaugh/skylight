using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Skylight.App.Services;
using Skylight.Core.Models;

namespace Skylight.App.Views;

public sealed class CheckpointRowViewModel
{
    public GitCheckpointInfo Info { get; }
    public string ShortHash => Info.ShortHash;
    public string Message => Info.Message;
    public string TimestampDisplay => Info.CommittedAtUtc.ToLocalTime().ToString("MMM dd HH:mm");
    public string KindLabel => Info.IsAutoDeploy ? "Auto-Deploy" : "Manual";
    public Brush KindBackground => new SolidColorBrush(Info.IsAutoDeploy
        ? Color.FromRgb(27, 77, 46)
        : Color.FromRgb(67, 56, 120));
    public Brush KindForeground => new SolidColorBrush(Info.IsAutoDeploy
        ? Color.FromRgb(140, 233, 154)
        : Color.FromRgb(196, 181, 253));

    public CheckpointRowViewModel(GitCheckpointInfo info) => Info = info;
}

public partial class CheckpointsPage : UserControl
{
    private readonly AppController _controller;
    private bool _suppressAutoToggle;

    public CheckpointsPage(AppController controller)
    {
        _controller = controller;
        InitializeComponent();
        _controller.StateChanged += RefreshList;
        RefreshList();
    }

    private void OnPageSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (ColHistory != null)
            ColHistory.Width = new GridLength(e.NewSize.Width < 740 ? 225 : 310);
    }

    public void RefreshList()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(RefreshList);
            return;
        }

        _suppressAutoToggle = true;
        try
        {
            ChkAutoCheckpoint.IsChecked = _controller.State.Settings.AutoGitCheckpointOnDeploy;
        }
        finally
        {
            _suppressAutoToggle = false;
        }

        if (!_controller.IsGitAvailable)
        {
            TxtDiffTitle.Text = "Git CLI not detected";
            TxtDiffSubtitle.Text = "Install Git for Windows to enable configuration checkpoints.";
            BtnCreateCheckpoint.IsEnabled = false;
            return;
        }

        var prevHash = (LstCheckpoints.SelectedItem as CheckpointRowViewModel)?.Info.CommitHash;
        var rows = _controller.Checkpoints.Select(c => new CheckpointRowViewModel(c)).ToList();
        LstCheckpoints.ItemsSource = rows;

        if (prevHash != null)
            LstCheckpoints.SelectedItem = rows.FirstOrDefault(r => r.Info.CommitHash == prevHash);
        else if (rows.Count > 0)
            LstCheckpoints.SelectedIndex = 0;
    }

    private async void OnAutoCheckpointToggled(object sender, RoutedEventArgs e)
    {
        if (_suppressAutoToggle)
            return;
        _controller.State.Settings.AutoGitCheckpointOnDeploy = ChkAutoCheckpoint.IsChecked == true;
        await _controller.SaveOnlyAsync();
    }

    private async void OnCreateCheckpointClick(object sender, RoutedEventArgs e)
    {
        var msg = TxtCheckpointMessage.Text.Trim();
        if (string.IsNullOrWhiteSpace(msg))
            msg = $"Manual checkpoint ({DateTime.Now:yyyy-MM-dd HH:mm})";

        try
        {
            BtnCreateCheckpoint.IsEnabled = false;
            await _controller.CreateManualCheckpointAsync(msg);
            TxtCheckpointMessage.Text = string.Empty;
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Failed to create checkpoint:\n{ex.Message}", "Git Checkpoint Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            BtnCreateCheckpoint.IsEnabled = true;
        }
    }

    private async void OnCheckpointSelected(object sender, SelectionChangedEventArgs e)
    {
        if (LstCheckpoints.SelectedItem is not CheckpointRowViewModel row)
        {
            BtnRevert.IsEnabled = false;
            return;
        }

        BtnRevert.IsEnabled = true;
        TxtDiffTitle.Text = $"{row.ShortHash} — {row.Message}";
        TxtDiffSubtitle.Text = $"Committed {row.Info.CommittedAtUtc.ToLocalTime():f}";

        try
        {
            var diff = await _controller.GetCheckpointDiffAsync(row.Info.CommitHash);
            LstSummaryChanges.ItemsSource = diff.SummaryChanges;
            TxtRawDiff.Text = string.IsNullOrWhiteSpace(diff.RawDiff) ? "(No file changes in this commit)" : diff.RawDiff;
        }
        catch (Exception ex)
        {
            TxtRawDiff.Text = $"Could not load diff: {ex.Message}";
        }
    }

    private async void OnRevertClick(object sender, RoutedEventArgs e)
    {
        if (LstCheckpoints.SelectedItem is not CheckpointRowViewModel row)
            return;

        if (MessageBox.Show(
            $"Revert mod list, priorities, categories, and plugin load order to checkpoint {row.ShortHash}?\n\n\"{row.Message}\"\n\n(A new revert commit will be recorded in Git history so nothing is lost.)",
            "Revert Configuration",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            BtnRevert.IsEnabled = false;
            bool deployAfter = ChkDeployOnRevert.IsChecked == true;
            await _controller.RevertToCheckpointAsync(row.Info.CommitHash, deployAfter);
            MessageBox.Show(
                deployAfter
                    ? $"Reverted configuration to {row.ShortHash} and deployed to Skyrim Data."
                    : $"Reverted configuration to {row.ShortHash}.",
                "Revert Complete",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Revert failed:\n{ex.Message}", "Revert Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            BtnRevert.IsEnabled = true;
        }
    }

    private void OnOpenRepoClick(object sender, RoutedEventArgs e)
    {
        var path = _controller.State.Settings.ConfigHistoryPath;
        if (!string.IsNullOrWhiteSpace(path) && Directory.Exists(path))
            Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
    }
}
