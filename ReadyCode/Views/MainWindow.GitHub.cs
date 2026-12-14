// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ReadyCode.Git;
using ReadyCode.Models;
using ReadyCode.ViewModels;

namespace ReadyCode.Views;

// Git › GitHub: opens the repository, a file, its pull requests or issues on github.com, and
// copies permanent links to files. Built from the remote's URL, so it works without signing in.
public partial class MainWindow
{
    #region GitHub Types

    // The GitHub remote the commands use: its name (such as "origin") and URL.
    private sealed record GitHubRemote(string Name, string Url);

    #endregion

    #region GitHub Fields

    private GitHubRemote? _gitHubRemote;
    private GitBranchInfo? _gitHubBranch;
    private string? _gitHubRemoteKey;

    #endregion

    #region GitHub Commands

    /// <summary>Gets the command that opens the repository on GitHub.</summary>
    public ICommand GitOpenRepositoryOnGitHubCommand { get; private set; } = null!;

    /// <summary>Gets the command that opens a file (the active one, or the tab given) on GitHub.</summary>
    public ICommand GitOpenFileOnGitHubCommand { get; private set; } = null!;

    /// <summary>Gets the command that copies a permanent GitHub link to a file at the current commit.</summary>
    public ICommand GitCopyGitHubPermalinkCommand { get; private set; } = null!;

    /// <summary>Gets the command that opens the repository's pull requests on GitHub.</summary>
    public ICommand GitViewPullRequestsCommand { get; private set; } = null!;

    /// <summary>Gets the command that pushes the current branch and opens GitHub's page for a new pull request.</summary>
    public ICommand GitCreatePullRequestCommand { get; private set; } = null!;

    /// <summary>Gets the command that opens the repository's issues on GitHub.</summary>
    public ICommand GitViewIssuesCommand { get; private set; } = null!;

    #endregion

    #region GitHub Setup

    private void InitializeGitHubCommands()
    {
        bool OnGitHub() => _gitRepository != null && _gitHubRemote != null;

        GitOpenRepositoryOnGitHubCommand = new RelayCommand(_ => OpenRepositoryOnGitHub(), _ => OnGitHub());
        GitOpenFileOnGitHubCommand       = new RelayCommand(async p => await OpenFileOnGitHubAsync(GitHubTab(p)), p => OnGitHub() && GitHubPathOf(GitHubTab(p)) != null);
        GitCopyGitHubPermalinkCommand    = new RelayCommand(p => CopyGitHubPermalink(GitHubTab(p)), p => OnGitHub() && GitHubPathOf(GitHubTab(p)) != null);
        GitViewPullRequestsCommand       = new RelayCommand(_ => OpenGitHubPage(GitHubUrls.GetPullRequestsUrl), _ => OnGitHub());
        GitCreatePullRequestCommand      = new RelayCommand(async _ => await CreatePullRequestAsync(), _ => OnGitHub() && !ViewModel.IsGitBusy);
        GitViewIssuesCommand             = new RelayCommand(_ => OpenGitHubPage(GitHubUrls.GetIssuesUrl), _ => OnGitHub());

        // A remote added or changed from the command line shows up the next time the menu opens.
        GitMenu.SubmenuOpened += (_, e) =>
        {
            if (e.OriginalSource == GitMenu) ResolveGitHubRemote(force: true);
        };
    }

    // Called with each status read: works out the GitHub remote again when the repository or the
    // branch's upstream changes.
    private void UpdateGitHubRemote(GitStatusSnapshot? snapshot)
    {
        _gitHubBranch = snapshot?.Branch;
        if (snapshot == null || _gitRepository == null)
        {
            _gitHubRemote = null;
            _gitHubRemoteKey = null;
            return;
        }
        ResolveGitHubRemote(force: false);
    }

    private async void ResolveGitHubRemote(bool force)
    {
        if (_gitRepository is not { } repository) return;
        string key = $"{repository.Root}|{_gitHubBranch?.Upstream}";
        if (!force && key == _gitHubRemoteKey) return;
        _gitHubRemoteKey = key;

        GitHubRemote? remote = null;
        try
        {
            string? upstream = _gitHubBranch?.Upstream;
            remote = await Task.Run(async () =>
            {
                string? name = await repository.GetPreferredRemoteAsync(upstream);
                string? url = name != null ? await repository.GetRemoteUrlAsync(name) : null;
                return name != null && url != null && GitHubUrls.TryGetRepository(url) != null ? new GitHubRemote(name, url) : null;
            });
        }
        catch (Exception ex) when (ex is GitCommandException or TimeoutException or IOException or Win32Exception or InvalidOperationException)
        {
            // Treated as not on GitHub: the commands stay disabled.
        }

        if (repository != _gitRepository || key != _gitHubRemoteKey) return;
        _gitHubRemote = remote;
        CommandManager.InvalidateRequerySuggested();
    }

    #endregion

    #region GitHub Pages

    private void OpenRepositoryOnGitHub()
    {
        if (_gitHubRemote is not { } remote) return;
        string? url = GitHubBranchName(remote) is { } branch
            ? GitHubUrls.GetTreeUrl(remote.Url, branch)
            : GitHubUrls.GetRepositoryUrl(remote.Url);
        if (url != null) OpenInBrowser(url);
    }

    private void OpenGitHubPage(Func<string, string?> page)
    {
        if (_gitHubRemote is { } remote && page(remote.Url) is { } url) OpenInBrowser(url);
    }

    // Opens a file on GitHub, on the branch it's pushed to, with the selected lines (or the
    // cursor's line) highlighted.
    private async Task OpenFileOnGitHubAsync(EditorTab? tab)
    {
        if (_gitHubRemote is not { } remote || _gitRepository is not { } repository || GitHubPathOf(tab) is not { } path) return;

        string? reference = GitHubBranchName(remote);
        string? note = null;
        if (reference == null)
        {
            // Not pushed yet: show the file on the default branch rather than a page that doesn't exist.
            string? fallback = null;
            try
            {
                fallback = await Task.Run(() => repository.GetRemoteDefaultBranchAsync(remote.Name));
            }
            catch (Exception ex) when (ex is GitCommandException or TimeoutException or IOException or Win32Exception)
            {
            }
            reference = fallback ?? "HEAD";
            note = _gitHubBranch?.Head is { } head
                ? $" \"{head}\" isn't on GitHub yet, so this is the file on {(fallback ?? "the default branch")}."
                : null;
        }

        var (start, end) = GitHubLinesOf(tab!);
        if (GitHubUrls.GetFileUrl(remote.Url, reference, path, start, end) is not { } url) return;
        OpenInBrowser(url);
        ViewModel.SetStatus($"Opened {Path.GetFileName(path)} on GitHub.{note}", note == null ? StatusType.Info : StatusType.Warning);
    }

    // A link to the file at the current commit, so it keeps pointing at the same lines after the
    // file changes - GitHub's "permalink".
    private void CopyGitHubPermalink(EditorTab? tab)
    {
        if (_gitHubRemote is not { } remote || GitHubPathOf(tab) is not { } path) return;
        if (_gitHubBranch?.CommitId is not { } commit)
        {
            ViewModel.SetStatus("There are no commits yet, so there's nothing on GitHub to link to.", StatusType.Warning);
            return;
        }

        var (start, end) = GitHubLinesOf(tab!);
        if (GitHubUrls.GetFileUrl(remote.Url, commit, path, start, end) is not { } url) return;
        try
        {
            Clipboard.SetText(url);
        }
        catch (ExternalException)
        {
            ViewModel.SetStatus("Couldn't copy the link: the clipboard is in use by another program.", StatusType.Warning);
            return;
        }

        string lines = start == null ? string.Empty : end > start ? $" lines {start}-{end}" : $" line {start}";
        bool pushed = _gitHubBranch is { Upstream: not null, Ahead: 0 };
        ViewModel.SetStatus(pushed
            ? $"Copied a permanent link to {Path.GetFileName(path)}{lines}."
            : $"Copied a permanent link to {Path.GetFileName(path)}{lines}. The current commit isn't on GitHub yet, so the link works once you push.",
            pushed ? StatusType.Info : StatusType.Warning);
    }

    // Git › GitHub › Create Pull Request: the same checks and push as Commit & Create Pull Request,
    // without committing.
    private async Task CreatePullRequestAsync()
    {
        if (_gitRepository is not { } repository || ViewModel.IsGitBusy) return;
        if (await PreparePullRequestAsync(repository) is { } url)
            await PushAndOpenPullRequestAsync(url);
    }

    #endregion

    #region GitHub Helpers

    // The branch's name on GitHub when it's pushed there (tracks a branch on the GitHub remote).
    private string? GitHubBranchName(GitHubRemote remote)
    {
        string prefix = remote.Name + "/";
        return _gitHubBranch?.Upstream is { } upstream && upstream.StartsWith(prefix, StringComparison.Ordinal)
            ? upstream[prefix.Length..]
            : null;
    }

    // The tab a command acts on: the one given (from a tab's context menu) or the active one.
    private EditorTab? GitHubTab(object? parameter) => parameter as EditorTab ?? ViewModel.ActiveTab;

    // The tab's file as a path in the repository, or null if it isn't a file in the repository.
    private string? GitHubPathOf(EditorTab? tab) =>
        tab is { FilePath: { } file, IsCompareMode: false } && _gitRepository is { } repository ? repository.ToRelativePath(file) : null;

    // The lines to highlight: the selection, or the cursor's line. None for a file GitHub can't
    // show as text, such as a tokenized .prg, or one shown as hex or disassembly.
    private (int? Start, int? End) GitHubLinesOf(EditorTab tab)
    {
        if (tab.IsHexMode || tab.IsDisassemblyMode || tab.Kind is not (C64UFileKind.Bas or C64UFileKind.Asm or C64UFileKind.Other))
            return (null, null);

        if (ReferenceEquals(tab, ViewModel.ActiveTab))
        {
            var document = Editor.Document;
            if (Editor.SelectionLength > 0)
            {
                int first = document.GetLineByOffset(Editor.SelectionStart).LineNumber;
                // A selection ending at the start of a line doesn't include that line.
                int endOffset = Editor.SelectionStart + Editor.SelectionLength;
                var last = document.GetLineByOffset(endOffset);
                int lastNumber = last.Offset == endOffset && last.LineNumber > first ? last.LineNumber - 1 : last.LineNumber;
                return (first, lastNumber);
            }
            return (Editor.TextArea.Caret.Line, null);
        }

        int offset = Math.Clamp(tab.CaretOffset, 0, tab.Document.TextLength);
        return (tab.Document.GetLineByOffset(offset).LineNumber, null);
    }

    private void OpenInBrowser(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Win32Exception ex)
        {
            ViewModel.SetStatus($"Couldn't open the browser: {ex.Message}", StatusType.Error);
        }
    }

    #endregion

    #region GitHub Tab Menu

    // Shows the tab menu's GitHub items only for a file in a repository on GitHub.
    private void UpdateTabContextGitHubItems(ContextMenu menu, EditorTab tab)
    {
        bool show = _gitHubRemote != null && GitHubPathOf(tab) != null;
        foreach (var item in menu.Items.OfType<FrameworkElement>().Where(i => i.Tag as string == "github"))
            item.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void TabContextOpenOnGitHub_Click(object sender, RoutedEventArgs e)
    {
        if (GetContextMenuTab(sender) is { } tab) await OpenFileOnGitHubAsync(tab);
    }

    private void TabContextCopyGitHubPermalink_Click(object sender, RoutedEventArgs e)
    {
        if (GetContextMenuTab(sender) is { } tab) CopyGitHubPermalink(tab);
    }

    #endregion
}
