// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using ReadyCode.Git;
using Xunit;

namespace ReadyCode.Tests;

/// <summary>
/// The editor's change gutter: which lines are marked new, changed or removed.
/// </summary>
public class GitLineChangesTests
{
    #region Private Fields

    private const string Original = "10 PRINT \"HI\"\n20 GOTO 10\n30 END\n";

    #endregion

    #region Public Methods

    [Fact]
    public void Compute_Unchanged_NoMarkers()
    {
        Assert.Empty(GitLineChanges.Compute(Original, Original));
    }

    [Fact]
    public void Compute_LineEndingsOnly_NoMarkers()
    {
        Assert.Empty(GitLineChanges.Compute(Original, Original.Replace("\n", "\r\n")));
    }

    [Fact]
    public void Compute_ChangedLine_IsModified()
    {
        var changes = GitLineChanges.Compute(Original, "10 PRINT \"HI\"\n20 GOTO 30\n30 END\n");

        Assert.Equal([new GitLineChange(GitLineChangeKind.Modified, 2, 1)], changes);
    }

    [Fact]
    public void Compute_InsertedLines_AreAdded()
    {
        var changes = GitLineChanges.Compute(Original, "10 PRINT \"HI\"\n15 POKE 53280,0\n16 POKE 53281,0\n20 GOTO 10\n30 END\n");

        Assert.Equal([new GitLineChange(GitLineChangeKind.Added, 2, 2)], changes);
    }

    [Fact]
    public void Compute_RemovedLine_IsDeletedAfterThePreviousLine()
    {
        var changes = GitLineChanges.Compute(Original, "10 PRINT \"HI\"\n30 END\n");

        var change = Assert.Single(changes);
        Assert.Equal(new GitLineChange(GitLineChangeKind.Deleted, 1, 1), change);
        Assert.True(change.Covers(1));
        Assert.False(change.Covers(2));
    }

    [Fact]
    public void Compute_RemovedFirstLine_IsDeletedAtTheTop()
    {
        var change = Assert.Single(GitLineChanges.Compute(Original, "20 GOTO 10\n30 END\n"));

        Assert.Equal(new GitLineChange(GitLineChangeKind.Deleted, 0, 1), change);
        Assert.True(change.Covers(1));   // the marker sits at the top edge of line 1
    }

    [Fact]
    public void Compute_SeveralChanges_InOrder()
    {
        const string original = "10 A\n20 B\n30 C\n40 D\n50 E\n60 F\n";
        var changes = GitLineChanges.Compute(original, "5 START\n10 A\n20 B\n30 CHANGED\n40 D\n60 F\n");

        Assert.Equal(
            [
                new GitLineChange(GitLineChangeKind.Added, 1, 1),
                new GitLineChange(GitLineChangeKind.Modified, 4, 1),
                new GitLineChange(GitLineChangeKind.Deleted, 5, 1),
            ],
            changes);
    }

    [Fact]
    public void Compute_LineReplacedByTwo_IsOneModifiedRun()
    {
        // As in VS Code: a replaced block is all blue, rather than part changed, part new.
        var changes = GitLineChanges.Compute(Original, "5 REM START\n10 PRINT \"HELLO\"\n20 GOTO 10\n30 END\n");

        Assert.Equal([new GitLineChange(GitLineChangeKind.Modified, 1, 2)], changes);
    }

    [Fact]
    public void Compute_EmptyFileFilledIn_MarksEveryLine()
    {
        var changes = GitLineChanges.Compute(string.Empty, "10 PRINT \"HI\"\n20 END");

        Assert.DoesNotContain(changes, c => c.Kind == GitLineChangeKind.Deleted);
        Assert.True(changes.Any(c => c.Covers(1)) && changes.Any(c => c.Covers(2)));
    }

    [Theory]
    [InlineData(GitLineChangeKind.Added, 3, 2, 2, false)]
    [InlineData(GitLineChangeKind.Added, 3, 2, 3, true)]
    [InlineData(GitLineChangeKind.Added, 3, 2, 4, true)]
    [InlineData(GitLineChangeKind.Added, 3, 2, 5, false)]
    [InlineData(GitLineChangeKind.Deleted, 4, 3, 4, true)]
    [InlineData(GitLineChangeKind.Deleted, 4, 3, 5, false)]
    public void Covers_MatchesTheMarkedLines(GitLineChangeKind kind, int start, int count, int line, bool expected)
    {
        Assert.Equal(expected, new GitLineChange(kind, start, count).Covers(line));
    }

    #endregion
}
