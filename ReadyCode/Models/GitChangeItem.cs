// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using ReadyCode.Git;

namespace ReadyCode.Models;

/// <summary>
/// Which section of the Source Control panel a change is listed in.
/// </summary>
public enum GitChangeGroupKind
{
    /// <summary>Files with unresolved merge conflicts.</summary>
    Merge,

    /// <summary>Changes staged for the next commit.</summary>
    Staged,

    /// <summary>Changes in the working tree that aren't staged.</summary>
    Changes,
}

/// <summary>
/// One collapsible section of the Source Control panel ("Staged Changes", "Changes", ...).
/// </summary>
public sealed class GitChangeGroup : INotifyPropertyChanged
{
    #region Private Fields

    private bool _isExpanded = true;

    #endregion

    #region Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="GitChangeGroup"/> class.
    /// </summary>
    /// <param name="kind">Which section this is.</param>
    public GitChangeGroup(GitChangeGroupKind kind)
    {
        Kind = kind;
        Items.CollectionChanged += (_, _) => OnPropertyChanged(nameof(Count));
    }

    #endregion

    #region Public Properties

    /// <summary>Gets which section this is.</summary>
    public GitChangeGroupKind Kind { get; }

    /// <summary>Gets the section heading.</summary>
    public string Title => Kind switch
    {
        GitChangeGroupKind.Merge  => "Merge Changes",
        GitChangeGroupKind.Staged => "Staged Changes",
        _                         => "Changes",
    };

    /// <summary>Gets the files listed in this section.</summary>
    public ObservableCollection<GitChangeItem> Items { get; } = [];

    /// <summary>Gets how many files are listed.</summary>
    public int Count => Items.Count;

    /// <summary>Gets whether this is the Staged Changes section.</summary>
    public bool IsStaged => Kind == GitChangeGroupKind.Staged;

    /// <summary>Gets or sets whether the section is expanded.</summary>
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

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    #endregion
}

/// <summary>
/// One file row in the Source Control panel.
/// </summary>
public sealed class GitChangeItem
{
    #region Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="GitChangeItem"/> class.
    /// </summary>
    /// <param name="change">The change Git reported.</param>
    /// <param name="group">Which section the row is in.</param>
    /// <param name="fullPath">The file's full path on disk.</param>
    public GitChangeItem(GitFileChange change, GitChangeGroupKind group, string fullPath)
    {
        Change   = change;
        Group    = group;
        FullPath = fullPath;
        Status   = group switch
        {
            GitChangeGroupKind.Merge  => GitDisplayStatus.Conflicted,
            GitChangeGroupKind.Staged => change.StagedStatus,
            _                         => change.UnstagedStatus,
        };
    }

    #endregion

    #region Public Properties

    /// <summary>Gets the change Git reported.</summary>
    public GitFileChange Change { get; }

    /// <summary>Gets which section the row is in.</summary>
    public GitChangeGroupKind Group { get; }

    /// <summary>Gets the file's full path on disk.</summary>
    public string FullPath { get; }

    /// <summary>Gets the file's path relative to the repository root, with forward slashes.</summary>
    public string RelativePath => Change.Path;

    /// <summary>Gets how this row's change is shown.</summary>
    public GitDisplayStatus Status { get; }

    /// <summary>Gets the status letter shown at the right of the row.</summary>
    public string Letter => GitFileChange.LetterFor(Status);

    /// <summary>Gets the file name.</summary>
    public string FileName => Path.GetFileName(Change.Path.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>
    /// Gets the folder shown dimmed after the name - the folder the file is in, or for a rename,
    /// where it came from.
    /// </summary>
    public string FolderText
    {
        get
        {
            string folder = Path.GetDirectoryName(Change.Path.Replace('/', Path.DirectorySeparatorChar)) ?? string.Empty;
            return Change.OriginalPath != null && Status == GitDisplayStatus.Renamed
                ? $"← {Change.OriginalPath}"
                : folder;
        }
    }

    /// <summary>Gets the row's tooltip: the full relative path and what happened to it.</summary>
    public string ToolTip => $"{Change.Path} • {Status}";

    /// <summary>Gets whether the file is deleted, so there's nothing on disk to open.</summary>
    public bool IsDeleted => Status == GitDisplayStatus.Deleted;

    /// <summary>
    /// Gets a key that's stable across refreshes, so the list is updated in place rather than
    /// rebuilt - keeping the scroll position and selection.
    /// </summary>
    public string Key => $"{Group}|{Status}|{Change.Path}";

    #endregion
}
