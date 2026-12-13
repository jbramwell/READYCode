// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Collections.Concurrent;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ReadyCode.Git;
using ReadyCode.Models;
using ReadyCode.ViewModels;

namespace ReadyCode.Views;

// Stashes: the Stashes section of the Source Control panel, and the Git › Stash commands.
public partial class MainWindow
{
    #region Stash Fields

    // A stash and its files, read off the UI thread during a refresh.
    private sealed record GitStashItemData(GitStash Stash, IReadOnlyList<GitStashFile> Files);

    // A stash's files never change (its commit is fixed), so they're read once per stash rather
    // than on every refresh. Keyed by the stash's commit.
    private readonly ConcurrentDictionary<string, IReadOnlyList<GitStashFile>> _gitStashFiles = new();

    #endregion

    #region Stash Commands

    /// <summary>Gets the command that stashes all changes, untracked files included.</summary>
    public ICommand GitStashAllCommand { get; private set; } = null!;

    /// <summary>Gets the command that stashes only the staged changes.</summary>
    public ICommand GitStashStagedCommand { get; private set; } = null!;

    /// <summary>Gets the command that stashes the unstaged changes, keeping what's staged.</summary>
    public ICommand GitStashUnstagedCommand { get; private set; } = null!;

    /// <summary>Gets the command that applies the most recent stash and keeps it.</summary>
    public ICommand GitApplyLatestStashCommand { get; private set; } = null!;

    /// <summary>Gets the command that applies the most recent stash and removes it.</summary>
    public ICommand GitPopStashCommand { get; private set; } = null!;

    /// <summary>Gets the command that applies the stash given as the parameter and keeps it.</summary>
    public ICommand GitApplyStashCommand { get; private set; } = null!;

    /// <summary>Gets the command that applies the stash given as the parameter and removes it.</summary>
    public ICommand GitPopStashItemCommand { get; private set; } = null!;

    /// <summary>Gets the command that deletes the stash given as the parameter.</summary>
    public ICommand GitDropStashCommand { get; private set; } = null!;

    /// <summary>Gets the command that deletes every stash.</summary>
    public ICommand GitDropAllStashesCommand { get; private set; } = null!;

    #endregion

    #region Stash Setup

    private void InitializeStashCommands()
    {
        bool CanRunOnRepository() => _gitRepository != null && !ViewModel.IsGitBusy;

        GitStashAllCommand         = new RelayCommand(async _ => await StashAsync(GitStashMode.All),
            _ => CanRunOnRepository() && ViewModel.GitChangeCount > 0);
        GitStashStagedCommand      = new RelayCommand(async _ => await StashAsync(GitStashMode.Staged),
            _ => CanRunOnRepository() && ItemsOf(null, GitChangeGroupKind.Staged).Count > 0);
        GitStashUnstagedCommand    = new RelayCommand(async _ => await StashAsync(GitStashMode.Unstaged),
            _ => CanRunOnRepository() && ItemsOf(null, GitChangeGroupKind.Changes).Count > 0);
        GitApplyLatestStashCommand = new RelayCommand(async _ => await ApplyStashAsync(LatestStash, pop: false),
            _ => CanRunOnRepository() && LatestStash != null);
        GitPopStashCommand         = new RelayCommand(async _ => await ApplyStashAsync(LatestStash, pop: true),
            _ => CanRunOnRepository() && LatestStash != null);
        GitApplyStashCommand       = new RelayCommand(async p => await ApplyStashAsync(p as GitStashItem, pop: false),
            p => CanRunOnRepository() && p is GitStashItem);
        GitPopStashItemCommand     = new RelayCommand(async p => await ApplyStashAsync(p as GitStashItem, pop: true),
            p => CanRunOnRepository() && p is GitStashItem);
        GitDropStashCommand        = new RelayCommand(async p => await DropStashAsync(p as GitStashItem),
            p => CanRunOnRepository() && p is GitStashItem);
        GitDropAllStashesCommand   = new RelayCommand(async _ => await DropAllStashesAsync(),
            _ => CanRunOnRepository() && LatestStash != null);
    }

    private GitStashGroup? StashGroup => ViewModel.GitChangeGroups.OfType<GitStashGroup>().FirstOrDefault();

    private GitStashItem? LatestStash => StashGroup?.Items.FirstOrDefault();

    #endregion

    #region Stash List

    // Runs off the UI thread as part of a refresh. Null means the list couldn't be read, so the
    // panel keeps showing the last one rather than emptying it.
    private async Task<IReadOnlyList<GitStashItemData>?> LoadStashesAsync(GitRepository repository)
    {
        try
        {
            var stashes = await repository.GetStashesAsync();
            var result = new List<GitStashItemData>(stashes.Count);
            foreach (var stash in stashes)
            {
                if (!_gitStashFiles.TryGetValue(stash.CommitId, out var files))
                {
                    files = await repository.GetStashFilesAsync(stash);
                    _gitStashFiles[stash.CommitId] = files;
                }
                result.Add(new GitStashItemData(stash, files));
            }
            return result;
        }
        catch (Exception ex) when (ex is GitCommandException or TimeoutException or IOException or Win32Exception or InvalidOperationException)
        {
            return null;
        }
    }

    // Shows the stashes as the last section, updating rows in place so expanded stashes stay
    // expanded. A stash's index can change (a newer one was dropped) while its row stays.
    private void ApplyGitStashes(IReadOnlyList<GitStashItemData> stashes)
    {
        var groups = ViewModel.GitChangeGroups;
        var group = StashGroup;

        if (stashes.Count == 0)
        {
            if (group != null) groups.Remove(group);
            _gitStashFiles.Clear();
            return;
        }

        if (group == null)
        {
            group = new GitStashGroup();
            groups.Add(group);
        }

        var existing = group.Items.ToDictionary(i => i.Key);
        var desired = stashes
            .Select(s => existing.TryGetValue(s.Stash.CommitId, out var item) ? item : new GitStashItem(s.Stash, s.Files))
            .ToList();
        ObservableCollectionDiffUtil.Apply(group.Items, desired, i => i.Key);
        foreach (var data in stashes)
            if (existing.TryGetValue(data.Stash.CommitId, out var item)) item.Stash = data.Stash;

        // Forget dropped stashes' files.
        var live = stashes.Select(s => s.Stash.CommitId).ToHashSet();
        foreach (string commit in _gitStashFiles.Keys)
            if (!live.Contains(commit)) _gitStashFiles.TryRemove(commit, out _);

        CommandManager.InvalidateRequerySuggested();
    }

    #endregion

    #region Stash Operations

    // Asks for an optional message, then stashes. The section's row(s) disappear; tabs showing
    // stashed files are brought up to date by the external-change check afterwards.
    private async Task StashAsync(GitStashMode mode)
    {
        var (title, prompt, affected) = mode switch
        {
            GitStashMode.Staged => ("Stash Staged Changes",
                "Sets the staged changes aside. Unstaged changes and new files stay where they are.",
                ItemsOf(null, GitChangeGroupKind.Staged)),
            GitStashMode.Unstaged => ("Stash Unstaged Changes",
                "Sets the unstaged changes and new files aside. What's staged stays, ready to commit.",
                ItemsOf(null, GitChangeGroupKind.Changes)),
            _ => ("Stash All Changes",
                "Sets all your changes aside, including new files, leaving the work tree as it was at the last commit.",
                ItemsOf(null, GitChangeGroupKind.Staged).Concat(ItemsOf(null, GitChangeGroupKind.Changes)).ToList()),
        };
        if (affected.Count == 0) return;

        var dialog = new GitStashDialog(title, prompt) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        string message = dialog.StashMessage;

        var paths = affected.Select(i => i.FullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        await RunGitOperationAsync(title, async repo =>
        {
            try
            {
                bool stashed = await repo.StashAsync(mode, message);
                ViewModel.SetStatus(stashed
                    ? "Stashed. The stash is listed under Stashes in the Source Control panel."
                    : "There was nothing to stash.");
            }
            finally
            {
                RefreshExplorerFolders(paths);
            }
        });
    }

    // Applies a stash's changes; pop also removes it. If they conflict, Git keeps the stash and
    // the conflicted files are listed under Merge Changes.
    private async Task ApplyStashAsync(GitStashItem? item, bool pop)
    {
        if (item == null) return;
        var stash = item.Stash;
        string title = pop ? "Pop Stash" : "Apply Stash";

        var paths = item.Files
            .Select(f => _gitRepository?.ToFullPath(f.File.Path))
            .OfType<string>()
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        await RunGitOperationAsync(title, async repo =>
        {
            try
            {
                if (pop) await repo.PopStashAsync(stash);
                else     await repo.ApplyStashAsync(stash);
                ViewModel.SetStatus(pop ? $"Applied and removed \"{stash.Message}\"." : $"Applied \"{stash.Message}\". The stash is kept.");
            }
            finally
            {
                RefreshExplorerFolders(paths);
            }
        });
    }

    private async Task DropStashAsync(GitStashItem? item)
    {
        if (item == null) return;
        var stash = item.Stash;
        if (MessageBox.Show(this, $"Delete the stash \"{stash.Message}\" ({stash.Reference})? Its changes can't be brought back.",
                "Drop Stash", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        await RunGitOperationAsync("Drop Stash", async repo =>
        {
            await repo.DropStashAsync(stash);
            ViewModel.SetStatus($"Dropped \"{stash.Message}\".");
        });
    }

    private async Task DropAllStashesAsync()
    {
        int count = StashGroup?.Count ?? 0;
        if (count == 0) return;
        string what = count == 1 ? "the stash" : $"all {count} stashes";
        if (MessageBox.Show(this, $"Delete {what}? Their changes can't be brought back.",
                "Drop All Stashes", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        await RunGitOperationAsync("Drop All Stashes", async repo =>
        {
            await repo.ClearStashesAsync();
            ViewModel.SetStatus(count == 1 ? "Dropped the stash." : $"Dropped {count} stashes.");
        });
    }

    #endregion

    #region Stash Diffs

    // What a stash changes in one file: the commit it was made on ↔ the stashed version.
    private async Task OpenStashFileDiffAsync(GitStashFileItem item)
    {
        if (_gitRepository is not { } repository) return;
        var stash = item.Owner.Stash;
        try
        {
            var (before, after) = await repository.GetStashFileVersionsAsync(stash, item.File);
            ShowGitCompareTab(item.FileName, repository.ToFullPath(item.File.Path), before, after,
                "Before Stash", stash.Reference, $"stash|{stash.CommitId}|{item.File.Path}");
        }
        catch (Exception ex) when (ex is GitCommandException or TimeoutException or IOException or Win32Exception)
        {
            ViewModel.SetStatus($"Couldn't show the stashed changes to {item.FileName}: {FirstLine(ex.Message)}", StatusType.Error);
        }
    }

    private async Task OpenStashDiffsAsync(GitStashItem? item)
    {
        const int ManyTabs = 10;
        if (item == null || item.Files.Count == 0) return;
        if (item.Files.Count > ManyTabs
            && MessageBox.Show(this, $"Open the changes to all {item.Files.Count} files? Each opens in its own tab.", "Open Changes",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        foreach (var file in item.Files.ToList())
            await OpenStashFileDiffAsync(file);
    }

    #endregion

    #region Stash Rows

    private static T? StashContextItemFrom<T>(object sender) where T : class =>
        sender is MenuItem { Parent: ContextMenu { PlacementTarget: FrameworkElement { DataContext: T item } } }
            ? item
            : (sender as FrameworkElement)?.DataContext as T;

    private async void GitStashFileRow_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 1 && (sender as FrameworkElement)?.DataContext is GitStashFileItem item)
            await OpenStashFileDiffAsync(item);
    }

    private async void GitStashFileOpenChanges_Click(object sender, RoutedEventArgs e)
    {
        if (StashContextItemFrom<GitStashFileItem>(sender) is { } item) await OpenStashFileDiffAsync(item);
    }

    // The stash row's context menu. Like the buttons, these wait for any running command.
    private async void GitStashApply_Click(object sender, RoutedEventArgs e)
    {
        if (StashContextItemFrom<GitStashItem>(sender) is { } item && !ViewModel.IsGitBusy) await ApplyStashAsync(item, pop: false);
    }

    private async void GitStashPop_Click(object sender, RoutedEventArgs e)
    {
        if (StashContextItemFrom<GitStashItem>(sender) is { } item && !ViewModel.IsGitBusy) await ApplyStashAsync(item, pop: true);
    }

    private async void GitStashDrop_Click(object sender, RoutedEventArgs e)
    {
        if (StashContextItemFrom<GitStashItem>(sender) is { } item && !ViewModel.IsGitBusy) await DropStashAsync(item);
    }

    private async void GitStashOpenChanges_Click(object sender, RoutedEventArgs e)
    {
        if (StashContextItemFrom<GitStashItem>(sender) is { } item) await OpenStashDiffsAsync(item);
    }

    #endregion
}
