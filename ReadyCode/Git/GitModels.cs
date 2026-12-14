// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace ReadyCode.Git;

/// <summary>
/// How a pull brings the current branch up to date with its remote branch.
/// </summary>
public enum GitPullMode
{
    /// <summary>Whatever the user's own Git configuration says (<c>pull.rebase</c>, <c>pull.ff</c>).</summary>
    GitConfig,

    /// <summary>Merge the remote branch in (<c>--no-rebase</c>).</summary>
    Merge,

    /// <summary>Replay local commits on top of the remote branch (<c>--rebase</c>).</summary>
    Rebase,

    /// <summary>Only move the branch forward; refuse when the branches have diverged (<c>--ff-only</c>).</summary>
    FastForwardOnly,
}

/// <summary>
/// The kind of entry a line of <c>git status --porcelain=v2</c> output describes.
/// </summary>
public enum GitEntryType
{
    /// <summary>An ordinary tracked file with changes ("1" lines).</summary>
    Ordinary,

    /// <summary>A renamed or copied file ("2" lines).</summary>
    RenamedOrCopied,

    /// <summary>A file with an unresolved merge conflict ("u" lines).</summary>
    Conflicted,

    /// <summary>A file Git isn't tracking yet ("?" lines).</summary>
    Untracked,

    /// <summary>A file matched by a .gitignore rule ("!" lines).</summary>
    Ignored,
}

/// <summary>
/// How a file is shown in the Source Control panel and the explorer, from most to least
/// important - when a folder contains several, it takes the first (lowest) one listed here.
/// </summary>
public enum GitDisplayStatus
{
    /// <summary>No changes.</summary>
    None = 0,

    /// <summary>Has an unresolved merge conflict.</summary>
    Conflicted,

    /// <summary>Deleted.</summary>
    Deleted,

    /// <summary>Changed.</summary>
    Modified,

    /// <summary>Renamed.</summary>
    Renamed,

    /// <summary>Copied.</summary>
    Copied,

    /// <summary>New file that has been staged.</summary>
    Added,

    /// <summary>New file Git isn't tracking yet.</summary>
    Untracked,

    /// <summary>Matched by a .gitignore rule.</summary>
    Ignored,
}

/// <summary>
/// One changed file reported by <c>git status</c>.
/// </summary>
/// <param name="Path">The file's path relative to the repository root, with forward slashes.</param>
/// <param name="OriginalPath">For a rename or copy, the path it came from; otherwise null.</param>
/// <param name="IndexState">
/// The staged (index) change code from Git: <c>.</c> for none, or M, T, A, D, R, C, U.
/// </param>
/// <param name="WorkTreeState">
/// The unstaged (working tree) change code from Git: <c>.</c> for none, or M, T, A, D, R, C, U.
/// </param>
/// <param name="Type">Which kind of status line the entry came from.</param>
public sealed record GitFileChange(string Path, string? OriginalPath, char IndexState, char WorkTreeState, GitEntryType Type)
{
    /// <summary>Gets whether the file has an unresolved merge conflict.</summary>
    public bool IsConflicted => Type == GitEntryType.Conflicted;

    /// <summary>Gets whether the file isn't tracked by Git.</summary>
    public bool IsUntracked => Type == GitEntryType.Untracked;

    /// <summary>Gets whether the file is matched by a .gitignore rule.</summary>
    public bool IsIgnored => Type == GitEntryType.Ignored;

    /// <summary>Gets whether the file has changes staged for the next commit.</summary>
    public bool HasStagedChanges =>
        Type is GitEntryType.Ordinary or GitEntryType.RenamedOrCopied && IndexState != '.';

    /// <summary>Gets whether the file has changes in the working tree that aren't staged.</summary>
    public bool HasUnstagedChanges =>
        Type == GitEntryType.Untracked
        || (Type is GitEntryType.Ordinary or GitEntryType.RenamedOrCopied && WorkTreeState != '.');

    /// <summary>Gets how the staged part of this change is shown.</summary>
    public GitDisplayStatus StagedStatus => IsConflicted ? GitDisplayStatus.Conflicted : FromCode(IndexState);

    /// <summary>Gets how the unstaged part of this change is shown.</summary>
    public GitDisplayStatus UnstagedStatus => Type switch
    {
        GitEntryType.Conflicted => GitDisplayStatus.Conflicted,
        GitEntryType.Untracked  => GitDisplayStatus.Untracked,
        GitEntryType.Ignored    => GitDisplayStatus.Ignored,
        _                       => FromCode(WorkTreeState),
    };

    /// <summary>
    /// Gets the single status that best describes the file overall - used for explorer
    /// decorations, where a file shows one letter whether its changes are staged or not.
    /// </summary>
    public GitDisplayStatus OverallStatus
    {
        get
        {
            var unstaged = UnstagedStatus;
            var staged   = StagedStatus;
            if (unstaged == GitDisplayStatus.None) return staged;
            if (staged == GitDisplayStatus.None) return unstaged;
            return (GitDisplayStatus)Math.Min((int)staged, (int)unstaged);
        }
    }

    /// <summary>
    /// Converts one of Git's single-letter change codes to how it's shown.
    /// </summary>
    /// <param name="code">The code from Git, such as <c>M</c> or <c>.</c>.</param>
    public static GitDisplayStatus FromCode(char code) => code switch
    {
        'M' or 'T' => GitDisplayStatus.Modified,
        'A'        => GitDisplayStatus.Added,
        'D'        => GitDisplayStatus.Deleted,
        'R'        => GitDisplayStatus.Renamed,
        'C'        => GitDisplayStatus.Copied,
        'U'        => GitDisplayStatus.Conflicted,
        _          => GitDisplayStatus.None,
    };

    /// <summary>
    /// Gets the letter shown next to a file with the given status, as in VS Code.
    /// </summary>
    /// <param name="status">The status to get a letter for.</param>
    public static string LetterFor(GitDisplayStatus status) => status switch
    {
        GitDisplayStatus.Conflicted => "!",
        GitDisplayStatus.Deleted    => "D",
        GitDisplayStatus.Modified   => "M",
        GitDisplayStatus.Renamed    => "R",
        GitDisplayStatus.Copied     => "C",
        GitDisplayStatus.Added      => "A",
        GitDisplayStatus.Untracked  => "U",
        _                           => string.Empty,
    };
}

/// <summary>
/// The current branch and its relationship to its upstream, from <c>git status --branch</c>.
/// </summary>
/// <param name="Head">The branch name, or null when HEAD is detached.</param>
/// <param name="CommitId">The full ID of the commit HEAD points at, or null before the first commit.</param>
/// <param name="Upstream">The upstream branch (for example <c>origin/main</c>), or null if none is set.</param>
/// <param name="Ahead">How many commits the branch has that its upstream doesn't.</param>
/// <param name="Behind">How many commits its upstream has that the branch doesn't.</param>
public sealed record GitBranchInfo(string? Head, string? CommitId, string? Upstream, int Ahead, int Behind)
{
    /// <summary>Gets whether HEAD points at a commit rather than a branch.</summary>
    public bool IsDetached => Head == null;

    /// <summary>Gets whether the branch has no commits yet.</summary>
    public bool IsUnborn => CommitId == null;

    /// <summary>
    /// Gets the text shown for the branch: its name, or the first 8 characters of the commit ID
    /// when HEAD is detached.
    /// </summary>
    public string DisplayName => Head ?? (CommitId is { Length: > 8 } id ? id[..8] : CommitId ?? "(no branch)");
}

/// <summary>
/// Everything one run of <c>git status</c> reports.
/// </summary>
/// <param name="Branch">The current branch.</param>
/// <param name="Changes">Every changed, untracked or conflicted file.</param>
public sealed record GitStatusSnapshot(GitBranchInfo Branch, IReadOnlyList<GitFileChange> Changes);

/// <summary>
/// The outcome of running git.exe.
/// </summary>
/// <param name="ExitCode">The process exit code.</param>
/// <param name="StdOut">Everything written to standard output.</param>
/// <param name="StdErr">Everything written to standard error.</param>
public sealed record GitResult(int ExitCode, string StdOut, string StdErr)
{
    /// <summary>Gets whether git.exe exited with code 0.</summary>
    public bool Success => ExitCode == 0;
}

/// <summary>
/// Thrown when a Git command fails.
/// </summary>
public sealed class GitCommandException : Exception
{
    #region Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="GitCommandException"/> class.
    /// </summary>
    /// <param name="command">The Git command that failed, such as <c>commit</c>.</param>
    /// <param name="exitCode">The exit code git.exe returned.</param>
    /// <param name="stdErr">What git.exe wrote to standard error.</param>
    public GitCommandException(string command, int exitCode, string stdErr)
        : base(BuildMessage(command, stdErr))
    {
        Command  = command;
        ExitCode = exitCode;
        StdErr   = stdErr;
    }

    #endregion

    #region Public Properties

    /// <summary>Gets the Git command that failed.</summary>
    public string Command { get; }

    /// <summary>Gets the exit code git.exe returned.</summary>
    public int ExitCode { get; }

    /// <summary>Gets what git.exe wrote to standard error.</summary>
    public string StdErr { get; }

    /// <summary>
    /// Gets whether Git refused to commit because no name and email are set up.
    /// </summary>
    public bool IsMissingIdentity =>
        StdErr.Contains("Please tell me who you are", StringComparison.OrdinalIgnoreCase)
        || StdErr.Contains("unable to auto-detect email address", StringComparison.OrdinalIgnoreCase)
        || StdErr.Contains("empty ident name", StringComparison.OrdinalIgnoreCase);

    #endregion

    #region Private Methods

    private static string BuildMessage(string command, string stdErr)
    {
        string detail = stdErr.Trim();
        return detail.Length == 0 ? $"git {command} failed." : detail;
    }

    #endregion
}

/// <summary>
/// Git refused to open a repository because its folder belongs to a different Windows account
/// ("dubious ownership"). Git does this to stop a repository planted by someone else from running
/// code through its configuration. The user can trust the folder, which adds it to Git's
/// <c>safe.directory</c> list.
/// </summary>
public sealed class GitUnsafeRepositoryException : Exception
{
    /// <summary>
    /// Initializes a new instance of the <see cref="GitUnsafeRepositoryException"/> class.
    /// </summary>
    /// <param name="repositoryPath">The repository folder, in the form Git reported it.</param>
    public GitUnsafeRepositoryException(string repositoryPath)
        : base($"Git won't open the repository at \"{repositoryPath}\" because the folder belongs to a different Windows account.")
    {
        RepositoryPath = repositoryPath;
    }

    /// <summary>
    /// Gets the repository folder in the form Git reported it (forward slashes), which is the
    /// value to add to <c>safe.directory</c>.
    /// </summary>
    public string RepositoryPath { get; }
}

/// <summary>
/// One entry in the repository's stash list.
/// </summary>
/// <param name="Index">Its position, 0 being the most recent: the n in <c>stash@{n}</c>.</param>
/// <param name="CommitId">The stash commit's full ID, which unlike the index doesn't change when other stashes are dropped.</param>
/// <param name="Branch">The branch it was made on, or null if Git didn't record one (detached HEAD, or an autostash).</param>
/// <param name="Message">Its message: the one given when stashing, or Git's "WIP on ..." description.</param>
/// <param name="Created">When it was made.</param>
public sealed record GitStash(int Index, string CommitId, string? Branch, string Message, DateTimeOffset Created)
{
    /// <summary>Gets the name Git's stash commands take, such as <c>stash@{0}</c>.</summary>
    public string Reference => $"stash@{{{Index}}}";
}

/// <summary>
/// One file a stash changes.
/// </summary>
/// <param name="Path">The file's path relative to the repository root, with forward slashes.</param>
/// <param name="Status">What the stash does to it: Modified, Added, Deleted or Untracked.</param>
public sealed record GitStashFile(string Path, GitDisplayStatus Status);

/// <summary>
/// Which changes a new stash takes.
/// </summary>
public enum GitStashMode
{
    /// <summary>Everything: staged, unstaged and untracked files.</summary>
    All,

    /// <summary>Only what's staged; unstaged and untracked changes stay.</summary>
    Staged,

    /// <summary>Unstaged and untracked changes; what's staged stays, ready to commit.</summary>
    Unstaged,
}

/// <summary>
/// A local or remote-tracking branch, from <see cref="GitRepository.GetBranchesAsync"/>.
/// </summary>
/// <param name="Name">The short name: <c>main</c> for a local branch, <c>origin/main</c> for a remote one.</param>
/// <param name="IsRemote">Whether it's a remote-tracking branch.</param>
/// <param name="CommitId">The abbreviated ID of the commit it points to.</param>
/// <param name="Subject">That commit's subject line.</param>
/// <param name="Committed">When that commit was made.</param>
/// <param name="Upstream">For a local branch, the remote branch it tracks, such as <c>origin/main</c>; otherwise null.</param>
/// <param name="IsCurrent">Whether it's the branch HEAD is on.</param>
public sealed record GitBranch(string Name, bool IsRemote, string CommitId, string Subject, DateTimeOffset Committed,
    string? Upstream, bool IsCurrent)
{
    /// <summary>
    /// Gets the local name a remote branch is checked out as - <c>feature/x</c> for
    /// <c>origin/feature/x</c> - or the name itself for a local branch.
    /// </summary>
    public string LocalName
    {
        get
        {
            if (!IsRemote) return Name;
            int slash = Name.IndexOf('/');
            return slash < 0 ? Name : Name[(slash + 1)..];
        }
    }

    /// <summary>Gets the remote's name for a remote branch, such as <c>origin</c>; otherwise null.</summary>
    public string? RemoteName
    {
        get
        {
            if (!IsRemote) return null;
            int slash = Name.IndexOf('/');
            return slash < 0 ? null : Name[..slash];
        }
    }
}

/// <summary>
/// How <see cref="GitRepository.MergeBranchAsync"/> ended.
/// </summary>
public enum GitMergeOutcome
{
    /// <summary>The branch was merged in: fast-forwarded, or with a merge commit.</summary>
    Merged,

    /// <summary>The current branch already had everything in the other branch; nothing changed.</summary>
    AlreadyUpToDate,

    /// <summary>The merge stopped with conflicts to resolve.</summary>
    Conflicts,
}

/// <summary>
/// One commit in a branch's history, from <see cref="GitRepository.GetLogAsync"/>.
/// </summary>
/// <param name="Id">The full commit ID.</param>
/// <param name="ShortId">The abbreviated ID Git shows.</param>
/// <param name="ParentIds">The parents' full IDs: none for the first commit, two or more for a merge.</param>
/// <param name="AuthorName">Who wrote it.</param>
/// <param name="AuthorEmail">Their email address.</param>
/// <param name="Authored">When it was written.</param>
/// <param name="Refs">Branches and tags pointing at it, such as <c>main</c>, <c>origin/main</c> or <c>tag: v1.0</c>.</param>
/// <param name="HeadBranch">The branch HEAD is on, if HEAD points at this commit; "HEAD" when detached here; otherwise null.</param>
/// <param name="Subject">The first line of its message.</param>
public sealed record GitCommit(string Id, string ShortId, IReadOnlyList<string> ParentIds, string AuthorName, string AuthorEmail,
    DateTimeOffset Authored, IReadOnlyList<string> Refs, string? HeadBranch, string Subject)
{
    /// <summary>Gets whether it's a merge commit (more than one parent).</summary>
    public bool IsMerge => ParentIds.Count > 1;
}

/// <summary>
/// One file a commit changes, compared with its first parent.
/// </summary>
/// <param name="Path">The file's path relative to the repository root, with forward slashes.</param>
/// <param name="Status">What the commit did to it: Added, Modified or Deleted.</param>
public sealed record GitCommitFile(string Path, GitDisplayStatus Status);

/// <summary>
/// One of the repository's remotes, as Git › Manage Remotes lists it.
/// </summary>
/// <param name="Name">The remote's name, such as <c>origin</c>.</param>
/// <param name="FetchUrl">Where Git fetches from.</param>
/// <param name="PushUrl">Where Git pushes to - normally the same as <paramref name="FetchUrl"/>.</param>
public sealed record GitRemote(string Name, string FetchUrl, string PushUrl)
{
    /// <summary>Gets whether pushes go somewhere other than fetches.</summary>
    public bool HasSeparatePushUrl => !string.Equals(FetchUrl, PushUrl, StringComparison.Ordinal);
}
