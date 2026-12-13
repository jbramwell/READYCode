// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Input;
using ReadyCode.Git;
using ReadyCode.ViewModels;

namespace ReadyCode.Views;

// Branches: the branch picker (from the status bar), New Branch, Manage Branches, rename, delete,
// merge and abort merge.
public partial class MainWindow
{
    #region Branch Fields

    // A merge stopped with conflicts and hasn't been committed or aborted. Read on each refresh,
    // so the Abort Merge command doesn't check the disk every time WPF asks if it can run.
    private bool _gitMergeInProgress;

    #endregion

    #region Branch Commands

    /// <summary>Gets the command that shows the branch picker to switch branches (or create one).</summary>
    public ICommand GitSwitchBranchCommand { get; private set; } = null!;

    /// <summary>Gets the command that creates a branch.</summary>
    public ICommand GitNewBranchCommand { get; private set; } = null!;

    /// <summary>Gets the command that renames the current branch.</summary>
    public ICommand GitRenameBranchCommand { get; private set; } = null!;

    /// <summary>Gets the command that picks a local branch to delete.</summary>
    public ICommand GitDeleteBranchCommand { get; private set; } = null!;

    /// <summary>Gets the command that picks a remote branch to delete from its remote.</summary>
    public ICommand GitDeleteRemoteBranchCommand { get; private set; } = null!;

    /// <summary>Gets the command that picks a branch to merge into the current one.</summary>
    public ICommand GitMergeBranchCommand { get; private set; } = null!;

    /// <summary>Gets the command that abandons a merge stopped by conflicts.</summary>
    public ICommand GitAbortMergeCommand { get; private set; } = null!;

    /// <summary>Gets the command that opens Manage Branches.</summary>
    public ICommand GitManageBranchesCommand { get; private set; } = null!;

    #endregion

    #region Branch Setup

    private void InitializeBranchCommands()
    {
        bool CanRunOnRepository() => _gitRepository != null && !ViewModel.IsGitBusy;

        GitSwitchBranchCommand       = new RelayCommand(async _ => await SwitchBranchWithPickerAsync(), _ => CanRunOnRepository());
        GitNewBranchCommand          = new RelayCommand(async _ => await NewBranchAsync(this, null, string.Empty), _ => CanRunOnRepository());
        GitRenameBranchCommand       = new RelayCommand(async _ => await RenameBranchAsync(this, _gitBranchHead!),
            _ => CanRunOnRepository() && _gitBranchHead != null);
        GitDeleteBranchCommand       = new RelayCommand(async _ => await DeleteBranchWithPickerAsync(remote: false), _ => CanRunOnRepository());
        GitDeleteRemoteBranchCommand = new RelayCommand(async _ => await DeleteBranchWithPickerAsync(remote: true), _ => CanRunOnRepository());
        GitMergeBranchCommand        = new RelayCommand(async _ => await MergeBranchWithPickerAsync(), _ => CanRunOnRepository());
        GitAbortMergeCommand         = new RelayCommand(async _ => await AbortMergeAsync(), _ => CanRunOnRepository() && _gitMergeInProgress);
        GitManageBranchesCommand     = new RelayCommand(_ => ShowManageBranches(), _ => CanRunOnRepository());
    }

    // Called after each status read: notices a merge in progress, and offers Git's prepared merge
    // message in an empty commit box so finishing the merge is just Commit.
    private void UpdateMergeState(GitRepository repository)
    {
        bool merging = repository.IsMergeInProgress;
        if (merging && !_gitMergeInProgress && GitCommitMessageBox.Text.Length == 0 && repository.GetMergeMessage() is { } message)
            GitCommitMessageBox.Text = message;
        _gitMergeInProgress = merging;
    }

    #endregion

    #region Branch Picking

    // The branch list, read off the UI thread. Null (with the reason in the status bar) if Git
    // couldn't list them.
    private async Task<IReadOnlyList<GitBranch>?> LoadBranchesAsync()
    {
        if (_gitRepository is not { } repository) return null;
        try
        {
            return await Task.Run(() => repository.GetBranchesAsync());
        }
        catch (Exception ex) when (ex is GitCommandException or TimeoutException or IOException or Win32Exception or InvalidOperationException)
        {
            ViewModel.SetStatus($"Couldn't list the branches: {FirstLine(ex.Message)}", StatusType.Warning);
            return null;
        }
    }

    private async Task<GitBranchPickerResult?> PickBranchAsync(Window owner, string placeholder, bool offerCreate,
        Func<GitBranch, bool>? include = null)
    {
        var branches = await LoadBranchesAsync();
        if (branches == null) return null;
        if (include != null) branches = branches.Where(include).ToList();
        var result = await new GitBranchPicker(branches, placeholder, offerCreate).PickAsync(owner);
        return result.Choice == GitBranchPickerChoice.None ? null : result;
    }

    // The status bar's branch name and Git › Switch Branch: VS Code's "checkout to" picker.
    private async Task SwitchBranchWithPickerAsync()
    {
        if (ViewModel.IsGitBusy) return;
        var result = await PickBranchAsync(this, "Select a branch to switch to, or type a name to create one", offerCreate: true);
        switch (result?.Choice)
        {
            case GitBranchPickerChoice.Branch when result.Branch is { IsCurrent: false } branch:
                await SwitchToBranchAsync(this, branch);
                break;
            case GitBranchPickerChoice.Create:
                await NewBranchAsync(this, null, result.Text);
                break;
            case GitBranchPickerChoice.CreateFrom:
                var from = await PickBranchAsync(this, "Select the branch to create the new branch from", offerCreate: false);
                if (from?.Branch is { } baseBranch)
                    await NewBranchAsync(this, baseBranch.Name, result.Text);
                break;
        }
    }

    private async Task MergeBranchWithPickerAsync()
    {
        string current = _gitBranchHead ?? "the current commit";
        var result = await PickBranchAsync(this, $"Select a branch to merge into {current}", offerCreate: false, b => !b.IsCurrent);
        if (result?.Branch is { } branch)
            await MergeBranchAsync(this, branch);
    }

    private async Task DeleteBranchWithPickerAsync(bool remote)
    {
        var result = await PickBranchAsync(this, remote ? "Select a remote branch to delete from its remote" : "Select a branch to delete",
            offerCreate: false, b => b.IsRemote == remote && !b.IsCurrent);
        if (result?.Branch is { } branch)
            await DeleteBranchAsync(this, branch);
    }

    private void ShowManageBranches()
    {
        var actions = new GitBranchActions(
            LoadBranchesAsync,
            SwitchToBranchAsync,
            (owner, basedOn) => NewBranchAsync(owner, basedOn?.Name, string.Empty),
            (owner, branch) => RenameBranchAsync(owner, branch.Name),
            MergeBranchAsync,
            DeleteBranchAsync);
        new GitManageBranchesDialog(actions) { Owner = this }.ShowDialog();
    }

    #endregion

    #region Branch Operations

    private async Task SwitchToBranchAsync(Window owner, GitBranch branch)
    {
        await RunGitOperationAsync("Switch Branch", async repo =>
        {
            var before = (await repo.GetStatusAsync()).Branch;
            try
            {
                string name = await repo.SwitchBranchAsync(branch);
                ViewModel.SetStatus(branch.IsRemote
                    ? $"Switched to a new branch \"{name}\", tracking {branch.Name}."
                    : $"Switched to \"{name}\".");
            }
            finally
            {
                await ReloadAfterHeadMovedAsync(repo, before);
            }
        });
    }

    // New Branch: asks for a name and what to base it on, then creates it (and normally switches).
    private async Task NewBranchAsync(Window owner, string? basedOn, string initialName)
    {
        if (_gitRepository is not { } repository || ViewModel.IsGitBusy) return;

        // The current branch as a starting point means "from HEAD", which also works on a branch
        // with no commits yet, where naming the branch wouldn't.
        string current = _gitBranchHead ?? "HEAD";
        var dialog = new GitBranchNameDialog(initialName, basedOn ?? current,
            async () => (await PickBranchAsync(owner, "Select the branch to create the new branch from", offerCreate: false))?.Branch?.Name,
            name => repository.ValidateBranchNameAsync(name))
        {
            Owner = owner,
        };
        if (dialog.ShowDialog() != true) return;

        string branchName = dialog.BranchName;
        string? startPoint = dialog.BasedOn == current ? null : dialog.BasedOn;
        bool switchTo = dialog.SwitchToBranch;
        await RunGitOperationAsync("New Branch", async repo =>
        {
            var before = (await repo.GetStatusAsync()).Branch;
            try
            {
                await repo.CreateBranchAsync(branchName, startPoint, switchTo);
                ViewModel.SetStatus(switchTo ? $"Created and switched to \"{branchName}\"." : $"Created \"{branchName}\".");
            }
            finally
            {
                if (switchTo) await ReloadAfterHeadMovedAsync(repo, before);
            }
        });
    }

    private async Task RenameBranchAsync(Window owner, string name)
    {
        if (_gitRepository is not { } repository || ViewModel.IsGitBusy) return;

        var dialog = new GitBranchNameDialog(name, newName =>
            string.Equals(newName, name, StringComparison.Ordinal)
                ? Task.FromResult<string?>("Enter a different name.")
                : repository.ValidateBranchNameAsync(newName))
        {
            Owner = owner,
        };
        if (dialog.ShowDialog() != true) return;

        string newName = dialog.BranchName;
        await RunGitOperationAsync("Rename Branch", async repo =>
        {
            await repo.RenameBranchAsync(name, newName);
            ViewModel.SetStatus($"Renamed \"{name}\" to \"{newName}\".");
        });
    }

    // Deletes a local branch (asking again, with a stronger warning, if it has unmerged commits)
    // or a remote one from its remote.
    private async Task DeleteBranchAsync(Window owner, GitBranch branch)
    {
        if (branch.IsRemote)
        {
            if (MessageBox.Show(owner,
                    $"Delete the branch \"{branch.LocalName}\" from {branch.RemoteName}? Anyone else who uses that remote will lose it too, unless they have a copy.",
                    "Delete Remote Branch", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                return;

            await RunGitOperationAsync("Delete Remote Branch", async (repo, ct) =>
            {
                ViewModel.SetStatus($"Deleting {branch.Name}...");
                await repo.DeleteRemoteBranchAsync(branch, ct);
                ViewModel.SetStatus($"Deleted \"{branch.LocalName}\" from {branch.RemoteName}.");
            }, cancellable: true);
            return;
        }

        if (MessageBox.Show(owner, $"Delete the branch \"{branch.Name}\"?", "Delete Branch",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        await RunGitOperationAsync("Delete Branch", async repo =>
        {
            try
            {
                await repo.DeleteBranchAsync(branch.Name, force: false);
            }
            catch (GitCommandException ex) when (GitRepository.IsNotFullyMerged(ex))
            {
                if (MessageBox.Show(owner,
                        $"\"{branch.Name}\" has commits that aren't in any other branch. If you delete it, they'll be lost.\n\nDelete it anyway?",
                        "Delete Branch", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                    return;
                await repo.DeleteBranchAsync(branch.Name, force: true);
            }
            ViewModel.SetStatus($"Deleted \"{branch.Name}\".");
        });
    }

    private async Task MergeBranchAsync(Window owner, GitBranch branch)
    {
        await RunGitOperationAsync("Merge Branch", async repo =>
        {
            var before = (await repo.GetStatusAsync()).Branch;
            GitMergeOutcome outcome;
            try
            {
                outcome = await repo.MergeBranchAsync(branch.Name);
            }
            finally
            {
                await ReloadAfterHeadMovedAsync(repo, before);
            }

            if (outcome == GitMergeOutcome.AlreadyUpToDate)
            {
                ViewModel.SetStatus($"Nothing to merge: \"{before.DisplayName}\" already has everything in \"{branch.Name}\".");
                return;
            }
            if (outcome == GitMergeOutcome.Merged)
            {
                ViewModel.SetStatus($"Merged \"{branch.Name}\" into \"{before.DisplayName}\".");
                return;
            }

            ViewModel.SetStatus($"Merging \"{branch.Name}\" stopped with conflicts.", StatusType.Warning);
            MessageBox.Show(owner,
                $"Some changes in \"{branch.Name}\" conflict with \"{before.DisplayName}\". The files are listed under Merge Changes in the Source Control panel.\n\n"
                + "Edit each one to resolve the conflict markers, stage it, then commit to finish the merge. Or use Git › Abort Merge to put everything back as it was.",
                "Merge Branch", MessageBoxButton.OK, MessageBoxImage.Warning);
        });
        OpenSourceControlIfMerging();
    }

    private async Task AbortMergeAsync()
    {
        if (MessageBox.Show(this, "Abort the merge? Files are put back as they were before it, and any conflicts you've resolved are lost.",
                "Abort Merge", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        await RunGitOperationAsync("Abort Merge", async repo =>
        {
            var before = (await repo.GetStatusAsync()).Branch;
            string? mergeMessage = repo.GetMergeMessage();
            try
            {
                await repo.AbortMergeAsync();
                ViewModel.SetStatus("Merge aborted.");
            }
            finally
            {
                await ReloadAfterHeadMovedAsync(repo, before);
                // Only Git's prepared message - not one the user typed.
                if (mergeMessage != null && GitCommitMessageBox.Text.Trim() == mergeMessage)
                    GitCommitMessageBox.Clear();
            }
        });
    }

    private void OpenSourceControlIfMerging()
    {
        if (_gitRepository?.IsMergeInProgress == true)
            OpenSourceControl();
    }

    #endregion
}
