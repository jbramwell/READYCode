// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using ReadyCode.Git;
using ReadyCode.ViewModels;

namespace ReadyCode.Views;

// Publish Branch: pushes a branch that isn't on a remote yet and makes the pushed branch its
// upstream - the panel's Publish Branch button, the status bar's cloud button, and Git › Publish
// Branch. With no remote it offers to add one; with several it asks which, as VS Code does.
public partial class MainWindow
{
    #region Publish Commands

    /// <summary>Gets the command that publishes the current branch to a remote.</summary>
    public ICommand GitPublishBranchCommand { get; private set; } = null!;

    #endregion

    #region Publish Setup

    private void InitializePublishCommand()
    {
        GitPublishBranchCommand = new RelayCommand(async _ => await PublishBranchAsync(),
            _ => _gitRepository != null && !ViewModel.IsGitBusy && IsUnpublishedBranch);
    }

    // On a branch with commits that doesn't track a remote branch yet.
    private bool IsUnpublishedBranch => _gitBranch is { Upstream: null, IsDetached: false, IsUnborn: false };

    #endregion

    #region Publish Operations

    // Sync, or Publish Branch for a branch that isn't on a remote yet.
    private Task SyncOrPublishAsync() => IsUnpublishedBranch ? PublishBranchAsync() : SyncAsync();

    private async Task PublishBranchAsync()
    {
        if (_gitRepository == null || ViewModel.IsGitBusy) return;
        if (_gitBranch is not { Head: { } branch, IsUnborn: false })
        {
            ViewModel.SetStatus(_gitBranch?.IsUnborn == true
                ? "There's nothing to publish yet. Make a commit first."
                : "HEAD isn't on a branch, so there's no branch to publish. Switch to a branch first.", StatusType.Warning);
            return;
        }

        var remotes = await LoadRemotesAsync();
        if (remotes == null) return;

        string? remote;
        if (remotes.Count == 0)
        {
            if (MessageBox.Show(this,
                    $"This repository has no remote to publish \"{branch}\" to.\n\n" +
                    "Add one now? You'll need the URL of an empty repository on GitHub or another server - " +
                    "on GitHub, create the repository first, then copy its URL from the Code button.",
                    "Publish Branch", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes) != MessageBoxResult.Yes)
                return;
            remote = await AddRemoteAsync(this);
        }
        else if (remotes.Count == 1)
        {
            remote = remotes[0].Name;
        }
        else
        {
            remote = await ChooseRemoteAsync(remotes, branch);
        }
        if (remote == null) return;

        await RunGitOperationAsync("Publish Branch", async (repo, ct) =>
        {
            ViewModel.SetStatus($"Publishing \"{branch}\" to {remote}...");
            string upstream = await repo.PublishBranchAsync(remote, branch, ct);
            ViewModel.SetStatus($"Published \"{branch}\" to {upstream}.");
        }, cancellable: true);
    }

    // Asks which remote to publish to, in a menu at the mouse - VS Code's "Pick a remote to
    // publish the branch to" list. Null if it's dismissed.
    private Task<string?> ChooseRemoteAsync(IReadOnlyList<GitRemote> remotes, string branch)
    {
        var chosen = new TaskCompletionSource<string?>();
        var menu = new ContextMenu { Placement = PlacementMode.MousePoint, PlacementTarget = this };
        menu.Items.Add(new MenuItem { Header = $"Publish \"{branch}\" to:", IsEnabled = false });
        menu.Items.Add(new Separator());

        // origin first: it's the usual choice.
        foreach (var remote in remotes.OrderBy(r => r.Name == "origin" ? 0 : 1))
        {
            var item = new MenuItem
            {
                Header = new TextBlock { Text = $"{remote.Name}   {remote.PushUrl}" },
                ToolTip = remote.PushUrl,
            };
            string name = remote.Name;
            item.Click += (_, _) => chosen.TrySetResult(name);
            menu.Items.Add(item);
        }

        menu.Closed += (_, _) => Dispatcher.BeginInvoke(() => chosen.TrySetResult(null));
        menu.IsOpen = true;
        return chosen.Task;
    }

    #endregion
}
