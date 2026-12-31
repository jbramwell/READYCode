// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace ReadyCode.Debugger;

/// <summary>
/// A single BASIC line breakpoint, identified by source file and BASIC line number (not a memory
/// address or document line - both of those can shift as the file is edited or retargeted).
/// </summary>
public sealed class Breakpoint : INotifyPropertyChanged
{
    #region Private Fields

    private bool _isEnabled = true;

    #endregion

    #region Public Properties

    /// <summary>
    /// Gets the path of the file this breakpoint belongs to.
    /// </summary>
    public required string FilePath { get; init; }

    /// <summary>
    /// Gets the BASIC line number this breakpoint halts execution at.
    /// </summary>
    public required ushort LineNumber { get; init; }

    /// <summary>
    /// Gets or sets whether this breakpoint is currently active.
    /// </summary>
    public bool IsEnabled
    {
        get => _isEnabled;
        set
        {
            if (_isEnabled == value) return;
            _isEnabled = value;
            OnPropertyChanged();
        }
    }

    #endregion

    #region Interface Implementations

    /// <summary>
    /// Occurs when <see cref="IsEnabled"/> changes, so a bound Breakpoints panel row can refresh
    /// its checkbox without the host needing to rebuild the whole list.
    /// </summary>
    public event PropertyChangedEventHandler? PropertyChanged;

    #endregion

    #region Private Methods

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    #endregion
}

/// <summary>
/// Holds every breakpoint set across the currently open project, independent of which files are
/// open in tabs right now - breakpoints are per-file, not per-tab, so they survive a tab being
/// closed and reopened within the same session. Persistence across app restarts is handled
/// separately (app-level storage, not this in-memory store).
/// </summary>
public sealed class BreakpointStore
{
    #region Private Fields

    private readonly ObservableCollection<Breakpoint> _breakpoints = new();

    // Keyed lookup mirroring _breakpoints, so Find/Toggle/Remove/SetEnabled don't linear-scan
    // (Toggle/Remove/SetEnabled each called Find, doubling the scan). Kept in sync by every
    // method that adds/removes from _breakpoints - there's no other way to mutate it, since
    // Breakpoints exposes the same ObservableCollection instance but nothing outside this class
    // adds/removes from it directly. File paths are folded to uppercase-invariant in the key to
    // match IsSameFile's OrdinalIgnoreCase comparison.
    private readonly Dictionary<(string FilePath, ushort LineNumber), Breakpoint> _index = new();

    #endregion

    #region Public Properties

    /// <summary>
    /// Gets every breakpoint currently set, across all files - an <see cref="ObservableCollection{T}"/>
    /// so a bound Breakpoints panel updates itself as breakpoints are added/removed.
    /// </summary>
    public ObservableCollection<Breakpoint> Breakpoints => _breakpoints;

    #endregion

    #region Public Methods

    /// <summary>
    /// Gets the breakpoint at the given file/line, or null if none is set there.
    /// </summary>
    public Breakpoint? Find(string filePath, ushort lineNumber) =>
        _index.TryGetValue(KeyFor(filePath, lineNumber), out var breakpoint) ? breakpoint : null;

    /// <summary>
    /// Gets the BASIC line numbers with an enabled breakpoint in the given file.
    /// </summary>
    public IEnumerable<ushort> EnabledLinesFor(string filePath) =>
        _breakpoints.Where(b => IsSameFile(b.FilePath, filePath) && b.IsEnabled).Select(b => b.LineNumber);

    /// <summary>
    /// Gets the BASIC line numbers with a disabled breakpoint in the given file.
    /// </summary>
    public IEnumerable<ushort> DisabledLinesFor(string filePath) =>
        _breakpoints.Where(b => IsSameFile(b.FilePath, filePath) && !b.IsEnabled).Select(b => b.LineNumber);

    /// <summary>
    /// Finds the nearest breakpoint after or before a document line, enabled or not. After the
    /// last breakpoint it wraps around to the first, and the other way around.
    /// </summary>
    /// <param name="filePath">The file to look in.</param>
    /// <param name="basicLineToDocumentLine">Where each of the file's BASIC lines is in the document.</param>
    /// <param name="currentDocumentLine">The document line to start from.</param>
    /// <param name="forward">True for the next breakpoint, false for the previous one.</param>
    /// <returns>
    /// The breakpoint's document line, or null if the file has no breakpoints on existing lines.
    /// </returns>
    public int? FindAdjacentDocumentLine(
        string filePath, IReadOnlyDictionary<ushort, int> basicLineToDocumentLine, int currentDocumentLine, bool forward)
    {
        var lines = _breakpoints
            .Where(b => IsSameFile(b.FilePath, filePath) && basicLineToDocumentLine.ContainsKey(b.LineNumber))
            .Select(b => basicLineToDocumentLine[b.LineNumber])
            .Order()
            .ToList();
        if (lines.Count == 0) return null;

        return forward
            ? lines.Where(l => l > currentDocumentLine).Append(lines[0]).First()
            : lines.Where(l => l < currentDocumentLine).Prepend(lines[^1]).Last();
    }

    /// <summary>
    /// Adds a new enabled breakpoint if none exists at the given file/line, or removes it if one
    /// already does - the gutter-click behavior (click to set, click again to remove).
    /// </summary>
    /// <returns>The breakpoint that was added, or null if one was removed instead.</returns>
    public Breakpoint? Toggle(string filePath, ushort lineNumber)
    {
        var key = KeyFor(filePath, lineNumber);
        if (_index.TryGetValue(key, out var existing))
        {
            _breakpoints.Remove(existing);
            _index.Remove(key);
            return null;
        }

        var breakpoint = new Breakpoint { FilePath = filePath, LineNumber = lineNumber };
        _breakpoints.Add(breakpoint);
        _index.Add(key, breakpoint);
        return breakpoint;
    }

    /// <summary>
    /// Removes the breakpoint at the given file/line, if one exists.
    /// </summary>
    public void Remove(string filePath, ushort lineNumber)
    {
        var key = KeyFor(filePath, lineNumber);
        if (_index.TryGetValue(key, out var existing))
        {
            _breakpoints.Remove(existing);
            _index.Remove(key);
        }
    }

    /// <summary>
    /// Enables or disables the breakpoint at the given file/line, if one exists.
    /// </summary>
    public void SetEnabled(string filePath, ushort lineNumber, bool enabled)
    {
        var existing = Find(filePath, lineNumber);
        if (existing != null)
            existing.IsEnabled = enabled;
    }

    /// <summary>
    /// Removes every breakpoint, across all files.
    /// </summary>
    public void Clear()
    {
        _breakpoints.Clear();
        _index.Clear();
    }

    /// <summary>
    /// Replaces every breakpoint with the given set - used to load a project's breakpoints from
    /// persisted app-level storage, wholesale, rather than toggling them in one at a time.
    /// </summary>
    public void ReplaceAll(IEnumerable<Breakpoint> breakpoints)
    {
        _breakpoints.Clear();
        _index.Clear();
        foreach (var breakpoint in breakpoints)
        {
            _breakpoints.Add(breakpoint);
            _index[KeyFor(breakpoint.FilePath, breakpoint.LineNumber)] = breakpoint;
        }
    }

    #endregion

    #region Private Methods

    private static bool IsSameFile(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static (string, ushort) KeyFor(string filePath, ushort lineNumber) =>
        (filePath.ToUpperInvariant(), lineNumber);

    #endregion
}
