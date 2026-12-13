// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using DiffPlex;
using DiffPlex.Chunkers;

namespace ReadyCode.Git;

/// <summary>
/// What happened to a run of lines, as the editor's change gutter shows it.
/// </summary>
public enum GitLineChangeKind
{
    /// <summary>New lines (a green bar).</summary>
    Added,

    /// <summary>Changed lines (a blue bar).</summary>
    Modified,

    /// <summary>Lines removed here (a red triangle between two lines).</summary>
    Deleted,
}

/// <summary>
/// One run of changed lines in the editor.
/// </summary>
/// <param name="Kind">What happened.</param>
/// <param name="StartLine">
/// The first line (1-based) for Added and Modified. For Deleted, the line the removed lines
/// came after - 0 when they were at the very top.
/// </param>
/// <param name="LineCount">How many lines are marked (Added and Modified), or were removed (Deleted).</param>
public sealed record GitLineChange(GitLineChangeKind Kind, int StartLine, int LineCount)
{
    /// <summary>
    /// Gets whether this change is shown on a line: a bar covering it, or a deletion marker at
    /// its bottom edge.
    /// </summary>
    /// <param name="line">The 1-based line.</param>
    public bool Covers(int line) => Kind == GitLineChangeKind.Deleted
        ? line == Math.Max(1, StartLine)
        : line >= StartLine && line < StartLine + LineCount;
}

/// <summary>
/// Works out the editor's change gutter: which lines of the text being edited are new, changed,
/// or have had lines removed, compared with the version Git has (the staged one, as VS Code's
/// gutter uses).
/// </summary>
public static class GitLineChanges
{
    #region Public Methods

    /// <summary>
    /// Compares two versions of a file line by line. Line endings don't matter.
    /// </summary>
    /// <param name="original">The version Git has.</param>
    /// <param name="current">The text in the editor.</param>
    /// <returns>The changed runs, top to bottom.</returns>
    public static IReadOnlyList<GitLineChange> Compute(string original, string current)
    {
        original = Normalize(original);
        current  = Normalize(current);
        if (original == current) return [];

        var result = Differ.Instance.CreateDiffs(original, current, ignoreWhiteSpace: false, ignoreCase: false, LineChunker.Instance);
        var changes = new List<GitLineChange>();
        foreach (var block in result.DiffBlocks)
        {
            // Lines in the editor are numbered from 1; DiffPlex counts from 0.
            int firstLine = block.InsertStartB + 1;
            if (block.InsertCountB == 0)
                changes.Add(new GitLineChange(GitLineChangeKind.Deleted, block.InsertStartB, block.DeleteCountA));
            else if (block.DeleteCountA == 0)
                changes.Add(new GitLineChange(GitLineChangeKind.Added, firstLine, block.InsertCountB));
            else
                changes.Add(new GitLineChange(GitLineChangeKind.Modified, firstLine, block.InsertCountB));
        }
        return changes;
    }

    #endregion

    #region Private Methods

    private static string Normalize(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n');

    #endregion
}
