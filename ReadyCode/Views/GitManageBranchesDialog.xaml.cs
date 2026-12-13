// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using ReadyCode.Git;
using ReadyCode.Models;

namespace ReadyCode.Views;

/// <summary>
/// What <see cref="GitManageBranchesDialog"/> asks the main window to do. Each action runs
/// through the main window, so it's reported (and refreshes everything) like the same action
/// from the Git menu; the window passed is the one to show further dialogs over.
/// </summary>
/// <param name="LoadBranches">Reads the branch list, or null if it couldn't be read.</param>
/// <param name="Switch">Switches to a branch.</param>
/// <param name="Create">Creates a branch, starting from the one given (or the current one).</param>
/// <param name="Rename">Renames a local branch.</param>
/// <param name="Merge">Merges a branch into the current one.</param>
/// <param name="Delete">Deletes a branch: a local one, or a remote one from its remote.</param>
public sealed record GitBranchActions(
    Func<Task<IReadOnlyList<GitBranch>?>> LoadBranches,
    Func<Window, GitBranch, Task> Switch,
    Func<Window, GitBranch?, Task> Create,
    Func<Window, GitBranch, Task> Rename,
    Func<Window, GitBranch, Task> Merge,
    Func<Window, GitBranch, Task> Delete);

/// <summary>
/// Lists the local and remote branches with buttons to switch to, create, rename, merge and
/// delete them - Git › Manage Branches.
/// </summary>
public partial class GitManageBranchesDialog : Window
{
    #region Private Fields

    private readonly GitBranchActions _actions;
    private IReadOnlyList<GitBranch> _branches = [];
    private bool _busy;

    #endregion

    #region Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="GitManageBranchesDialog"/> class.
    /// </summary>
    /// <param name="actions">What the buttons do.</param>
    public GitManageBranchesDialog(GitBranchActions actions)
    {
        _actions = actions;
        Opacity = 0;
        InitializeComponent();
        ContentRendered += (_, _) => Opacity = 1;
        Loaded += async (_, _) =>
        {
            await ReloadAsync(null);
            FilterBox.Focus();
        };
    }

    #endregion

    #region Private Methods

    // One row. The group name ("Branches" / "Remote branches") drives the list's headings.
    private sealed record Row(GitBranch Branch, string Group, string Icon, string Detail);

    private async Task ReloadAsync(string? select)
    {
        _branches = await _actions.LoadBranches() ?? _branches;
        string? keep = select ?? (BranchList.SelectedItem as Row)?.Branch.Name;
        ApplyFilter();
        var row = BranchList.Items.OfType<Row>().FirstOrDefault(r => r.Branch.Name == keep)
            ?? BranchList.Items.OfType<Row>().FirstOrDefault(r => r.Branch.IsCurrent)
            ?? BranchList.Items.OfType<Row>().FirstOrDefault();
        BranchList.SelectedItem = row;
        if (row != null) BranchList.ScrollIntoView(row);
        UpdateButtons();
    }

    private void ApplyFilter()
    {
        string text = FilterBox.Text.Trim();
        FilterPlaceholder.Visibility = FilterBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

        var now = DateTimeOffset.Now;
        var rows = _branches
            .Where(b => text.Length == 0 || b.Name.Contains(text, StringComparison.OrdinalIgnoreCase))
            .Select(b =>
            {
                string age = b.Committed == DateTimeOffset.MinValue ? string.Empty : $" • {GitStashItem.Age(b.Committed, now)}";
                string tracking = b.Upstream != null ? $"→ {b.Upstream} • " : string.Empty;
                return new Row(b, b.IsRemote ? "Remote branches" : "Branches",
                    b.IsCurrent ? "" : b.IsRemote ? "" : string.Empty,
                    $"{tracking}{b.CommitId} {b.Subject}{age}");
            })
            .ToList();

        var view = new ListCollectionView(rows);
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(Row.Group)));
        BranchList.ItemsSource = view;
    }

    private void UpdateButtons()
    {
        var branch = (BranchList.SelectedItem as Row)?.Branch;
        bool selected = branch != null && !_busy;
        SwitchButton.IsEnabled = selected && !branch!.IsCurrent;
        RenameButton.IsEnabled = selected && !branch!.IsRemote;
        MergeButton.IsEnabled  = selected && !branch!.IsCurrent;
        DeleteButton.IsEnabled = selected && !branch!.IsCurrent;
        NewButton.IsEnabled    = !_busy;
        DeleteButton.Content   = branch?.IsRemote == true ? "_Delete from Remote..." : "_Delete...";

        InfoText.Text = branch == null ? string.Empty
            : branch.IsCurrent ? $"\"{branch.Name}\" is the current branch."
            : branch.IsRemote ? $"Switching to \"{branch.Name}\" creates a local branch \"{branch.LocalName}\" that tracks it."
            : string.Empty;
    }

    // Runs one action with the buttons off, then shows the list as it now is.
    private async Task RunAsync(Func<Window, GitBranch, Task> action, string? selectAfter = null)
    {
        if (_busy || (BranchList.SelectedItem as Row)?.Branch is not { } branch) return;
        _busy = true;
        UpdateButtons();
        try
        {
            await action(this, branch);
        }
        finally
        {
            _busy = false;
            await ReloadAsync(selectAfter);
            Activate();
        }
    }

    private void FilterBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        ApplyFilter();
        BranchList.SelectedIndex = BranchList.Items.Count > 0 ? 0 : -1;
        UpdateButtons();
    }

    private void BranchList_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateButtons();

    private async void BranchList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (SwitchButton.IsEnabled) await RunAsync(_actions.Switch);
    }

    private async void Switch_Click(object sender, RoutedEventArgs e) => await RunAsync(_actions.Switch);

    private async void New_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        _busy = true;
        UpdateButtons();
        try
        {
            await _actions.Create(this, (BranchList.SelectedItem as Row)?.Branch);
        }
        finally
        {
            _busy = false;
            await ReloadAsync(null);
            Activate();
        }
    }

    private async void Rename_Click(object sender, RoutedEventArgs e) => await RunAsync(_actions.Rename);

    private async void Merge_Click(object sender, RoutedEventArgs e) => await RunAsync(_actions.Merge);

    private async void Delete_Click(object sender, RoutedEventArgs e) => await RunAsync(_actions.Delete);

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    #endregion
}
