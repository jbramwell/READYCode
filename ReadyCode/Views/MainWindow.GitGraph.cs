// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ReadyCode.Git;
using ReadyCode.Models;
using ReadyCode.ViewModels;

namespace ReadyCode.Views;

// The Graph section at the bottom of the Source Control panel: the commit history drawn as a
// graph, as in VS Code. Clicking a commit lists the files it changed; clicking a file opens its diff.
public partial class MainWindow
{
    #region Graph Types

    // Which commits the graph shows: VS Code's Auto (the current branch and its upstream), every
    // branch, or one chosen branch.
    private enum GitGraphScope { Auto, All, Branch }

    #endregion

    #region Graph Fields

    private const int GitGraphPageSize = 50;

    private readonly ObservableCollection<object> _gitGraphItems = [];
    private readonly List<GitCommit> _gitGraphCommits = [];
    private readonly HashSet<string> _gitGraphExpanded = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IReadOnlyList<GitCommitFile>> _gitGraphFiles = new(StringComparer.Ordinal);
    private HashSet<string> _gitGraphLocalBranches = new(StringComparer.Ordinal);
    private GitGraphScope _gitGraphScope = GitGraphScope.Auto;
    private string? _gitGraphBranch;
    private string? _gitGraphUpstream;
    private string? _gitGraphSignature;
    private bool _gitGraphHasMore;
    private bool _gitGraphCollapsed;
    private bool _gitGraphStale;
    private int _gitGraphVersion;

    // The share of the height (below the commit box) the Graph takes while expanded.
    private double _gitGraphHeightShare = 0.5;

    #endregion

    #region Graph Setup

    private void InitializeGitGraph()
    {
        GitGraphList.ItemsSource = _gitGraphItems;

        // As the Graph was left last time: its height, and whether it was collapsed.
        _gitGraphHeightShare = Math.Clamp(ViewModel.Settings.GitGraphHeightShare, 0.1, 0.9);
        SetGitGraphCollapsed(ViewModel.Settings.GitGraphCollapsed);
    }

    // When a repository opens: the scope chosen last time. A chosen branch belongs to one
    // repository, so another repository (or none) shows Auto.
    private void ApplySavedGitGraphScope(GitRepository? repository)
    {
        var settings = ViewModel.Settings;
        (_gitGraphScope, _gitGraphBranch) = settings.GitGraphScope switch
        {
            "All" => (GitGraphScope.All, null),
            "Branch" when repository != null && settings.GitGraphBranch.Length > 0
                && string.Equals(settings.GitGraphBranchRepository, repository.Root, StringComparison.OrdinalIgnoreCase)
                => (GitGraphScope.Branch, settings.GitGraphBranch),
            _ => (GitGraphScope.Auto, (string?)null),
        };
        UpdateGitGraphScopeText();
    }

    // Remembers the Graph's height for next time - called as the window closes.
    private void SaveGitGraphLayout()
    {
        if (!_gitGraphCollapsed) MeasureGitGraphHeightShare();
        ViewModel.Settings.GitGraphHeightShare = _gitGraphHeightShare;
        ViewModel.Settings.GitGraphCollapsed = _gitGraphCollapsed;
    }

    // Reads the share of the height the expanded Graph has, as the splitter left it. Only while
    // the panel is showing - a hidden one has no height to measure.
    private void MeasureGitGraphHeightShare()
    {
        double changes = GitChangesRowDefinition.ActualHeight, graph = GitGraphRowDefinition.ActualHeight;
        if (changes + graph > 0)
            _gitGraphHeightShare = Math.Clamp(graph / (changes + graph), 0.1, 0.9);
    }

    #endregion

    #region Graph Loading

    // Called with each status read: reloads the graph when HEAD, the branch or its upstream moved
    // (a commit, switch, pull, push or fetch), keeping as many commits as were shown.
    private void UpdateGitGraph(GitStatusSnapshot? snapshot)
    {
        if (snapshot == null || _gitRepository == null)
        {
            _gitGraphVersion++;
            _gitGraphSignature = null;
            _gitGraphUpstream = null;
            _gitGraphCommits.Clear();
            _gitGraphExpanded.Clear();
            _gitGraphFiles.Clear();
            _gitGraphItems.Clear();
            return;
        }

        var branch = snapshot.Branch;
        _gitGraphUpstream = branch.Upstream;
        string signature = $"{_gitGraphScope}|{_gitGraphBranch}|{branch.Head}|{branch.CommitId}|{branch.Upstream}|{branch.Ahead}|{branch.Behind}";
        if (signature == _gitGraphSignature) return;
        _gitGraphSignature = signature;
        ReloadGitGraph();
    }

    // Reads the graph again from the top - or, while the section is collapsed, as soon as it's opened.
    private async void ReloadGitGraph()
    {
        if (_gitGraphCollapsed)
        {
            _gitGraphStale = true;
            return;
        }
        _gitGraphStale = false;
        await LoadGitGraphAsync(reset: true);
    }

    private async Task LoadGitGraphAsync(bool reset)
    {
        if (_gitRepository is not { } repository) return;
        int version = ++_gitGraphVersion;
        int skip = reset ? 0 : _gitGraphCommits.Count;
        int count = reset ? Math.Max(GitGraphPageSize, _gitGraphCommits.Count) : GitGraphPageSize;
        var revisions = GitGraphRevisions();

        IReadOnlyList<GitCommit> page;
        IReadOnlyList<GitBranch>? branches = null;
        string? error = null;
        try
        {
            (page, branches) = await Task.Run(async () =>
            {
                var commits = await repository.GetLogAsync(revisions, skip, count);
                var list = reset ? await repository.GetBranchesAsync() : null;
                return (commits, list);
            });
        }
        catch (Exception ex) when (ex is GitCommandException or TimeoutException or IOException or Win32Exception or InvalidOperationException)
        {
            page = [];
            error = $"Couldn't read the history: {FirstLine(ex.Message)}";
        }
        if (version != _gitGraphVersion || repository != _gitRepository) return;

        // A branch chosen earlier (perhaps in another session) that's since been deleted or renamed.
        if (error != null && reset && _gitGraphScope == GitGraphScope.Branch)
        {
            ViewModel.SetStatus($"The Graph couldn't show \"{_gitGraphBranch}\", so it's showing the current branch instead. {error}", StatusType.Warning);
            SetGitGraphScope(GitGraphScope.Auto, null);
            return;
        }

        if (branches != null)
            _gitGraphLocalBranches = branches.Where(b => !b.IsRemote).Select(b => b.Name).ToHashSet(StringComparer.Ordinal);
        if (reset) _gitGraphCommits.Clear();
        _gitGraphCommits.AddRange(page);
        _gitGraphHasMore = error == null && page.Count == count;

        if (reset)
        {
            RebuildGitGraphItems(error);
        }
        else
        {
            // Earlier rows don't change when more are added below, so only the new ones are made.
            if (_gitGraphItems.LastOrDefault() is GitGraphMessageItem { IsLoadMore: true } more)
                _gitGraphItems.Remove(more);
            var rows = GitGraphLayout.Compute(_gitGraphCommits);
            var now = DateTimeOffset.Now;
            for (int i = skip; i < _gitGraphCommits.Count; i++)
                AddGitGraphCommit(new GitGraphCommitItem(_gitGraphCommits[i], rows[i], _gitGraphLocalBranches, now));
            AddGitGraphTail(error);
        }
    }

    // What git log lists for the chosen scope.
    private IReadOnlyList<string> GitGraphRevisions() => _gitGraphScope switch
    {
        GitGraphScope.All    => ["--branches", "--remotes", "--tags", "HEAD"],
        GitGraphScope.Branch => [_gitGraphBranch!],
        _                    => _gitGraphUpstream != null ? ["HEAD", _gitGraphUpstream] : ["HEAD"],
    };

    // Makes every row again, keeping the selected commit and the expanded ones.
    private void RebuildGitGraphItems(string? error)
    {
        string? selected = GitGraphList.SelectedItem switch
        {
            GitGraphCommitItem c => c.Commit.Id,
            GitGraphFileItem f   => f.Owner.Commit.Id,
            _                    => null,
        };

        var rows = GitGraphLayout.Compute(_gitGraphCommits);
        var now = DateTimeOffset.Now;
        _gitGraphItems.Clear();
        _gitGraphExpanded.IntersectWith(_gitGraphCommits.Select(c => c.Id));
        for (int i = 0; i < _gitGraphCommits.Count; i++)
            AddGitGraphCommit(new GitGraphCommitItem(_gitGraphCommits[i], rows[i], _gitGraphLocalBranches, now));
        AddGitGraphTail(error);

        if (selected != null && _gitGraphItems.OfType<GitGraphCommitItem>().FirstOrDefault(c => c.Commit.Id == selected) is { } item)
            GitGraphList.SelectedItem = item;
    }

    private void AddGitGraphCommit(GitGraphCommitItem item)
    {
        _gitGraphItems.Add(item);
        if (!_gitGraphExpanded.Contains(item.Commit.Id)) return;
        item.IsExpanded = true;
        foreach (var row in GitGraphFileRows(item))
            _gitGraphItems.Add(row);
    }

    // The rows after the last commit: Load More, or a message when there's nothing to show.
    private void AddGitGraphTail(string? error)
    {
        if (error != null)
            _gitGraphItems.Add(new GitGraphMessageItem(error, IsLoadMore: false));
        else if (_gitGraphHasMore)
            _gitGraphItems.Add(new GitGraphMessageItem("Load More Commits...", IsLoadMore: true));
        else if (_gitGraphCommits.Count == 0)
            _gitGraphItems.Add(new GitGraphMessageItem("No commits yet.", IsLoadMore: false));
    }

    #endregion

    #region Graph Commits

    // The rows listed under an expanded commit: its files, or a placeholder while they're read.
    private IEnumerable<object> GitGraphFileRows(GitGraphCommitItem item)
    {
        if (!_gitGraphFiles.TryGetValue(item.Commit.Id, out var files))
            return [new GitGraphMessageItem("Reading changed files...", IsLoadMore: false, item)];
        if (files.Count == 0)
            return [new GitGraphMessageItem("No files changed.", IsLoadMore: false, item)];
        return files.Select(f => new GitGraphFileItem(item, f));
    }

    private async Task ToggleGitGraphCommitAsync(GitGraphCommitItem item)
    {
        if (item.IsExpanded)
        {
            item.IsExpanded = false;
            _gitGraphExpanded.Remove(item.Commit.Id);
            RemoveGitGraphRowsUnder(item);
            return;
        }

        item.IsExpanded = true;
        _gitGraphExpanded.Add(item.Commit.Id);
        InsertGitGraphRowsUnder(item);
        if (_gitGraphFiles.ContainsKey(item.Commit.Id) || _gitRepository is not { } repository) return;

        IReadOnlyList<GitCommitFile> files;
        try
        {
            files = await Task.Run(() => repository.GetCommitFilesAsync(item.Commit));
        }
        catch (Exception ex) when (ex is GitCommandException or TimeoutException or IOException or Win32Exception or InvalidOperationException)
        {
            if (!item.IsExpanded) return;
            RemoveGitGraphRowsUnder(item);
            int at = _gitGraphItems.IndexOf(item);
            if (at >= 0) _gitGraphItems.Insert(at + 1, new GitGraphMessageItem($"Couldn't read the changed files: {FirstLine(ex.Message)}", false, item));
            return;
        }

        _gitGraphFiles[item.Commit.Id] = files;
        if (!item.IsExpanded || !_gitGraphItems.Contains(item)) return;
        RemoveGitGraphRowsUnder(item);
        InsertGitGraphRowsUnder(item);
    }

    private void InsertGitGraphRowsUnder(GitGraphCommitItem item)
    {
        int at = _gitGraphItems.IndexOf(item);
        if (at < 0) return;
        foreach (var row in GitGraphFileRows(item))
            _gitGraphItems.Insert(++at, row);
    }

    private void RemoveGitGraphRowsUnder(GitGraphCommitItem item)
    {
        int at = _gitGraphItems.IndexOf(item) + 1;
        if (at <= 0) return;
        while (at < _gitGraphItems.Count && _gitGraphItems[at] is GitGraphFileItem or GitGraphMessageItem { Owner: not null })
            _gitGraphItems.RemoveAt(at);
    }

    // What a commit changes in one file: the commit before it ↔ the commit.
    private async Task OpenGitGraphFileDiffAsync(GitGraphFileItem item)
    {
        if (_gitRepository is not { } repository) return;
        var commit = item.Owner.Commit;
        try
        {
            var (before, after) = await Task.Run(() => repository.GetCommitFileVersionsAsync(commit, item.File));
            string beforeLabel = commit.ParentIds.Count == 0 ? "(none)" : commit.ParentIds[0][..Math.Min(7, commit.ParentIds[0].Length)];
            ShowGitCompareTab(item.FileName, repository.ToFullPath(item.File.Path), before, after,
                beforeLabel, commit.ShortId, $"commit|{commit.Id}|{item.File.Path}");
        }
        catch (Exception ex) when (ex is GitCommandException or TimeoutException or IOException or Win32Exception or InvalidOperationException)
        {
            ViewModel.SetStatus($"Couldn't show the changes to {item.FileName}: {FirstLine(ex.Message)}", StatusType.Error);
        }
    }

    // Clicking (or Enter on) a row: a commit lists or hides its files, a file opens its diff.
    private async Task ActivateGitGraphItemAsync(object? item)
    {
        switch (item)
        {
            case GitGraphCommitItem commit:
                await ToggleGitGraphCommitAsync(commit);
                break;
            case GitGraphFileItem file:
                await OpenGitGraphFileDiffAsync(file);
                break;
            case GitGraphMessageItem { IsLoadMore: true }:
                await LoadGitGraphAsync(reset: false);
                break;
        }
    }

    #endregion

    #region Graph Scope

    private void UpdateGitGraphScopeText()
    {
        GitGraphScopeText.Text = _gitGraphScope switch
        {
            GitGraphScope.All    => "All",
            GitGraphScope.Branch => _gitGraphBranch ?? "Auto",
            _                    => "Auto",
        };
    }

    private void SetGitGraphScope(GitGraphScope scope, string? branch)
    {
        _gitGraphScope = scope;
        _gitGraphBranch = branch;
        _gitGraphExpanded.Clear();
        UpdateGitGraphScopeText();

        var settings = ViewModel.Settings;
        settings.GitGraphScope = scope.ToString();
        settings.GitGraphBranch = branch ?? string.Empty;
        settings.GitGraphBranchRepository = scope == GitGraphScope.Branch ? _gitRepository?.Root ?? string.Empty : string.Empty;
        settings.Save();

        _gitGraphSignature = null;
        RequestGitRefresh();
    }

    private void GitGraphScope_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = GitGraphScopeButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        MenuItem Item(string header, bool isChecked, Action click)
        {
            var item = new MenuItem { Header = header, IsCheckable = false, IsChecked = isChecked };
            item.Click += (_, _) => click();
            return item;
        }

        menu.Items.Add(Item("_Auto (Current Branch and Its Upstream)", _gitGraphScope == GitGraphScope.Auto, () => SetGitGraphScope(GitGraphScope.Auto, null)));
        menu.Items.Add(Item("A_ll Branches", _gitGraphScope == GitGraphScope.All, () => SetGitGraphScope(GitGraphScope.All, null)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item(_gitGraphScope == GitGraphScope.Branch ? $"_Branch: {_gitGraphBranch}..." : "Choose a _Branch...",
            _gitGraphScope == GitGraphScope.Branch, async () =>
            {
                var result = await PickBranchAsync(this, "Select the branch to show in the graph", offerCreate: false);
                if (result?.Branch is { } branch) SetGitGraphScope(GitGraphScope.Branch, branch.Name);
            }));
        menu.IsOpen = true;
    }

    #endregion

    #region Graph Section

    private void GitGraphHeader_Click(object sender, RoutedEventArgs e)
    {
        if (!_gitGraphCollapsed) MeasureGitGraphHeightShare();
        SetGitGraphCollapsed(!_gitGraphCollapsed);
        ViewModel.Settings.GitGraphCollapsed = _gitGraphCollapsed;
        ViewModel.Settings.Save();
        if (!_gitGraphCollapsed && _gitGraphStale) ReloadGitGraph();
    }

    // Collapsed, the Graph is just its heading at the bottom; expanded, it shares the height
    // with the changes above it as the splitter last left it.
    private void SetGitGraphCollapsed(bool collapsed)
    {
        _gitGraphCollapsed = collapsed;
        GitGraphChevron.Text = collapsed ? "" : "";   // chevron right / down
        GitGraphList.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
        GitGraphToolbar.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
        GitGraphSplitter.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;

        if (collapsed)
        {
            GitGraphRowDefinition.Height = GridLength.Auto;
            GitChangesRowDefinition.Height = new GridLength(1, GridUnitType.Star);
        }
        else
        {
            GitChangesRowDefinition.Height = new GridLength(1 - _gitGraphHeightShare, GridUnitType.Star);
            GitGraphRowDefinition.Height = new GridLength(_gitGraphHeightShare, GridUnitType.Star);
        }
    }

    private void GitGraphRefresh_Click(object sender, RoutedEventArgs e)
    {
        _gitGraphFiles.Clear();
        _gitGraphSignature = null;
        RequestGitRefresh();
    }

    private void GitGraphGoToCurrent_Click(object sender, RoutedEventArgs e)
    {
        var head = _gitGraphItems.OfType<GitGraphCommitItem>().FirstOrDefault(c => c.IsHead);
        if (head == null)
        {
            ViewModel.SetStatus("The current commit isn't among the commits the graph shows.", StatusType.Warning);
            return;
        }
        GitGraphList.SelectedItem = head;
        GitGraphList.ScrollIntoView(head);
        GitGraphList.Focus();
    }

    // A click on a row, not on the scroll bar.
    private async void GitGraphList_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source) return;
        for (var d = source; d != null && d != GitGraphList; d = VisualTreeHelper.GetParent(d))
        {
            if (d is ListBoxItem container)
            {
                await ActivateGitGraphItemAsync(container.DataContext);
                return;
            }
            if (d is System.Windows.Controls.Primitives.ScrollBar) return;
        }
    }

    private async void GitGraphList_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var item = GitGraphList.SelectedItem;
        switch (e.Key)
        {
            case Key.Enter:
            case Key.Space:
                e.Handled = true;
                await ActivateGitGraphItemAsync(item);
                break;
            case Key.Right when item is GitGraphCommitItem { IsExpanded: false } commit:
                e.Handled = true;
                await ToggleGitGraphCommitAsync(commit);
                break;
            case Key.Left when item is GitGraphCommitItem { IsExpanded: true } commit:
                e.Handled = true;
                await ToggleGitGraphCommitAsync(commit);
                break;
            case Key.Left when item is GitGraphFileItem file:
                e.Handled = true;
                GitGraphList.SelectedItem = file.Owner;
                (GitGraphList.ItemContainerGenerator.ContainerFromItem(file.Owner) as ListBoxItem)?.Focus();
                break;
        }
    }

    #endregion

    #region Graph Context Menus

    // The menu's DataContext is the row it was opened on.
    private static T? GitGraphRowOf<T>(object sender) where T : class => (sender as FrameworkElement)?.DataContext as T;

    private void GitGraphCopyId_Click(object sender, RoutedEventArgs e)
    {
        if (GitGraphRowOf<GitGraphCommitItem>(sender) is { } item) SetGitGraphClipboard(item.Commit.Id);
    }

    private async void GitGraphCopyMessage_Click(object sender, RoutedEventArgs e)
    {
        if (GitGraphRowOf<GitGraphCommitItem>(sender) is not { } item || _gitRepository is not { } repository) return;
        string message = item.Commit.Subject;
        try
        {
            message = await Task.Run(() => repository.GetCommitMessageAsync(item.Commit.Id));
        }
        catch (Exception ex) when (ex is GitCommandException or TimeoutException or IOException or Win32Exception or InvalidOperationException)
        {
            // The subject alone is better than nothing.
        }
        SetGitGraphClipboard(message);
    }

    private async void GitGraphCreateBranch_Click(object sender, RoutedEventArgs e)
    {
        if (GitGraphRowOf<GitGraphCommitItem>(sender) is { } item)
            await NewBranchAsync(this, item.Commit.ShortId, string.Empty);
    }

    private async void GitGraphOpenFileChanges_Click(object sender, RoutedEventArgs e)
    {
        if (GitGraphRowOf<GitGraphFileItem>(sender) is { } item)
            await OpenGitGraphFileDiffAsync(item);
    }

    private void SetGitGraphClipboard(string text)
    {
        try
        {
            Clipboard.SetText(text);
        }
        catch (ExternalException)
        {
            ViewModel.SetStatus("Couldn't copy: the clipboard is in use by another program.", StatusType.Warning);
        }
    }

    #endregion
}
