// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.VisualBasic.FileIO;
using ReadyCode.Diff;
using ReadyCode.Git;
using ReadyCode.IO;
using ReadyCode.Logging;
using ReadyCode.Models;
using ReadyCode.Tokenizer;
using ReadyCode.ViewModels;

namespace ReadyCode.Views;

// Source Control: the panel, the branch in the status bar, the Git menu and the Explorer's change
// markers. All Git work goes through ReadyCode.Git; this file only connects it to the window.
public partial class MainWindow
{
    #region Source Control Fields

    // Rows shown per section - beyond this a huge change set (a mis-set .gitignore) would make the
    // panel unusable, as in VS Code.
    private const int MaxGitRowsPerGroup = 5000;

    private GitRunner? _gitRunner;
    private GitRepository? _gitRepository;
    private GitStatusMonitor? _gitMonitor;
    private CancellationTokenSource? _gitDiscoverCts;

    // Cancels the fetch, pull or push that's running, if any (see RunGitOperationAsync).
    private CancellationTokenSource? _gitOperationCts;

    // Set when the open folder is in a repository Git won't open because another Windows account
    // owns it: the folder to trust, in the form Git reported it.
    private string? _gitUnsafeRepositoryPath;
    private bool _gitRefreshRunning;
    private bool _gitRefreshPending;

    // Bumped whenever the open repository changes, so a status result for the old one that
    // arrives late is dropped rather than shown.
    private int _gitRepositoryGeneration;

    // The current branch from the last status read, or null (detached HEAD, or no status yet).
    private string? _gitBranchHead;

    // The branch (with its upstream and ahead/behind counts) from the last status read, or null.
    private GitBranchInfo? _gitBranch;

    #endregion

    #region Source Control Commands

    /// <summary>Gets the command that shows the Source Control panel (Ctrl+Shift+G).</summary>
    public ICommand GitOpenSourceControlCommand { get; private set; } = null!;

    /// <summary>Gets the command that commits what's staged (or offers to stage everything first).</summary>
    public ICommand GitCommitCommand { get; private set; } = null!;

    /// <summary>Gets the command that re-reads the repository's status.</summary>
    public ICommand GitRefreshCommand { get; private set; } = null!;

    /// <summary>Gets the command that creates a repository in the open folder.</summary>
    public ICommand GitInitCommand { get; private set; } = null!;

    /// <summary>Gets the command that stages every file in a section (the section is the parameter).</summary>
    public ICommand GitStageAllCommand { get; private set; } = null!;

    /// <summary>Gets the command that unstages every staged file.</summary>
    public ICommand GitUnstageAllCommand { get; private set; } = null!;

    /// <summary>Gets the command that discards every unstaged change.</summary>
    public ICommand GitDiscardAllCommand { get; private set; } = null!;

    /// <summary>Gets the command that amends the last commit with what's staged (and the message, if one is typed).</summary>
    public ICommand GitCommitAmendCommand { get; private set; } = null!;

    /// <summary>Gets the command that commits, then pushes.</summary>
    public ICommand GitCommitAndPushCommand { get; private set; } = null!;

    /// <summary>Gets the command that commits, then pulls and pushes.</summary>
    public ICommand GitCommitAndSyncCommand { get; private set; } = null!;

    /// <summary>Gets the command that commits, pushes, then opens GitHub's new pull request page.</summary>
    public ICommand GitCommitAndCreatePullRequestCommand { get; private set; } = null!;

    /// <summary>Gets the command that downloads new commits from the remotes.</summary>
    public ICommand GitFetchCommand { get; private set; } = null!;

    /// <summary>Gets the command that brings the current branch up to date with its upstream branch.</summary>
    public ICommand GitPullCommand { get; private set; } = null!;

    /// <summary>Gets the command that uploads the current branch's commits, publishing the branch if needed.</summary>
    public ICommand GitPushCommand { get; private set; } = null!;

    /// <summary>Gets the command that pulls, then pushes.</summary>
    public ICommand GitSyncCommand { get; private set; } = null!;

    /// <summary>Gets the command that stops the fetch, pull or push that's running.</summary>
    public ICommand GitCancelCommand { get; private set; } = null!;

    /// <summary>Gets the command that opens the diff of every file in a section (the command parameter).</summary>
    public ICommand GitOpenAllChangesCommand { get; private set; } = null!;

    /// <summary>Gets the command that opens the repository's folder in File Explorer.</summary>
    public ICommand GitOpenInFileExplorerCommand { get; private set; } = null!;

    /// <summary>Gets the command that opens a terminal in the repository's folder.</summary>
    public ICommand GitOpenInTerminalCommand { get; private set; } = null!;

    /// <summary>Gets the command that opens Preferences at the Source Control page.</summary>
    public ICommand GitSettingsCommand { get; private set; } = null!;

    #endregion

    #region Source Control

    // Called once from the constructor, after the open folder has been restored.
    private void InitializeSourceControl()
    {
        bool HasRepository() => _gitRepository != null;
        bool CanRunOnRepository() => _gitRepository != null && !ViewModel.IsGitBusy;

        GitOpenSourceControlCommand  = new RelayCommand(_ => OpenSourceControl());
        GitCommitCommand             = new RelayCommand(async _ => await CommitAsync(), _ => CanRunOnRepository());
        GitCommitAmendCommand        = new RelayCommand(async _ => await CommitAsync(amend: true), _ => CanRunOnRepository());
        GitCommitAndPushCommand      = new RelayCommand(async _ => await CommitAsync(followUp: GitCommitFollowUp.Push), _ => CanRunOnRepository());
        GitCommitAndSyncCommand      = new RelayCommand(async _ => await CommitAsync(followUp: GitCommitFollowUp.Sync), _ => CanRunOnRepository());
        GitCommitAndCreatePullRequestCommand = new RelayCommand(async _ => await CommitAsync(followUp: GitCommitFollowUp.CreatePullRequest), _ => CanRunOnRepository());
        GitCancelCommand             = new RelayCommand(_ => _gitOperationCts?.Cancel(), _ => ViewModel.CanCancelGitOperation);
        GitFetchCommand              = new RelayCommand(async _ => await FetchAsync(), _ => CanRunOnRepository());
        GitPullCommand               = new RelayCommand(async _ => await PullAsync(), _ => CanRunOnRepository());
        GitPushCommand               = new RelayCommand(async _ => await PushAsync(), _ => CanRunOnRepository());
        GitSyncCommand               = new RelayCommand(async _ => await SyncOrPublishAsync(), _ => CanRunOnRepository());
        GitRefreshCommand            = new RelayCommand(_ => RequestGitRefresh(), _ => HasRepository());
        GitInitCommand               = new RelayCommand(async _ => await InitRepositoryAsync(),
            _ => _gitRunner != null && ViewModel.Project.IsOpen && _gitRepository == null && _gitUnsafeRepositoryPath == null && !ViewModel.IsGitBusy);
        GitStageAllCommand           = new RelayCommand(async p => await StageAsync(ItemsOf(p, GitChangeGroupKind.Changes)), _ => CanRunOnRepository());
        GitUnstageAllCommand         = new RelayCommand(async _ => await UnstageAsync(ItemsOf(null, GitChangeGroupKind.Staged)), _ => CanRunOnRepository());
        GitDiscardAllCommand         = new RelayCommand(async _ => await DiscardAsync(ItemsOf(null, GitChangeGroupKind.Changes)), _ => CanRunOnRepository());
        GitOpenAllChangesCommand     = new RelayCommand(async p => await OpenAllGitDiffsAsync(ItemsOf(p, GitChangeGroupKind.Changes)), _ => HasRepository());
        GitOpenInFileExplorerCommand = new RelayCommand(_ => OpenGitFolderInFileExplorer(), _ => ViewModel.Project.IsOpen);
        GitOpenInTerminalCommand     = new RelayCommand(_ => OpenGitFolderInTerminal(), _ => ViewModel.Project.IsOpen);
        GitSettingsCommand           = new RelayCommand(_ => OpenSettingsDialog("git"));

        InitializeStashCommands();
        InitializeBranchCommands();
        InitializeCloneCommand();
        InitializeGitGraph();
        InitializeGitHubCommands();
        InitializeRemoteCommands();
        InitializePublishCommand();
        InitializeGitGutter();
        InitializeAutoFetch();

        _gitMonitor = new GitStatusMonitor(TimeSpan.FromMilliseconds(300));
        _gitMonitor.RefreshRequested += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            RequestGitRefresh();
            // A running command's half-finished changes aren't worth asking about; it checks itself when done.
            if (!ViewModel.IsGitBusy) CheckOpenTabsForExternalChanges();
        });

        // Changes made in another program while READYCode was in the background.
        Activated += (_, _) => RequestGitRefresh();
        Closed += (_, _) =>
        {
            _gitDiscoverCts?.Cancel();
            _gitMonitor.Dispose();
        };

        ViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.IsGitBusy))
                CommandManager.InvalidateRequerySuggested();
        };

        ReloadSourceControlSettings();
    }

    // Finds git.exe again (Preferences may have changed its path or turned Git off) and reopens
    // the repository for the open folder.
    private void ReloadSourceControlSettings()
    {
        var settings = ViewModel.Settings;
        string? gitExe = settings.GitEnabled ? GitLocator.Find(settings.GitExecutablePath) : null;
        _gitRunner = gitExe != null ? new GitRunner(gitExe) : null;
        ViewModel.IsGitAvailable = _gitRunner != null;

        if (FileTreeItem.HideGitFolders != settings.GitHideGitFolder)
        {
            FileTreeItem.HideGitFolders = settings.GitHideGitFolder;
            if (ViewModel.Project.IsOpen) ViewModel.RefreshRootItems();
        }
        OnProjectFolderChangedForGit();
    }

    // Called whenever a folder is opened or closed: finds the repository the folder is in, if any.
    private async void OnProjectFolderChangedForGit()
    {
        _gitDiscoverCts?.Cancel();
        var cts = _gitDiscoverCts = new CancellationTokenSource();
        int generation = ++_gitRepositoryGeneration;

        _gitUnsafeRepositoryPath = null;
        SetGitRepository(null);
        if (_gitRunner == null || !ViewModel.Project.IsOpen) return;

        GitRepository? repository = null;
        try
        {
            var runner = _gitRunner;
            string folder = ViewModel.Project.RootPath;
            repository = await Task.Run(() => GitRepository.DiscoverAsync(runner, folder, cts.Token));
        }
        catch (OperationCanceledException) { return; }
        catch (GitUnsafeRepositoryException ex)
        {
            if (generation != _gitRepositoryGeneration) return;
            _gitUnsafeRepositoryPath = ex.RepositoryPath;
            UpdateGitPanelState();
            CommandManager.InvalidateRequerySuggested();
            return;
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or TimeoutException or InvalidOperationException)
        {
            ErrorLog.Write(ex, "Source Control: finding the repository");
        }

        if (generation != _gitRepositoryGeneration) return;
        SetGitRepository(repository);
    }

    private void SetGitRepository(GitRepository? repository)
    {
        _gitRepository = repository;
        _gitStashFiles.Clear();
        ApplySavedGitGraphScope(repository);
        ViewModel.IsGitRepository = repository != null;
        _gitMonitor?.Watch(repository?.Root, repository?.GitDirectory);

        ApplyGitSnapshot(null);
        UpdateGitPanelState();
        CommandManager.InvalidateRequerySuggested();

        if (repository != null) RequestGitRefresh();
        RestartAutoFetch();
    }

    // Shows the right thing in the Source Control panel for the current state: the change list,
    // or an explanation plus the button that gets past it.
    private void UpdateGitPanelState()
    {
        var settings = ViewModel.Settings;
        string message;
        if (!settings.GitEnabled)
            message = "Source control is turned off. Turn it on in Preferences › Source Control.";
        else if (_gitRunner == null)
            message = string.IsNullOrWhiteSpace(settings.GitExecutablePath)
                ? "READYCode uses Git for Windows for source control, and it isn't installed. Install it, then restart READYCode."
                : $"Git wasn't found at \"{settings.GitExecutablePath}\". Check the path in Preferences › Source Control.";
        else if (!ViewModel.Project.IsOpen)
            message = "Open a folder to use source control.";
        else if (_gitUnsafeRepositoryPath != null)
            message = $"Git won't open the repository in \"{_gitUnsafeRepositoryPath}\" because the folder belongs to a different Windows account. "
                    + "Trust the folder only if you know where its contents came from: Git can run programs named in a repository's settings.";
        else if (_gitRepository == null)
            message = "The folder currently open doesn't have a Git repository.";
        else
            message = string.Empty;

        ViewModel.GitPanelMessage = message;

        bool showList = message.Length == 0;
        GitChangesArea.Visibility       = showList ? Visibility.Visible : Visibility.Collapsed;
        GitMessageArea.Visibility       = showList ? Visibility.Collapsed : Visibility.Visible;
        GitInstallButton.Visibility     = settings.GitEnabled && _gitRunner == null ? Visibility.Visible : Visibility.Collapsed;
        GitOpenSettingsButton.Visibility = !settings.GitEnabled || _gitRunner == null ? Visibility.Visible : Visibility.Collapsed;
        GitOpenFolderButton.Visibility  = _gitRunner != null && !ViewModel.Project.IsOpen ? Visibility.Visible : Visibility.Collapsed;
        GitCloneButton.Visibility       = _gitRunner != null && settings.GitEnabled && _gitUnsafeRepositoryPath == null && _gitRepository == null ? Visibility.Visible : Visibility.Collapsed;
        GitInitButton.Visibility        = _gitRunner != null && ViewModel.Project.IsOpen && _gitRepository == null && _gitUnsafeRepositoryPath == null ? Visibility.Visible : Visibility.Collapsed;
        GitTrustFolderButton.Visibility = _gitRunner != null && _gitUnsafeRepositoryPath != null ? Visibility.Visible : Visibility.Collapsed;
    }

    // Re-reads the status. Calls that arrive while one is running are folded into a single
    // follow-up, so a burst of saves or file-watcher events costs at most two "git status" runs.
    private async void RequestGitRefresh()
    {
        if (_gitRepository == null) return;
        if (_gitRefreshRunning) { _gitRefreshPending = true; return; }

        _gitRefreshRunning = true;
        try
        {
            do
            {
                _gitRefreshPending = false;
                var repository = _gitRepository;
                int generation = _gitRepositoryGeneration;
                if (repository == null) break;

                GitStatusSnapshot snapshot;
                IReadOnlyList<GitStashItemData>? stashes;
                try
                {
                    (snapshot, stashes) = await Task.Run(async () =>
                        (await repository.GetStatusAsync(), await LoadStashesAsync(repository)));
                }
                catch (Exception ex) when (ex is GitCommandException or TimeoutException or IOException or Win32Exception or InvalidOperationException)
                {
                    // The repository may have been deleted or moved, or be mid-operation in
                    // another tool. Say so once, quietly, rather than interrupting.
                    if (generation == _gitRepositoryGeneration)
                        ViewModel.SetStatus($"Couldn't read the Git status: {FirstLine(ex.Message)}", StatusType.Warning);
                    continue;
                }

                if (generation == _gitRepositoryGeneration)
                {
                    ApplyGitSnapshot(snapshot);
                    if (stashes != null) ApplyGitStashes(stashes);
                }
            }
            while (_gitRefreshPending);
        }
        finally
        {
            _gitRefreshRunning = false;
        }
    }

    private void ApplyGitSnapshot(GitStatusSnapshot? snapshot)
    {
        var repository = _gitRepository;
        if (snapshot == null || repository == null)
        {
            ViewModel.GitChangeGroups.Clear();
            _gitBranchHead = null;
            _gitBranch = null;
            _gitMergeInProgress = false;
            ViewModel.GitBranchText = string.Empty;
            ViewModel.GitSyncText   = string.Empty;
            GitStatusSyncButton.Visibility = Visibility.Collapsed;
            ViewModel.GitChangeCount = 0;
            ApplyExplorerGitDecorations(GitDecorationMap.Empty);
            UpdateCommitPlaceholder(null);
            UpdateSyncButton(null);
            RefreshGitGutterBase();
            UpdateGitGraph(null);
            UpdateGitHubRemote(null);
            return;
        }

        var merge   = new List<GitChangeItem>();
        var staged  = new List<GitChangeItem>();
        var changes = new List<GitChangeItem>();
        foreach (var change in snapshot.Changes)
        {
            if (change.IsIgnored) continue;
            string fullPath = repository.ToFullPath(change.Path);
            if (change.IsConflicted) { merge.Add(new GitChangeItem(change, GitChangeGroupKind.Merge, fullPath)); continue; }
            if (change.HasStagedChanges)   staged.Add(new GitChangeItem(change, GitChangeGroupKind.Staged, fullPath));
            if (change.HasUnstagedChanges) changes.Add(new GitChangeItem(change, GitChangeGroupKind.Changes, fullPath));
        }

        bool truncated = false;
        UpdateGitGroup(GitChangeGroupKind.Merge, merge, ref truncated);
        UpdateGitGroup(GitChangeGroupKind.Staged, staged, ref truncated);
        UpdateGitGroup(GitChangeGroupKind.Changes, changes, ref truncated);
        if (truncated)
            ViewModel.SetStatus($"Too many changes to list - only the first {MaxGitRowsPerGroup:N0} in each section are shown. Is a .gitignore missing?", StatusType.Warning);

        int changedFiles = snapshot.Changes.Count(c => !c.IsIgnored);
        ViewModel.GitChangeCount = changedFiles;
        _gitBranchHead = snapshot.Branch.Head;
        _gitBranch = snapshot.Branch;
        UpdateMergeState(repository);
        ViewModel.GitBranchText  = snapshot.Branch.DisplayName + (changedFiles > 0 ? "*" : string.Empty);
        ViewModel.GitSyncText    = snapshot.Branch.Upstream != null && (snapshot.Branch.Ahead > 0 || snapshot.Branch.Behind > 0)
            ? $"{snapshot.Branch.Behind}↓ {snapshot.Branch.Ahead}↑"
            : string.Empty;
        UpdateStatusBarSyncButton(repository, snapshot.Branch);

        ApplyExplorerGitDecorations(ViewModel.Settings.GitShowExplorerDecorations
            ? GitDecorationMap.Build(repository.Root, snapshot.Changes)
            : GitDecorationMap.Empty);
        UpdateCommitPlaceholder(snapshot.Branch);
        UpdateSyncButton(changedFiles == 0 ? snapshot.Branch : null);
        // Staging or committing changes Git's version of the open file.
        RefreshGitGutterBase();
        UpdateGitGraph(snapshot);
        UpdateGitHubRemote(snapshot);
        CommandManager.InvalidateRequerySuggested();
    }

    // Keeps the sections in Merge / Staged / Changes order, shows only non-empty ones, and
    // updates each in place so the list doesn't jump or lose its scroll position.
    private void UpdateGitGroup(GitChangeGroupKind kind, List<GitChangeItem> items, ref bool truncated)
    {
        var groups = ViewModel.GitChangeGroups;
        var group = groups.OfType<GitChangeGroup>().FirstOrDefault(g => g.Kind == kind);

        if (items.Count == 0)
        {
            if (group != null) groups.Remove(group);
            return;
        }

        if (group == null)
        {
            group = new GitChangeGroup(kind);
            int index = groups.OfType<GitChangeGroup>().Count(g => g.Kind < kind);
            groups.Insert(index, group);
        }

        items.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.RelativePath, b.RelativePath));
        if (items.Count > MaxGitRowsPerGroup)
        {
            items.RemoveRange(MaxGitRowsPerGroup, items.Count - MaxGitRowsPerGroup);
            truncated = true;
        }

        ObservableCollectionDiffUtil.Apply(group.Items, items, i => i.Key);
    }

    private void ApplyExplorerGitDecorations(GitDecorationMap map)
    {
        FileTreeItem.GitDecorations = map;
        foreach (var item in ViewModel.FolderItems)
            item.RefreshGitStatus();
    }

    // With nothing to commit, the Commit button becomes Sync Changes when there are commits to
    // pull or push, or Publish Branch when the branch isn't on a remote yet - as in VS Code.
    // Pass null to show the Commit button.
    private void UpdateSyncButton(GitBranchInfo? cleanBranch)
    {
        bool showPublish = cleanBranch is { Upstream: null, IsDetached: false, IsUnborn: false };
        bool showSync = cleanBranch is { Upstream: not null } b && (b.Ahead > 0 || b.Behind > 0);
        if (showPublish)
        {
            GitSyncButtonText.Text = "Publish Branch";
            GitSyncButtonIcon.Data = (Geometry)FindResource("GitPublishGeometry");
            GitSyncButton.ToolTip = $"Push \"{cleanBranch!.Head}\" to a remote and track it there";
            AutomationProperties.SetName(GitSyncButton, "Publish Branch");
        }
        else if (showSync)
        {
            var branch = cleanBranch!;
            GitSyncButtonText.Text = "Sync Changes"
                + (branch.Behind > 0 ? $" {branch.Behind}↓" : string.Empty)
                + (branch.Ahead > 0 ? $" {branch.Ahead}↑" : string.Empty);
            GitSyncButtonIcon.Data = (Geometry)FindResource("GitSyncGeometry");
            GitSyncButton.ToolTip = "Pull, then push";
            AutomationProperties.SetName(GitSyncButton, "Sync Changes");
        }

        bool show = showPublish || showSync;
        GitSyncButton.Visibility  = show ? Visibility.Visible : Visibility.Collapsed;
        GitCommitSplit.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
    }

    // The status bar's sync button: shown when there's a branch to sync, with a tooltip naming
    // the repository, as VS Code's does ("ReadyCode (Git) - Synchronize Changes").
    private void UpdateStatusBarSyncButton(GitRepository repository, GitBranchInfo branch)
    {
        bool canSync = !branch.IsDetached && !branch.IsUnborn;
        GitStatusSyncButton.Visibility = canSync ? Visibility.Visible : Visibility.Collapsed;
        if (!canSync) return;

        string name = Path.GetFileName(repository.Root.TrimEnd(Path.DirectorySeparatorChar));
        bool publish = branch.Upstream == null;
        GitStatusSyncButton.ToolTip = publish ? $"{name} (Git) - Publish Branch" : $"{name} (Git) - Synchronize Changes";
        AutomationProperties.SetName(GitStatusSyncButton, publish ? "Publish Branch" : "Synchronize Changes");
        GitStatusSyncIcon.Data = (Geometry)FindResource(publish ? "GitPublishGeometry" : "GitSyncGeometry");
    }

    // Not bound to GitSyncCommand: a disabled button is dimmed, and this one has to stay bright
    // while it spins. A click while a command is running is ignored by RunGitOperationAsync.
    private async void GitStatusSync_Click(object sender, RoutedEventArgs e) => await SyncOrPublishAsync();

    private void UpdateCommitPlaceholder(GitBranchInfo? branch)
    {
        GitCommitPlaceholder.Text = branch?.Head is { } head
            ? $"Message (Ctrl+Enter to commit on '{head}')"
            : "Message (Ctrl+Enter to commit)";
    }

    // Shows the Source Control panel and puts the cursor in the commit message box.
    private void OpenSourceControl()
    {
        if (SourceControlToggle.IsChecked != true)
        {
            SourceControlToggle.IsChecked = true;
            SourceControlToggle_Click(this, new RoutedEventArgs());
        }

        RequestGitRefresh();
        if (GitChangesArea.Visibility == Visibility.Visible)
            Dispatcher.BeginInvoke(() => GitCommitMessageBox.Focus(), System.Windows.Threading.DispatcherPriority.Input);
    }

    private void SourceControlToggle_Click(object sender, RoutedEventArgs e)
    {
        ActivateLeftPanel(SourceControlToggle, SourceControlPanel, "SourceControl");
        if (SourceControlToggle.IsChecked == true) RequestGitRefresh();
    }

    // As in VS Code, the branch name opens the branch picker; the panel has its own button.
    private async void GitBranchStatus_Click(object sender, RoutedEventArgs e) => await SwitchBranchWithPickerAsync();

    private void GitOpenFolder_Click(object sender, RoutedEventArgs e) => OpenFolderDialog();

    private void GitInstall_Click(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo("https://git-scm.com/download/win") { UseShellExecute = true });

    // Ctrl+Enter commits from the message box; plain Enter still starts a new line.
    private void GitCommitMessageBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            if (GitCommitCommand.CanExecute(null)) GitCommitCommand.Execute(null);
        }
    }

    #endregion

    #region Source Control Operations

    // Runs a Git operation with the panel's buttons disabled, reports a failure in a message box,
    // and refreshes the view afterwards whatever happened.
    private Task RunGitOperationAsync(string description, Func<GitRepository, Task> operation) =>
        RunGitOperationAsync(description, (repository, _) => operation(repository), cancellable: false);

    // Runs a Git operation with the panel marked busy, reporting failures. A cancellable one (it
    // talks to a server) shows Cancel in the status bar, which cancels the token it's given.
    private async Task RunGitOperationAsync(string description, Func<GitRepository, CancellationToken, Task> operation, bool cancellable)
    {
        var repository = _gitRepository;
        if (repository == null || ViewModel.IsGitBusy) return;

        using var cts = new CancellationTokenSource();
        _gitOperationCts = cancellable ? cts : null;
        ViewModel.CanCancelGitOperation = cancellable;
        ViewModel.IsGitBusy = true;
        try
        {
            await StopAutoFetchAsync();
            await operation(repository, cts.Token);
            // Fetch, pull, push and sync all bring the remote branches up to date.
            if (cancellable) ResetAutoFetchClock();
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            ViewModel.SetStatus($"{description} cancelled.", StatusType.Warning);
        }
        catch (GitCommandException ex)
        {
            ViewModel.SetStatus($"{description} didn't complete.", StatusType.Warning);
            MessageBox.Show(this, ex.Message, $"Git - {description}", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or Win32Exception or UnauthorizedAccessException or InvalidOperationException)
        {
            ViewModel.SetStatus($"{description} didn't complete.", StatusType.Warning);
            ErrorLog.Write(ex, $"Source Control: {description}");
            MessageBox.Show(this, $"Couldn't {description.ToLowerInvariant()}: {ex.Message}", "Git",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _gitOperationCts = null;
            ViewModel.CanCancelGitOperation = false;
            ViewModel.IsGitBusy = false;
            RequestGitRefresh();
            CheckOpenTabsForExternalChanges();
        }
    }

    private Task StageAsync(IReadOnlyList<GitChangeItem> items)
    {
        if (items.Count == 0) return Task.CompletedTask;
        return RunGitOperationAsync("Stage", repo => repo.StageAsync(items.Select(i => i.RelativePath)));
    }

    private Task UnstageAsync(IReadOnlyList<GitChangeItem> items)
    {
        if (items.Count == 0) return Task.CompletedTask;

        // A staged rename is two index entries - the new path and the removed old one - and both
        // have to be put back.
        var paths = items.SelectMany(i => i.Change.OriginalPath is { } original
            ? new[] { i.RelativePath, original }
            : [i.RelativePath]);

        return RunGitOperationAsync("Unstage", async repo =>
        {
            bool isUnborn = (await repo.GetStatusAsync()).Branch.IsUnborn;
            await repo.UnstageAsync(paths, isUnborn);
        });
    }

    private async Task DiscardAsync(IReadOnlyList<GitChangeItem> items)
    {
        if (items.Count == 0 || _gitRepository == null) return;

        var untracked = items.Where(i => i.Change.IsUntracked).ToList();
        var tracked   = items.Where(i => !i.Change.IsUntracked).ToList();
        var paths     = items.Select(i => i.FullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool hasUnsavedTabs = ViewModel.OpenTabs.Any(t => t.IsModified && t.FilePath != null && paths.Contains(t.FilePath));

        if (ViewModel.Settings.GitConfirmDiscard || hasUnsavedTabs)
        {
            var message = new StringBuilder();
            message.Append(items.Count == 1
                ? $"Are you sure you want to discard the changes in \"{items[0].FileName}\"?"
                : $"Are you sure you want to discard the changes in {items.Count} files?");
            if (untracked.Count > 0)
                message.Append(untracked.Count == 1 && items.Count == 1
                    ? "\n\nThis file is new, so it will be moved to the Recycle Bin."
                    : $"\n\n{untracked.Count} new file(s) will be moved to the Recycle Bin.");
            message.Append("\n\nChanges to files Git already tracks can't be recovered.");
            if (hasUnsavedTabs)
                message.Append("\n\nUnsaved edits to these files in the editor will be lost too.");

            if (MessageBox.Show(this, message.ToString(), "Discard Changes", MessageBoxButton.YesNo,
                    MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                return;
        }

        await RunGitOperationAsync("Discard Changes", async repo =>
        {
            try
            {
                if (tracked.Count > 0)
                    await repo.DiscardAsync(tracked.Select(i => i.RelativePath));

                foreach (var item in untracked)
                {
                    if (File.Exists(item.FullPath))
                        FileSystem.DeleteFile(item.FullPath, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
                }
            }
            finally
            {
                // Whatever got as far as changing on disk, show it.
                ReloadTabsAfterWorkTreeChange(paths);
                RefreshExplorerFolders(paths);
            }
        });
    }

    // Opens a diff tab for every file in a section, checking first when that's a lot of tabs.
    private async Task OpenAllGitDiffsAsync(IReadOnlyList<GitChangeItem> items)
    {
        const int ManyTabs = 10;
        if (items.Count == 0) return;
        if (items.Count > ManyTabs
            && MessageBox.Show(this, $"Open the changes to all {items.Count} files? Each opens in its own tab.", "Open Changes",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        foreach (var item in items)
            await OpenGitDiffAsync(item);
    }

    // What to do after a commit from the Commit button's menu.
    private enum GitCommitFollowUp
    {
        None,
        Push,
        Sync,
        CreatePullRequest,
    }

    private async Task CommitAsync(bool amend = false, GitCommitFollowUp followUp = GitCommitFollowUp.None)
    {
        // Amending with no message keeps the last commit's message.
        string message = GitCommitMessageBox.Text.Trim();
        if (message.Length == 0 && !amend)
        {
            ViewModel.SetStatus("Type a commit message first.", StatusType.Warning);
            GitCommitMessageBox.Focus();
            return;
        }

        var repository = _gitRepository;
        if (repository == null) return;

        // Check a pull request can be opened before committing, so a commit meant for one isn't
        // pushed straight to the default branch.
        string? pullRequestUrl = null;
        if (followUp == GitCommitFollowUp.CreatePullRequest
            && (pullRequestUrl = await PreparePullRequestAsync(repository)) == null)
            return;

        if (ViewModel.Settings.GitSaveBeforeCommit && !SaveUnsavedTabsInRepository(repository))
            return;

        bool committed = false;
        await RunGitOperationAsync(amend ? "Commit (Amend)" : "Commit", async repo =>
        {
            var status = await repo.GetStatusAsync();
            if (status.Changes.Any(c => c.IsConflicted))
            {
                MessageBox.Show(this, "Resolve the merge conflicts and stage the fixed files before committing.",
                    "Commit", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            if (amend)
            {
                if (status.Branch.IsUnborn)
                {
                    MessageBox.Show(this, "There's no commit to amend yet.", "Commit (Amend)",
                        MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                // The upstream branch already has the last commit: amending rewrites published
                // history, and the next push will be refused.
                if (status.Branch.Upstream is { } upstream && status.Branch.Ahead == 0
                    && MessageBox.Show(this,
                        $"The last commit has already been pushed to {upstream}. If you amend it, pushing will be refused "
                        + "until you force-push from a terminal, which replaces the commit for everyone using the branch.\n\nAmend it anyway?",
                        "Commit (Amend)", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                    return;
            }
            else if (!status.Changes.Any(c => c.HasStagedChanges))
            {
                var unstaged = status.Changes.Where(c => c.HasUnstagedChanges).ToList();
                if (unstaged.Count == 0)
                {
                    ViewModel.SetStatus("There are no changes to commit.");
                    return;
                }

                if (!ViewModel.Settings.GitSmartCommit)
                {
                    MessageBox.Show(this, "There are no staged changes to commit. Stage the files you want to commit with the + button first.",
                        "Commit", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                if (MessageBox.Show(this, "There are no staged changes to commit.\n\nWould you like to stage all your changes and commit them?",
                        "Commit", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                    return;

                await repo.StageAsync(unstaged.Select(c => c.Path));
            }

            try
            {
                await repo.CommitAsync(message, amend);
            }
            catch (GitCommandException ex) when (ex.IsMissingIdentity)
            {
                var dialog = new GitIdentityDialog { Owner = this };
                if (dialog.ShowDialog() != true) return;
                await repo.SetIdentityAsync(dialog.AuthorName, dialog.AuthorEmail, dialog.IsGlobal);
                await repo.CommitAsync(message, amend);
            }

            committed = true;
        });

        if (!committed) return;

        GitCommitMessageBox.Clear();
        ViewModel.SetStatus(amend ? "Last commit amended." : "Changes committed.");

        switch (followUp)
        {
            case GitCommitFollowUp.Push:
                await PushAsync();
                break;
            case GitCommitFollowUp.Sync:
                await SyncOrPublishAsync();
                break;
            case GitCommitFollowUp.CreatePullRequest when pullRequestUrl != null:
                await PushAndOpenPullRequestAsync(pullRequestUrl);
                break;
        }
    }

    private Task FetchAsync() => RunGitOperationAsync("Fetch", async (repo, ct) =>
    {
        ViewModel.SetStatus("Fetching...");
        await repo.FetchAsync(ct);
        ViewModel.SetStatus("Fetched from the remotes.");
    }, cancellable: true);

    private Task PullAsync() => RunGitOperationAsync("Pull", async (repo, ct) =>
    {
        ViewModel.SetStatus("Pulling...");
        var branch = await PullCoreAsync(repo, ct);
        ViewModel.SetStatus($"Pulled from {branch.Upstream}.");
    }, cancellable: true);

    // A branch that isn't on a remote yet is published instead, which may ask which remote.
    private Task PushAsync() => IsUnpublishedBranch ? PublishBranchAsync() : RunGitOperationAsync("Push", async (repo, ct) =>
    {
        ViewModel.SetStatus("Pushing...");
        string target = await repo.PushAsync((await repo.GetStatusAsync()).Branch, ct);
        ViewModel.SetStatus($"Pushed to {target}.");
    }, cancellable: true);

    // Pulls, then pushes whatever's left to push. A branch with no upstream is published.
    private Task SyncAsync() => RunGitOperationAsync("Sync", async (repo, ct) =>
    {
        var branch = (await repo.GetStatusAsync()).Branch;
        if (branch.Upstream != null)
        {
            ViewModel.SetStatus("Pulling...");
            branch = await PullCoreAsync(repo, ct);
        }

        if (branch.Upstream == null || branch.Ahead > 0)
        {
            ViewModel.SetStatus("Pushing...");
            branch = branch with { Upstream = await repo.PushAsync(branch, ct) };
        }

        ViewModel.SetStatus($"Synced with {branch.Upstream}.");
    }, cancellable: true);

    private GitPullMode CurrentPullMode => ViewModel.Settings.GitPullMode switch
    {
        "Merge"           => GitPullMode.Merge,
        "Rebase"          => GitPullMode.Rebase,
        "FastForwardOnly" => GitPullMode.FastForwardOnly,
        _                 => GitPullMode.GitConfig,
    };

    // Pulls, then brings open tabs and the Explorer in line with the files the pull changed.
    // Returns the branch afterwards.
    private async Task<GitBranchInfo> PullCoreAsync(GitRepository repo, CancellationToken cancellationToken)
    {
        var before = (await repo.GetStatusAsync()).Branch;
        if (before.Upstream == null)
            throw new GitCommandException("pull", 0,
                $"The branch \"{before.DisplayName}\" isn't tracking a remote branch, so there's nothing to pull. Use Publish Branch to put it on a remote.");

        try
        {
            await repo.PullAsync(CurrentPullMode, cancellationToken);
        }
        finally
        {
            await ReloadAfterHeadMovedAsync(repo, before);
        }

        return (await repo.GetStatusAsync()).Branch;
    }

    // After a pull (successful or stopped by a conflict), refreshes the Explorer folders holding
    // the files it changed. Open tabs are brought up to date afterwards, by
    // CheckOpenTabsForExternalChanges.
    private async Task ReloadAfterHeadMovedAsync(GitRepository repo, GitBranchInfo before)
    {
        try
        {
            var after = await repo.GetStatusAsync();
            var paths = after.Changes.Where(c => c.IsConflicted).Select(c => repo.ToFullPath(c.Path))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (before.CommitId is { } from && after.Branch.CommitId is { } to && from != to)
                paths.UnionWith(await repo.GetChangedFilesAsync(from, to));

            if (paths.Count > 0) RefreshExplorerFolders(paths);
        }
        catch (Exception ex) when (ex is GitCommandException or TimeoutException or IOException or Win32Exception)
        {
            // Not being able to tell what changed mustn't hide the pull's own result.
        }
    }

    // Checks that the current branch can be the source of a GitHub pull request and returns the
    // page for creating it, or explains why not and returns null.
    private async Task<string?> PreparePullRequestAsync(GitRepository repo)
    {
        string? problem;
        string? url = null;
        try
        {
            var branch = (await repo.GetStatusAsync()).Branch;
            var remotes = await repo.GetRemotesAsync();
            string? remote = await repo.GetPreferredRemoteAsync(branch.Upstream);
            string? remoteUrl = remote != null ? await repo.GetRemoteUrlAsync(remote) : null;

            if (branch.Head is not { } head)
                problem = "HEAD isn't on a branch. Switch to the branch you want to open a pull request from.";
            else if (remote == null || remoteUrl == null)
                problem = remotes.Count == 0
                    ? "This repository has no remote, so there's nowhere to open a pull request."
                    : "There are several remotes and this branch isn't tracking any of them, so READYCode can't tell where to open the pull request.";
            else if ((url = GitHubUrls.GetCompareUrl(remoteUrl, head)) == null)
                problem = $"READYCode can open pull requests only for repositories on GitHub, and \"{remote}\" is at {remoteUrl}.";
            else if (head == (await repo.GetRemoteDefaultBranchAsync(remote) ?? (head is "main" or "master" ? head : null)))
                problem = $"You're on \"{head}\", the repository's default branch. A pull request needs its changes on a separate branch. "
                        + "Create one in a terminal with \"git switch -c <new-branch>\", then try again.";
            else
                problem = null;
        }
        catch (Exception ex) when (ex is GitCommandException or TimeoutException or IOException or Win32Exception)
        {
            problem = ex.Message;
        }

        if (problem == null) return url;
        MessageBox.Show(this, problem, "Create Pull Request", MessageBoxButton.OK, MessageBoxImage.Information);
        return null;
    }

    private Task PushAndOpenPullRequestAsync(string url) => RunGitOperationAsync("Create Pull Request", async (repo, ct) =>
    {
        ViewModel.SetStatus("Pushing...");
        string target = await repo.PushAsync((await repo.GetStatusAsync()).Branch, ct);
        ViewModel.SetStatus($"Pushed to {target}. Opening GitHub to create the pull request...");
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }, cancellable: true);

    private async Task InitRepositoryAsync()
    {
        var runner = _gitRunner;
        if (runner == null || !ViewModel.Project.IsOpen) return;

        ViewModel.IsGitBusy = true;
        try
        {
            var repository = await GitRepository.InitAsync(runner, ViewModel.Project.RootPath);
            ++_gitRepositoryGeneration;
            SetGitRepository(repository);
            ViewModel.SetStatus("Created a Git repository.");
        }
        catch (GitUnsafeRepositoryException ex)
        {
            // The repository exists; the panel explains why Git won't open it and offers to trust
            // the folder.
            ++_gitRepositoryGeneration;
            SetGitRepository(null);
            _gitUnsafeRepositoryPath = ex.RepositoryPath;
            UpdateGitPanelState();
            ViewModel.SetStatus("Created a Git repository, but Git won't open it until you trust the folder.", StatusType.Warning);
        }
        catch (Exception ex) when (ex is GitCommandException or TimeoutException or IOException or Win32Exception)
        {
            MessageBox.Show(this, $"Couldn't create a repository: {ex.Message}", "Git",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            ViewModel.IsGitBusy = false;
        }
    }

    private async void GitTrustFolder_Click(object sender, RoutedEventArgs e)
    {
        var runner = _gitRunner;
        string? path = _gitUnsafeRepositoryPath;
        if (runner == null || path == null) return;

        ViewModel.IsGitBusy = true;
        try
        {
            await GitRepository.TrustFolderAsync(runner, path);
        }
        catch (Exception ex) when (ex is GitCommandException or TimeoutException or IOException or Win32Exception)
        {
            MessageBox.Show(this, $"Couldn't trust the folder: {ex.Message}", "Git",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        finally
        {
            ViewModel.IsGitBusy = false;
        }

        ViewModel.SetStatus($"Git now trusts \"{path}\".");
        OnProjectFolderChangedForGit();
    }

    // Git commits what's on disk, so save open files with unsaved edits first. Returns false if a
    // save failed, to stop the commit.
    private bool SaveUnsavedTabsInRepository(GitRepository repository)
    {
        var tabs = ViewModel.OpenTabs
            .Where(t => t.IsModified && !t.IsCompareMode && t.VirtualSourceId == null
                && t.FilePath != null && repository.ToRelativePath(t.FilePath) != null)
            .ToList();

        foreach (var tab in tabs)
        {
            if (tab.IsHexMode)
            {
                try
                {
                    AtomicFile.WriteAllBytes(tab.FilePath!, tab.RawBytes!);
                    tab.IsModified = false;
                    RememberDiskState(tab.FilePath!);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    MessageBox.Show(this, $"Couldn't save {tab.FileName}: {ex.Message}", "Commit",
                        MessageBoxButton.OK, MessageBoxImage.Error);
                    return false;
                }
            }
            else if (!SaveTabWithDialog(tab))
            {
                return false;
            }
        }

        if (tabs.Count > 0)
            ViewModel.SetStatus(tabs.Count == 1 ? $"Saved {tabs[0].FileName} before committing." : $"Saved {tabs.Count} files before committing.");
        return true;
    }

    // After Discard rewrote or removed files on disk, bring their tabs in line: reload the ones
    // that still exist and close the ones that don't. The user has already agreed to lose unsaved
    // edits. (Other Git commands leave this to CheckOpenTabsForExternalChanges, which asks.)
    private void ReloadTabsAfterWorkTreeChange(IReadOnlySet<string> fullPaths)
    {
        foreach (var tab in ViewModel.OpenTabs.ToList())
        {
            if (tab.FilePath == null || tab.IsCompareMode || !fullPaths.Contains(tab.FilePath)) continue;

            if (!File.Exists(tab.FilePath))
            {
                tab.IsModified = false;
                CloseTab(tab);
                continue;
            }

            try
            {
                ReloadTabFromDisk(tab);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                ViewModel.SetStatus($"Couldn't reload {tab.FileName}: {ex.Message}", StatusType.Warning);
            }
        }
    }

    // Re-reads a tab's file the same way opening it did (see OpenFileByPath).
    private void ReloadTabFromDisk(EditorTab tab)
    {
        string path = tab.FilePath!;
        bool isActive = ReferenceEquals(tab, ViewModel.ActiveTab);

        if (tab.IsHexMode)
        {
            tab.RawBytes = File.ReadAllBytes(path);
        }
        else
        {
            int caret = isActive ? Editor.CaretOffset : tab.CaretOffset;
            tab.Document.Text = path.EndsWith(".prg", StringComparison.OrdinalIgnoreCase)
                ? PadLineNumbers(new PrgConverter().ConvertFromPrg(File.ReadAllBytes(path)))
                : File.ReadAllText(path, Encoding.UTF8);
            tab.CaretOffset = Math.Min(caret, tab.Document.TextLength);
            if (isActive) Editor.CaretOffset = tab.CaretOffset;
        }

        tab.IsModified = false;
        tab.DiskStamp = DiskFileStamp.Read(path);
        if (isActive && tab.IsHexMode) ActivateTab(tab);
    }

    // Refreshes the Explorer folders that held the given files, so a discarded new file
    // disappears and a restored deleted one comes back.
    private void RefreshExplorerFolders(IEnumerable<string> fullPaths)
    {
        string root = ViewModel.Project.RootPath.TrimEnd(Path.DirectorySeparatorChar);
        bool refreshRoot = false;
        foreach (string folder in fullPaths.Select(Path.GetDirectoryName).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (string.Equals(folder.TrimEnd(Path.DirectorySeparatorChar), root, StringComparison.OrdinalIgnoreCase))
                refreshRoot = true;
            else
                FindItemByPath(folder)?.RefreshChildren();
        }

        if (refreshRoot) ViewModel.RefreshRootItems();
        ApplyExplorerGitDecorations(FileTreeItem.GitDecorations);
    }

    private void OpenGitFolderInFileExplorer()
    {
        string folder = _gitRepository?.Root ?? ViewModel.Project.RootPath;
        if (string.IsNullOrEmpty(folder)) return;
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
    }

    // Windows Terminal if it's installed, otherwise a Command Prompt - either way in the
    // repository's folder.
    private void OpenGitFolderInTerminal()
    {
        string folder = _gitRepository?.Root ?? ViewModel.Project.RootPath;
        if (string.IsNullOrEmpty(folder)) return;

        try
        {
            var terminal = new ProcessStartInfo("wt.exe") { UseShellExecute = true };
            terminal.ArgumentList.Add("-d");
            terminal.ArgumentList.Add(folder);
            Process.Start(terminal);
        }
        catch (Win32Exception)
        {
            Process.Start(new ProcessStartInfo("cmd.exe") { UseShellExecute = true, WorkingDirectory = folder });
        }
    }

    // The items a section-level command acts on: the section passed as the command parameter,
    // or the section of the given kind.
    private IReadOnlyList<GitChangeItem> ItemsOf(object? parameter, GitChangeGroupKind fallback)
    {
        var group = parameter as GitChangeGroup ?? ViewModel.GitChangeGroups.OfType<GitChangeGroup>().FirstOrDefault(g => g.Kind == fallback);
        return group?.Items.ToList() ?? [];
    }

    private static string FirstLine(string text)
    {
        int newline = text.IndexOf('\n');
        return (newline < 0 ? text : text[..newline]).Trim();
    }

    #endregion

    #region Source Control Rows

    // The row a click came from: a button or the row itself (whose DataContext is the row's
    // item), or a context-menu item (whose menu was opened on the row).
    private static GitChangeItem? GitItemFrom(object sender) =>
        (sender as FrameworkElement)?.DataContext as GitChangeItem;

    private static GitChangeItem? GitContextItemFrom(object sender) =>
        sender is MenuItem { Parent: ContextMenu { PlacementTarget: FrameworkElement { DataContext: GitChangeItem item } } }
            ? item
            : GitItemFrom(sender);

    // Shows only the actions that make sense for the row's section - discarding from Staged
    // Changes, for one, would silently throw away unrelated unstaged edits to the same file.
    private void GitChangeContextMenu_Opened(object sender, RoutedEventArgs e)
    {
        if (sender is not ContextMenu { PlacementTarget: FrameworkElement { DataContext: GitChangeItem item } } menu) return;

        foreach (var menuItem in menu.Items.OfType<MenuItem>())
        {
            bool visible = menuItem.Tag switch
            {
                "changes" => item.Group != GitChangeGroupKind.Merge,
                "stage"   => item.Group != GitChangeGroupKind.Staged,
                "unstage" => item.Group == GitChangeGroupKind.Staged,
                "discard" => item.Group == GitChangeGroupKind.Changes,
                "ignore"  => item.Change.IsUntracked,
                _         => true,
            };
            menuItem.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void GitMoreButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { ContextMenu: { } menu } button)
        {
            menu.PlacementTarget = button;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.IsOpen = true;
        }
    }

    private async void GitStageItem_Click(object sender, RoutedEventArgs e)
    {
        if (GitContextItemFrom(sender) is { } item) await StageAsync([item]);
    }

    private async void GitUnstageItem_Click(object sender, RoutedEventArgs e)
    {
        if (GitContextItemFrom(sender) is { } item) await UnstageAsync([item]);
    }

    private async void GitDiscardItem_Click(object sender, RoutedEventArgs e)
    {
        if (GitContextItemFrom(sender) is { } item) await DiscardAsync([item]);
    }

    private void GitOpenFileItem_Click(object sender, RoutedEventArgs e)
    {
        if (GitContextItemFrom(sender) is { } item) OpenGitChangeFile(item);
    }

    private async void GitOpenChangesItem_Click(object sender, RoutedEventArgs e)
    {
        if (GitContextItemFrom(sender) is { } item) await OpenGitDiffAsync(item);
    }

    private void GitRevealItem_Click(object sender, RoutedEventArgs e)
    {
        if (GitContextItemFrom(sender) is not { } item) return;
        string target = File.Exists(item.FullPath) ? $"/select,\"{item.FullPath}\"" : $"\"{Path.GetDirectoryName(item.FullPath)}\"";
        Process.Start(new ProcessStartInfo("explorer.exe", target) { UseShellExecute = true });
    }

    private void GitAddToGitignoreItem_Click(object sender, RoutedEventArgs e)
    {
        if (GitContextItemFrom(sender) is not { } item || _gitRepository is not { } repository) return;

        try
        {
            string gitignore = Path.Combine(repository.Root, ".gitignore");
            string existing = File.Exists(gitignore) ? File.ReadAllText(gitignore) : string.Empty;
            string separator = existing.Length == 0 || existing.EndsWith('\n') ? string.Empty : "\n";
            AtomicFile.WriteAllText(gitignore, existing + separator + "/" + item.RelativePath + "\n", new UTF8Encoding(false));
            ViewModel.SetStatus($"Added {item.RelativePath} to .gitignore.");
            RefreshExplorerFolders([gitignore]);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, $"Couldn't update .gitignore: {ex.Message}", "Git", MessageBoxButton.OK, MessageBoxImage.Error);
        }

        RequestGitRefresh();
    }

    // Single click shows the change; double click opens the file itself. Buttons inside the row
    // handle their own clicks, so this doesn't fire for them.
    private async void GitChangeRow_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 1 && GitItemFrom(sender) is { } item) await OpenGitDiffAsync(item);
    }

    private void GitChangesTree_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (GitChangesTree.SelectedItem is GitChangeItem item)
        {
            OpenGitChangeFile(item);
            e.Handled = true;
        }
    }

    private void GitChangesTree_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        if (GitChangesTree.SelectedItem is GitChangeItem item)
        {
            _ = OpenGitDiffAsync(item);
            e.Handled = true;
        }
        else if (GitChangesTree.SelectedItem is GitStashFileItem stashFile)
        {
            _ = OpenStashFileDiffAsync(stashFile);
            e.Handled = true;
        }
    }

    private void OpenGitChangeFile(GitChangeItem item)
    {
        if (File.Exists(item.FullPath))
            OpenFileByPath(item.FullPath);
        else
            ViewModel.SetStatus($"{item.FileName} has been deleted, so there's no file to open.", StatusType.Warning);
    }

    // Opens (or refreshes) a compare tab for one change. Tokenized .prg files and machine code are
    // shown as BASIC and disassembly, through the same conversion File Compare uses.
    private async Task OpenGitDiffAsync(GitChangeItem item)
    {
        var repository = _gitRepository;
        if (repository == null) return;

        if (item.Group == GitChangeGroupKind.Merge)
        {
            OpenGitChangeFile(item); // the conflict markers are in the file itself
            return;
        }

        try
        {
            var change = item.Change;
            bool showingStaged = item.Group == GitChangeGroupKind.Staged;

            // Staged: last commit ↔ staged version. Unstaged: staged version (which is the last
            // commit when nothing's staged) ↔ the file on disk.
            string leftLabel  = showingStaged || !change.HasStagedChanges ? "HEAD" : "Staged";
            string rightLabel = showingStaged ? "Staged" : "Working Tree";

            byte[]? left = change.IsUntracked || (showingStaged && change.StagedStatus == GitDisplayStatus.Added)
                ? null
                : await repository.GetFileBytesAsync(showingStaged ? "HEAD" : string.Empty, showingStaged ? change.OriginalPath ?? change.Path : change.Path);

            byte[]? right = showingStaged
                ? (change.StagedStatus == GitDisplayStatus.Deleted ? null : await repository.GetFileBytesAsync(string.Empty, change.Path))
                : (File.Exists(item.FullPath) ? await File.ReadAllBytesAsync(item.FullPath) : null);

            ShowGitCompareTab(item.FileName, item.FullPath, left, right, leftLabel, rightLabel, $"{item.Group}|{change.Path}");
        }
        catch (Exception ex) when (ex is GitCommandException or TimeoutException or IOException or Win32Exception or UnauthorizedAccessException)
        {
            ViewModel.SetStatus($"Couldn't show the changes to {item.FileName}: {FirstLine(ex.Message)}", StatusType.Error);
        }
    }

    // Opens a compare tab between two versions of a file, or brings back the one with the same key
    // (a file shown again replaces its earlier diff rather than opening another tab).
    // fileName and pathForType decide how the bytes are read: as BASIC, disassembly or text.
    private void ShowGitCompareTab(string fileName, string pathForType, byte[]? left, byte[]? right,
        string leftLabel, string rightLabel, string key)
    {
        byte[] sample = right is { Length: > 0 } ? right : left ?? [];
        var kind = FileClassifier.Classify(pathForType, isFolder: false, () => sample);
        if (kind.IsDiskImageKind() || (kind == C64UFileKind.Other && LooksBinary(sample)))
        {
            ViewModel.SetStatus($"{fileName} is a binary file, so there's no text comparison to show.", StatusType.Warning);
            return;
        }

        var leftResolved  = ResolveDiffSide($"{fileName} ({leftLabel})", left, kind);
        var rightResolved = ResolveDiffSide($"{fileName} ({rightLabel})", right, kind);
        var result = FileCompareEngine.Compute(
            leftResolved.DisplayName, leftResolved.Text, leftResolved.IsAsciiStyled, leftResolved.Warning,
            rightResolved.DisplayName, rightResolved.Text, rightResolved.IsAsciiStyled, rightResolved.Warning,
            ignoreWhitespace: false);

        var tab = ViewModel.OpenTabs.FirstOrDefault(t => t.GitDiffKey == key);
        if (tab == null)
        {
            tab = new EditorTab { GitDiffKey = key };
            ViewModel.OpenTabs.Add(tab);
        }

        tab.DisplayName   = $"{fileName} ({leftLabel} ↔ {rightLabel})";
        tab.CompareResult = result;
        ActivateTab(tab);
    }

    // One side of a diff. A side that doesn't exist (a new or deleted file) is shown empty rather
    // than run through the converters, which would report an empty .prg as unreadable.
    private static CompareFileResolver.Resolved ResolveDiffSide(string name, byte[]? bytes, C64UFileKind kind)
    {
        if (bytes == null || bytes.Length == 0)
            return new CompareFileResolver.Resolved(name, string.Empty, IsAsciiStyled: kind is not (C64UFileKind.Bas or C64UFileKind.Prg), Warning: null);
        return CompareFileResolver.Resolve(name, bytes, kind);
    }

    // The same heuristic Git uses: a NUL byte in the first 8,000 bytes means binary.
    private static bool LooksBinary(byte[] bytes) => Array.IndexOf(bytes, (byte)0, 0, Math.Min(bytes.Length, 8000)) >= 0;

    #endregion
}
