// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using ReadyCode.Git;
using ReadyCode.ViewModels;

namespace ReadyCode.Views;

// Git › Manage Remotes: lists, adds, edits (renames or changes the URL of), fetches from and
// removes the repository's remotes.
public partial class MainWindow
{
    #region Remote Commands

    /// <summary>Gets the command that opens Manage Remotes.</summary>
    public ICommand GitManageRemotesCommand { get; private set; } = null!;

    #endregion

    #region Remote Setup

    private void InitializeRemoteCommands()
    {
        GitManageRemotesCommand = new RelayCommand(_ => ShowManageRemotes(), _ => _gitRepository != null && !ViewModel.IsGitBusy);
    }

    private void ShowManageRemotes()
    {
        var actions = new GitRemoteActions(LoadRemotesAsync, AddRemoteAsync, EditRemoteAsync, FetchRemoteAsync, RemoveRemoteAsync);
        new GitManageRemotesDialog(actions) { Owner = this }.ShowDialog();
    }

    #endregion

    #region Remote Operations

    // The remotes, read off the UI thread. Null (with the reason in the status bar) if Git
    // couldn't list them.
    private async Task<IReadOnlyList<GitRemote>?> LoadRemotesAsync()
    {
        if (_gitRepository is not { } repository) return null;
        try
        {
            return await Task.Run(() => repository.GetRemoteDetailsAsync());
        }
        catch (Exception ex) when (ex is GitCommandException or TimeoutException or IOException or Win32Exception or InvalidOperationException)
        {
            ViewModel.SetStatus($"Couldn't list the remotes: {FirstLine(ex.Message)}", StatusType.Warning);
            return null;
        }
    }

    // Asks for a name and URL, adds the remote and (normally) fetches from it. Returns its name.
    private async Task<string?> AddRemoteAsync(Window owner)
    {
        if (_gitRepository is not { } repository || ViewModel.IsGitBusy) return null;

        // The first remote is conventionally "origin"; a URL just copied from GitHub fills itself in.
        var existing = await LoadRemotesAsync() ?? [];
        string clipboard = string.Empty;
        try { clipboard = Clipboard.ContainsText() ? Clipboard.GetText() : string.Empty; }
        catch (ExternalException) { }   // another program has the clipboard open

        var dialog = new GitRemoteDialog(
            existing.Count == 0 ? "origin" : string.Empty,
            GitCloneDialog.LooksLikeRepositoryUrl(clipboard) ? clipboard.Trim() : string.Empty,
            name => repository.ValidateRemoteNameAsync(name))
        {
            Owner = owner,
        };
        if (dialog.ShowDialog() != true) return null;

        string remoteName = dialog.RemoteName, url = dialog.Url;
        bool fetch = dialog.FetchAfterAdding;
        bool added = false;
        await RunGitOperationAsync("Add Remote", async (repo, ct) =>
        {
            await repo.AddRemoteAsync(remoteName, url, ct);
            added = true;
            if (!fetch)
            {
                ViewModel.SetStatus($"Added the remote \"{remoteName}\".");
                return;
            }

            ViewModel.SetStatus($"Added the remote \"{remoteName}\". Fetching from it...");
            try
            {
                await repo.FetchRemoteAsync(remoteName, ct);
                ViewModel.SetStatus($"Added the remote \"{remoteName}\" and fetched from it.");
            }
            catch (Exception ex) when (ex is GitCommandException or TimeoutException)
            {
                // The remote is added either way; a wrong URL can be fixed with Edit.
                ViewModel.SetStatus($"Added the remote \"{remoteName}\", but couldn't fetch from it: {FirstLine(ex.Message)}", StatusType.Warning);
            }
        }, cancellable: true);

        ResolveGitHubRemote(force: true);
        return added ? remoteName : null;
    }

    // Asks for a remote's new name and URL and saves whichever changed. Returns its name afterwards.
    private async Task<string?> EditRemoteAsync(Window owner, GitRemote remote)
    {
        if (_gitRepository is not { } repository || ViewModel.IsGitBusy) return null;

        var dialog = new GitRemoteDialog(remote, name => repository.ValidateRemoteNameAsync(name, remote.Name)) { Owner = owner };
        if (dialog.ShowDialog() != true) return null;

        string newName = dialog.RemoteName, url = dialog.Url;
        bool rename = !string.Equals(newName, remote.Name, StringComparison.Ordinal);
        bool newUrl = !string.Equals(url, remote.FetchUrl, StringComparison.Ordinal);
        if (!rename && !newUrl) return null;

        string current = remote.Name;
        await RunGitOperationAsync("Edit Remote", async repo =>
        {
            if (rename)
            {
                await repo.RenameRemoteAsync(remote.Name, newName);
                current = newName;
            }
            if (newUrl) await repo.SetRemoteUrlAsync(newName, url);
            ViewModel.SetStatus(rename && newUrl ? $"Renamed the remote \"{remote.Name}\" to \"{newName}\" and changed its URL."
                : rename ? $"Renamed the remote \"{remote.Name}\" to \"{newName}\"."
                : $"Changed the URL of \"{newName}\".");
        });

        ResolveGitHubRemote(force: true);
        return current;
    }

    private async Task FetchRemoteAsync(Window owner, GitRemote remote)
    {
        await RunGitOperationAsync("Fetch", async (repo, ct) =>
        {
            ViewModel.SetStatus($"Fetching from \"{remote.Name}\"...");
            await repo.FetchRemoteAsync(remote.Name, ct);
            ViewModel.SetStatus($"Fetched from \"{remote.Name}\".");
        }, cancellable: true);
    }

    // Asks first - saying which branches stop tracking it - then removes the remote.
    private async Task RemoveRemoteAsync(Window owner, GitRemote remote)
    {
        if (_gitRepository == null || ViewModel.IsGitBusy) return;

        string prefix = remote.Name + "/";
        var tracking = (await LoadBranchesAsync() ?? [])
            .Where(b => !b.IsRemote && b.Upstream?.StartsWith(prefix, StringComparison.Ordinal) == true)
            .Select(b => b.Name)
            .ToList();
        string trackingNote = tracking.Count switch
        {
            0 => string.Empty,
            1 => $"\n\nThe branch \"{tracking[0]}\" tracks it, and will stop tracking anything.",
            _ => $"\n\nThese branches track it, and will stop tracking anything: {string.Join(", ", tracking.Select(t => $"\"{t}\""))}.",
        };

        if (MessageBox.Show(owner,
                $"Remove the remote \"{remote.Name}\" ({remote.FetchUrl})?\n\n" +
                $"READYCode forgets the remote and its remote branches ({remote.Name}/...). Nothing on the server is deleted, " +
                $"and you can add the remote again later.{trackingNote}",
                "Remove Remote", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        await RunGitOperationAsync("Remove Remote", async repo =>
        {
            await repo.RemoveRemoteAsync(remote.Name);
            ViewModel.SetStatus($"Removed the remote \"{remote.Name}\".");
        });

        ResolveGitHubRemote(force: true);
    }

    #endregion
}
