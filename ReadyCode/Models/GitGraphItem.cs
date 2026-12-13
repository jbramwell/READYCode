// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.ComponentModel;
using System.Runtime.CompilerServices;
using ReadyCode.Git;

namespace ReadyCode.Models;

/// <summary>What a branch or tag label on a Graph row refers to.</summary>
public enum GitGraphRefKind
{
    /// <summary>The branch that's checked out.</summary>
    Head,

    /// <summary>Another local branch.</summary>
    Branch,

    /// <summary>A remote-tracking branch, such as <c>origin/main</c>.</summary>
    Remote,

    /// <summary>A tag.</summary>
    Tag,
}

/// <summary>
/// A branch or tag label on a Graph row.
/// </summary>
/// <param name="Name">The label.</param>
/// <param name="Kind">What it refers to.</param>
public sealed record GitGraphRef(string Name, GitGraphRefKind Kind)
{
    /// <summary>Gets the Segoe MDL2 Assets glyph shown before the name.</summary>
    public string Glyph => Kind switch
    {
        GitGraphRefKind.Remote => "",   // cloud
        GitGraphRefKind.Tag    => "",   // tag
        _                      => string.Empty,
    };
}

/// <summary>
/// One commit row in the Source Control panel's Graph. Clicking it lists the files it changed
/// beneath it.
/// </summary>
public sealed class GitGraphCommitItem : INotifyPropertyChanged
{
    #region Private Fields

    private bool _isExpanded;

    #endregion

    #region Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="GitGraphCommitItem"/> class.
    /// </summary>
    /// <param name="commit">The commit.</param>
    /// <param name="row">How to draw its part of the graph.</param>
    /// <param name="localBranches">The repository's local branch names, to tell them from remote ones.</param>
    /// <param name="now">The time ages are measured from.</param>
    public GitGraphCommitItem(GitCommit commit, GitGraphRow row, ISet<string> localBranches, DateTimeOffset now)
    {
        Commit = commit;
        Row = row;
        Refs = commit.Refs.Select(r => ToRef(r, commit.HeadBranch, localBranches)).ToList();

        string date = commit.Authored == DateTimeOffset.MinValue ? string.Empty
            : $"{commit.Authored.ToLocalTime():f} ({GitStashItem.Age(commit.Authored, now)})";
        ToolTip = $"{commit.AuthorName} <{commit.AuthorEmail}>\n{date}\n\n{commit.Subject}\n\n{commit.ShortId}" +
            (Refs.Count > 0 ? $"  •  {string.Join(", ", Refs.Select(r => r.Name))}" : string.Empty);
    }

    #endregion

    #region Public Properties

    /// <summary>Gets the commit.</summary>
    public GitCommit Commit { get; }

    /// <summary>Gets how to draw the commit's part of the graph.</summary>
    public GitGraphRow Row { get; }

    /// <summary>Gets the branch and tag labels, the checked-out branch first.</summary>
    public IReadOnlyList<GitGraphRef> Refs { get; }

    /// <summary>Gets whether the checked-out commit is this one (shown in bold).</summary>
    public bool IsHead => Commit.HeadBranch != null;

    /// <summary>Gets the hover text.</summary>
    public string ToolTip { get; }

    /// <summary>Gets or sets whether the commit's files are listed beneath it.</summary>
    public bool IsExpanded
    {
        get => _isExpanded;
        set { if (_isExpanded == value) return; _isExpanded = value; OnPropertyChanged(); }
    }

    #endregion

    #region Interface Implementations

    /// <summary>Occurs when a property value changes.</summary>
    public event PropertyChangedEventHandler? PropertyChanged;

    #endregion

    #region Private Methods

    private static GitGraphRef ToRef(string decoration, string? head, ISet<string> localBranches)
    {
        if (decoration.StartsWith("tag: ", StringComparison.Ordinal))
            return new GitGraphRef(decoration["tag: ".Length..], GitGraphRefKind.Tag);
        if (decoration == head)
            return new GitGraphRef(decoration, GitGraphRefKind.Head);
        return new GitGraphRef(decoration, localBranches.Contains(decoration) ? GitGraphRefKind.Branch : GitGraphRefKind.Remote);
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    #endregion
}

/// <summary>
/// A file changed by a commit, listed beneath its expanded commit row. Clicking it opens the
/// file's diff for that commit.
/// </summary>
public sealed class GitGraphFileItem
{
    #region Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="GitGraphFileItem"/> class.
    /// </summary>
    /// <param name="owner">The commit row it's listed under.</param>
    /// <param name="file">The file.</param>
    public GitGraphFileItem(GitGraphCommitItem owner, GitCommitFile file)
    {
        Owner = owner;
        File = file;
        int slash = file.Path.LastIndexOf('/');
        FileName = slash < 0 ? file.Path : file.Path[(slash + 1)..];
        Folder = slash < 0 ? string.Empty : file.Path[..slash].Replace('/', '\\');
        Letter = file.Status switch
        {
            GitDisplayStatus.Added   => "A",
            GitDisplayStatus.Deleted => "D",
            _                        => "M",
        };
    }

    #endregion

    #region Public Properties

    /// <summary>Gets the commit row it's listed under.</summary>
    public GitGraphCommitItem Owner { get; }

    /// <summary>Gets the file.</summary>
    public GitCommitFile File { get; }

    /// <summary>Gets the file's name.</summary>
    public string FileName { get; }

    /// <summary>Gets the folder it's in, shown dimmed after the name.</summary>
    public string Folder { get; }

    /// <summary>Gets the status letter: A, M or D.</summary>
    public string Letter { get; }

    /// <summary>Gets the lanes to draw straight down beside the file, continuing the commit's graph.</summary>
    public IReadOnlyList<GitGraphLane> Lanes => Owner.Row.LanesBelow;

    /// <summary>Gets how many lane columns the file row needs, matching its commit's.</summary>
    public int Width => Owner.Row.Width;

    #endregion
}

/// <summary>
/// A message row in the Graph: "Load More Commits...", "Reading files...", or why the graph
/// or a commit's files couldn't be read.
/// </summary>
/// <param name="Text">The text shown.</param>
/// <param name="IsLoadMore">Whether clicking it reads more commits.</param>
/// <param name="Owner">For a row under an expanded commit, that commit; otherwise null.</param>
public sealed record GitGraphMessageItem(string Text, bool IsLoadMore, GitGraphCommitItem? Owner = null)
{
    /// <summary>Gets the lanes to draw beside a row under an expanded commit.</summary>
    public IReadOnlyList<GitGraphLane> Lanes => Owner?.Row.LanesBelow ?? [];

    /// <summary>Gets how many lane columns the row needs.</summary>
    public int Width => Owner?.Row.Width ?? 0;
}
