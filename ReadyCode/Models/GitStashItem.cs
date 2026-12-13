// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using ReadyCode.Git;

namespace ReadyCode.Models;

/// <summary>
/// The Stashes section at the bottom of the Source Control panel.
/// </summary>
public sealed class GitStashGroup : INotifyPropertyChanged
{
    #region Private Fields

    private bool _isExpanded = true;

    #endregion

    #region Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="GitStashGroup"/> class.
    /// </summary>
    public GitStashGroup()
    {
        Items.CollectionChanged += (_, _) => OnPropertyChanged(nameof(Count));
    }

    #endregion

    #region Public Properties

    /// <summary>Gets the section heading.</summary>
    public string Title => "Stashes";

    /// <summary>Gets the stashes, most recent first.</summary>
    public ObservableCollection<GitStashItem> Items { get; } = [];

    /// <summary>Gets how many stashes there are.</summary>
    public int Count => Items.Count;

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
/// One stash in the Stashes section, which expands to the files it changes.
/// </summary>
public sealed class GitStashItem : INotifyPropertyChanged
{
    #region Private Fields

    private GitStash _stash;
    private bool _isExpanded;

    #endregion

    #region Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="GitStashItem"/> class.
    /// </summary>
    /// <param name="stash">The stash Git reported.</param>
    /// <param name="files">The files it changes.</param>
    public GitStashItem(GitStash stash, IEnumerable<GitStashFile> files)
    {
        _stash = stash;
        foreach (var file in files)
            Files.Add(new GitStashFileItem(this, file));
    }

    #endregion

    #region Public Properties

    /// <summary>
    /// Gets or sets the stash. Only its index changes over time (when a newer stash is dropped);
    /// its commit, and so its files, stay the same.
    /// </summary>
    public GitStash Stash
    {
        get => _stash;
        set
        {
            if (_stash == value) return;
            _stash = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Message));
            OnPropertyChanged(nameof(Detail));
            OnPropertyChanged(nameof(ToolTip));
        }
    }

    /// <summary>Gets the files the stash changes.</summary>
    public ObservableCollection<GitStashFileItem> Files { get; } = [];

    /// <summary>Gets the stash's message.</summary>
    public string Message => _stash.Message;

    /// <summary>Gets the dimmed text after the message: the stash's name and how old it is.</summary>
    public string Detail => $"{_stash.Reference} • {Age(_stash.Created, DateTimeOffset.Now)}";

    /// <summary>Gets the row's tooltip.</summary>
    public string ToolTip
    {
        get
        {
            string where = _stash.Branch != null ? $" on {_stash.Branch}" : string.Empty;
            string count = Files.Count == 1 ? "1 file" : $"{Files.Count} files";
            return $"{_stash.Message}\n{_stash.Reference}{where}, {_stash.Created.LocalDateTime:g} • {count}";
        }
    }

    /// <summary>Gets a key that's stable across refreshes: the stash's commit.</summary>
    public string Key => _stash.CommitId;

    /// <summary>Gets or sets whether the stash's files are shown.</summary>
    public bool IsExpanded
    {
        get => _isExpanded;
        set { if (_isExpanded == value) return; _isExpanded = value; OnPropertyChanged(); }
    }

    #endregion

    #region Public Methods

    /// <summary>
    /// Describes how long ago something happened, in the short form VS Code uses ("5 mins ago").
    /// </summary>
    /// <param name="when">When it happened.</param>
    /// <param name="now">The current time.</param>
    public static string Age(DateTimeOffset when, DateTimeOffset now)
    {
        var age = now - when;
        static string Plural(int n, string unit) => n == 1 ? $"1 {unit} ago" : $"{n} {unit}s ago";

        if (age.TotalMinutes < 1) return "just now";
        if (age.TotalHours < 1)   return Plural((int)age.TotalMinutes, "min");
        if (age.TotalDays < 1)    return Plural((int)age.TotalHours, "hr");
        if (age.TotalDays < 7)    return Plural((int)age.TotalDays, "day");
        if (age.TotalDays < 30)   return Plural((int)(age.TotalDays / 7), "wk");
        if (age.TotalDays < 365)  return Plural((int)(age.TotalDays / 30), "mo");
        return Plural((int)(age.TotalDays / 365), "yr");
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
/// One file under a stash in the Stashes section.
/// </summary>
public sealed class GitStashFileItem
{
    #region Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="GitStashFileItem"/> class.
    /// </summary>
    /// <param name="owner">The stash the file is in.</param>
    /// <param name="file">The file.</param>
    public GitStashFileItem(GitStashItem owner, GitStashFile file)
    {
        Owner = owner;
        File  = file;
    }

    #endregion

    #region Public Properties

    /// <summary>Gets the stash the file is in.</summary>
    public GitStashItem Owner { get; }

    /// <summary>Gets the file.</summary>
    public GitStashFile File { get; }

    /// <summary>Gets what the stash does to the file.</summary>
    public GitDisplayStatus Status => File.Status;

    /// <summary>Gets the status letter shown at the right of the row.</summary>
    public string Letter => GitFileChange.LetterFor(Status);

    /// <summary>Gets the file name.</summary>
    public string FileName => Path.GetFileName(File.Path.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>Gets the folder shown dimmed after the name.</summary>
    public string FolderText => Path.GetDirectoryName(File.Path.Replace('/', Path.DirectorySeparatorChar)) ?? string.Empty;

    /// <summary>Gets the row's tooltip.</summary>
    public string ToolTip => $"{File.Path} • {Status}";

    #endregion
}
