// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Threading;
using ReadyCode.C64U;
using ReadyCode.Git;

namespace ReadyCode.Models;

/// <summary>
/// Represents a single file or folder node in the folder explorer tree, with children loaded lazily.
/// </summary>
public class FileTreeItem : INotifyPropertyChanged
{
    #region Private Fields

    private bool _isExpanded;
    private bool _childrenLoaded;
    private bool _isDropTarget;
    private bool _isRenaming;

    #endregion

    #region Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="FileTreeItem"/> class for an existing file or folder.
    /// </summary>
    /// <param name="path">The full file system path.</param>
    /// <param name="isFolder">Whether the path is a folder.</param>
    public FileTreeItem(string path, bool isFolder)
    {
        FullPath = path;
        Name = Path.GetFileName(path);
        if (string.IsNullOrEmpty(Name)) Name = path;
        IsFolder = isFolder;
        Kind = FileClassifier.Classify(path, isFolder, () => File.ReadAllBytes(path));

        // Placeholder child so WPF shows the expand toggle arrow on folders and disk images.
        // LoadChildren() removes it on first expansion before WPF renders.
        if (isFolder || Kind.IsDiskImageKind())
            Children.Add(new FileTreeItem());
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="FileTreeItem"/> class for a "virtual" file
    /// that exists only inside a disk image (e.g. a .d64), backed by already-extracted bytes
    /// rather than a real path on disk.
    /// </summary>
    /// <param name="name">The file's name, as read from the disk image's directory.</param>
    /// <param name="content">The file's raw content, already extracted from the disk image.</param>
    /// <param name="kind">The file kind, used to pick its badge and whether it can be opened.</param>
    /// <param name="sourcePath">The full path of the disk image this file was read from.</param>
    public FileTreeItem(string name, byte[] content, C64UFileKind kind, string sourcePath)
    {
        FullPath = string.Empty;
        Name = name;
        IsFolder = false;
        Kind = kind;
        Content = content;
        SourcePath = sourcePath;
    }

    // Placeholder constructor used internally for the lazy-expansion child marker above.
    private FileTreeItem()
    {
        FullPath = string.Empty;
        Name = string.Empty;
        IsFolder = false;
        Kind = C64UFileKind.Other;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="FileTreeItem"/> class as a pending placeholder
    /// for an inline "new file" or "new folder" entry not yet created on disk.
    /// </summary>
    /// <param name="parentDirectory">The directory the new entry will be created in.</param>
    /// <param name="isFolder">Whether the pending entry is a folder.</param>
    /// <param name="isNewPending">Whether this is a pending placeholder. Always true for this overload.</param>
    public FileTreeItem(string parentDirectory, bool isFolder, bool isNewPending)
    {
        FullPath = parentDirectory;
        Name = string.Empty;
        IsFolder = isFolder;
        IsNew = isNewPending;
        Kind = isFolder ? C64UFileKind.Folder : C64UFileKind.Other;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="FileTreeItem"/> class as a pending placeholder
    /// for an inline "new disk image" entry not yet created on disk.
    /// </summary>
    /// <param name="parentDirectory">The directory the new entry will be created in.</param>
    /// <param name="isNewPending">Whether this is a pending placeholder. Always true for this overload.</param>
    /// <param name="kind">The disk image kind (<see cref="C64UFileKind.D64"/> or <see cref="C64UFileKind.D81"/>) to create.</param>
    public FileTreeItem(string parentDirectory, bool isNewPending, C64UFileKind kind)
    {
        FullPath = parentDirectory;
        Name = string.Empty;
        IsFolder = false;
        IsNew = isNewPending;
        Kind = kind;
    }

    #endregion

    #region Public Properties

    // Real names in a disk image are all capitals, so this can't be one.
    private const string EmptyDiskName = "(empty disk)";

    /// <summary>
    /// Gets the file or folder's display name.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Gets the full file system path.
    /// </summary>
    public string FullPath { get; }

    /// <summary>
    /// Gets whether this item represents a folder rather than a file.
    /// </summary>
    public bool IsFolder { get; }

    /// <summary>
    /// Gets the broad category of this item, used to pick its badge and (for disk images)
    /// whether it can be expanded.
    /// </summary>
    public C64UFileKind Kind { get; }

    /// <summary>
    /// Gets whether this is a Markdown file (.md or .markdown), which opens as plain text and
    /// shows an "MD" badge.
    /// </summary>
    public bool IsMarkdown => !IsFolder && Kind == C64UFileKind.Other
        && LanguageClassifier.Classify(FullPath) == EditorLanguage.PlainText;

    /// <summary>
    /// Gets the short type badge shown right-aligned next to this item's name (e.g. "D64",
    /// "PRG", "BAS", "ML", "MD"), or null for kinds that don't show one (folders and
    /// unrecognized file types).
    /// </summary>
    public string? Badge => Kind switch
    {
        C64UFileKind.D64 => "D64",
        C64UFileKind.D81 => "D81",
        C64UFileKind.Prg => "PRG",
        C64UFileKind.Bas => "BAS",
        C64UFileKind.Ml => "ML",
        C64UFileKind.Asm => "ASM",
        C64UFileKind.Other when IsMarkdown => "MD",
        _ => null,
    };

    /// <summary>
    /// Gets whether this file can be opened in the editor (BASIC source or a confirmed-BASIC
    /// tokenized program).
    /// </summary>
    public bool IsRunnable => Kind == C64UFileKind.Bas || Kind == C64UFileKind.Prg;

    /// <summary>
    /// Gets whether this file can be opened for viewing/editing (as text, tokenized BASIC, or
    /// a hex byte grid) - a broader check than <see cref="IsRunnable"/>, which additionally
    /// means "confirmed BASIC or source", not just "openable".
    /// </summary>
    public bool IsOpenable => Kind.IsOpenableKind();

    /// <summary>
    /// Gets whether this file is a disk image that can be browsed in place or authored.
    /// </summary>
    public bool IsDiskImage => Kind.IsDiskImageKind();

    /// <summary>
    /// Gets the Segoe MDL2 Assets glyph shown next to this item's name: a floppy disk glyph for
    /// disk images, a document glyph for other files, and a folder glyph for folders - the same
    /// glyphs used for the same file/folder types in the C64U Explorer.
    /// </summary>
    public string IconGlyph
    {
        get
        {
            if (IsFolder) return "";

            return Kind switch
            {
                C64UFileKind.D64 or C64UFileKind.D81 => "",
                _ => "",
            };
        }
    }

    /// <summary>
    /// Gets the raw content of this file if it's a "virtual" entry read from inside a disk
    /// image, or null for a real file on disk.
    /// </summary>
    public byte[]? Content { get; }

    /// <summary>
    /// Gets whether this item exists only inside a disk image rather than as a real file on
    /// disk - it has no <see cref="FullPath"/> and its content is already in memory.
    /// </summary>
    public bool IsVirtual => Content != null;

    /// <summary>
    /// Gets whether this is only the "(empty disk)" note shown inside a disk image with no files.
    /// </summary>
    public bool IsEmptyDiskNote => IsVirtual && Name == EmptyDiskName;

    /// <summary>
    /// Gets the full path of the disk image this file was read from, for a "virtual" entry, or
    /// null for a real file on disk.
    /// </summary>
    public string? SourcePath { get; }

    /// <summary>
    /// Gets the child items, populated lazily via <see cref="LoadChildren"/>.
    /// </summary>
    public ObservableCollection<FileTreeItem> Children { get; } = new();

    /// <summary>
    /// Gets whether this is a not-yet-created placeholder for an inline "new file" entry.
    /// While true, <see cref="FullPath"/> holds the parent directory rather than a file path.
    /// </summary>
    public bool IsNew { get; }

    /// <summary>
    /// Gets or sets whether the folder is expanded in the tree view.
    /// </summary>
    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (_isExpanded == value) return;
            _isExpanded = value;
            OnPropertyChanged();
            if (value && (IsFolder || Kind.IsDiskImageKind()) && !_childrenLoaded)
                LoadChildren();
        }
    }

    /// <summary>
    /// Gets or sets whether this item is currently the target of a drag-and-drop operation.
    /// </summary>
    public bool IsDropTarget
    {
        get => _isDropTarget;
        set
        {
            if (_isDropTarget == value) return;
            _isDropTarget = value;
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Gets or sets the Git decorations every explorer item reads its <see cref="GitStatus"/>
    /// from. Shared rather than stored per item because folder children are created lazily as
    /// they're expanded - a new item picks up the current decoration without anyone having to
    /// find it. Set by the main window after each <c>git status</c>, followed by
    /// <see cref="RefreshGitStatus"/> on the loaded tree.
    /// </summary>
    public static GitDecorationMap GitDecorations { get; set; } = GitDecorationMap.Empty;

    /// <summary>
    /// Gets or sets whether ".git" entries are left out of the tree (see
    /// <see cref="Settings.AppSettings.GitHideGitFolder"/>). Shared, like
    /// <see cref="GitDecorations"/>, because children are listed lazily.
    /// </summary>
    public static bool HideGitFolders { get; set; } = true;

    /// <summary>
    /// Gets whether a file or folder is left out of the Explorer. A ".git" entry is usually a
    /// folder, but in a worktree or submodule it's a file pointing elsewhere - both are hidden.
    /// </summary>
    /// <param name="path">The entry's full path.</param>
    public static bool IsHiddenEntry(string path) =>
        HideGitFolders && string.Equals(Path.GetFileName(path), ".git", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Gets this item's Git status for the explorer decoration - for a folder, the most important
    /// status of anything inside it. Always <see cref="GitDisplayStatus.None"/> for entries inside
    /// a disk image.
    /// </summary>
    public GitDisplayStatus GitStatus => IsVirtual ? GitDisplayStatus.None : GitDecorations.Get(FullPath, IsFolder);

    /// <summary>
    /// Gets the letter shown at the right of the item for its <see cref="GitStatus"/> - "M", "U"
    /// and so on for a file, or a dot for a folder containing changes.
    /// </summary>
    public string GitLetter
    {
        get
        {
            var status = GitStatus;
            if (status == GitDisplayStatus.None) return string.Empty;
            return IsFolder ? "•" : GitFileChange.LetterFor(status);
        }
    }

    /// <summary>
    /// Re-reads <see cref="GitStatus"/> from <see cref="GitDecorations"/> for this item and every
    /// loaded item below it.
    /// </summary>
    public void RefreshGitStatus()
    {
        OnPropertyChanged(nameof(GitStatus));
        OnPropertyChanged(nameof(GitLetter));
        foreach (var child in Children)
            child.RefreshGitStatus();
    }

    /// <summary>
    /// Gets or sets whether this item is currently being renamed inline.
    /// </summary>
    public bool IsRenaming
    {
        get => _isRenaming;
        set
        {
            if (_isRenaming == value) return;
            _isRenaming = value;
            OnPropertyChanged();
        }
    }

    #endregion

    #region Public Methods

    /// <summary>
    /// Loads this folder's child files and folders from disk, or - for a disk image - the files
    /// stored inside it, replacing any existing children.
    /// </summary>
    public void LoadChildren()
    {
        if (_childrenLoaded) return;
        _childrenLoaded = true;

        if (Kind.IsDiskImageKind())
        {
            // Deferred rather than mutating Children synchronously here: this runs from
            // IsExpanded's setter, in the same call stack as the property-changed notification
            // that just told WPF's TreeView to start expanding - clearing/repopulating Children
            // immediately races that in-flight container generation. This was never exercised by
            // Stage 1's testing (always a real, non-empty disk); an empty one - going from the
            // placeholder's 1 item straight to 0 - is what actually triggers it. Posting at
            // Background priority lets that pass finish first.
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, () =>
            {
                Children.Clear();
                try
                {
                    var diskBytes = File.ReadAllBytes(FullPath);
                    var entries = DiskImage.ForKind(Kind).ReadDirectory(diskBytes);
                    foreach (var entry in entries)
                        Children.Add(new FileTreeItem(entry.Name, entry.Content, entry.Kind, FullPath));

                    // Never leave Children empty after a successful load - an empty disk is a
                    // real, valid case (freshly created, or emptied out via Delete), and the
                    // expand-to-zero-items transition is exactly what's suspected to wedge the
                    // TreeView above.
                    if (Children.Count == 0)
                        Children.Add(new FileTreeItem(EmptyDiskName, [], C64UFileKind.Other, FullPath));
                }
                catch
                {
                    // Read/parse failed (not a standard image, locked file, etc.).
                    _childrenLoaded = false;
                    Children.Clear();
                }
            });
            return;
        }

        try
        {
            var desired = new List<FileTreeItem>();
            foreach (string dir in Directory.GetDirectories(FullPath)
                                            .Where(d => !IsHiddenEntry(d))
                                            .OrderBy(d => Path.GetFileName(d), StringComparer.OrdinalIgnoreCase))
                desired.Add(new FileTreeItem(dir, true));

            foreach (string file in Directory.GetFiles(FullPath)
                                             .Where(f => !IsHiddenEntry(f))
                                             .OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase))
                desired.Add(new FileTreeItem(file, false));

            // Diffed rather than Clear()+repopulated: a refresh that only actually changed one
            // entry shouldn't force every other row to lose its expanded/rename/drop-target
            // state and re-virtualize in the bound TreeView. Real entries are always keyed by
            // FullPath here, which is stable across a refresh regardless of content changes.
            ObservableCollectionDiffUtil.Apply(Children, desired, c => c.FullPath);
        }
        catch
        {
            Children.Clear(); // Access denied, path too long, etc.
        }
    }

    /// <summary>
    /// Reloads this folder's children from disk, preserving the expanded state of any child folders.
    /// </summary>
    public void RefreshChildren()
    {
        if (!_childrenLoaded) return;
        var expandedPaths = Children
            .Where(c => c.IsFolder && c.IsExpanded)
            .Select(c => c.FullPath)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        _childrenLoaded = false;
        LoadChildren();
        foreach (var child in Children.Where(c => c.IsFolder && expandedPaths.Contains(c.FullPath)))
            child.IsExpanded = true;
    }

    /// <summary>
    /// Collapses this item and all of its descendants.
    /// </summary>
    public void CollapseAll()
    {
        IsExpanded = false;
        foreach (var child in Children)
            child.CollapseAll();
    }

    #endregion

    #region Interface Implementations

    /// <summary>
    /// Occurs when a property value changes.
    /// </summary>
    public event PropertyChangedEventHandler? PropertyChanged;

    #endregion

    #region Private Methods

    private void OnPropertyChanged([CallerMemberName] string? p = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(p));

    #endregion
}
