// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using ReadyCode.Git;
using Xunit;

namespace ReadyCode.Tests;

/// <summary>
/// Tests for <see cref="GitStatusParser"/> and the display helpers on <see cref="GitFileChange"/>.
/// </summary>
public class GitStatusParserTests
{
    #region Public Methods

    [Fact]
    public void Parse_BranchHeaders_ReadsBranchUpstreamAndCounts()
    {
        var snapshot = GitStatusParser.Parse(Records(
            "# branch.oid 0123456789abcdef0123456789abcdef01234567",
            "# branch.head main",
            "# branch.upstream origin/main",
            "# branch.ab +2 -3"));

        Assert.Equal("main", snapshot.Branch.Head);
        Assert.Equal("origin/main", snapshot.Branch.Upstream);
        Assert.Equal(2, snapshot.Branch.Ahead);
        Assert.Equal(3, snapshot.Branch.Behind);
        Assert.False(snapshot.Branch.IsDetached);
        Assert.False(snapshot.Branch.IsUnborn);
        Assert.Equal("main", snapshot.Branch.DisplayName);
        Assert.Empty(snapshot.Changes);
    }

    [Fact]
    public void Parse_DetachedHead_ShowsShortCommitId()
    {
        var snapshot = GitStatusParser.Parse(Records(
            "# branch.oid 0123456789abcdef0123456789abcdef01234567",
            "# branch.head (detached)"));

        Assert.True(snapshot.Branch.IsDetached);
        Assert.Equal("01234567", snapshot.Branch.DisplayName);
    }

    [Fact]
    public void Parse_UnbornBranch_HasNoCommitAndNoUpstream()
    {
        var snapshot = GitStatusParser.Parse(Records("# branch.oid (initial)", "# branch.head main"));

        Assert.True(snapshot.Branch.IsUnborn);
        Assert.Null(snapshot.Branch.Upstream);
        Assert.Equal(0, snapshot.Branch.Ahead);
        Assert.Equal("main", snapshot.Branch.DisplayName);
    }

    [Fact]
    public void Parse_OrdinaryChanges_SplitsStagedAndUnstaged()
    {
        var snapshot = GitStatusParser.Parse(Records(
            "1 M. N... 100644 100644 100644 aaaa bbbb STAGED.BAS",
            "1 .M N... 100644 100644 100644 aaaa aaaa UNSTAGED.BAS",
            "1 MM N... 100644 100644 100644 aaaa bbbb BOTH.BAS",
            "1 A. N... 000000 100644 100644 0000 bbbb NEW.ASM",
            "1 .D N... 100644 100644 000000 aaaa aaaa GONE.PRG"));

        var staged = snapshot.Changes[0];
        Assert.True(staged.HasStagedChanges);
        Assert.False(staged.HasUnstagedChanges);
        Assert.Equal(GitDisplayStatus.Modified, staged.StagedStatus);

        var unstaged = snapshot.Changes[1];
        Assert.False(unstaged.HasStagedChanges);
        Assert.True(unstaged.HasUnstagedChanges);

        Assert.True(snapshot.Changes[2].HasStagedChanges);
        Assert.True(snapshot.Changes[2].HasUnstagedChanges);

        Assert.Equal(GitDisplayStatus.Added, snapshot.Changes[3].StagedStatus);
        Assert.Equal(GitDisplayStatus.Deleted, snapshot.Changes[4].UnstagedStatus);
    }

    [Fact]
    public void Parse_PathWithSpacesAndUnicode_KeepsWholePath()
    {
        var snapshot = GitStatusParser.Parse(Records(
            "1 .M N... 100644 100644 100644 aaaa aaaa my games/π day ← 2.bas",
            "? new folder/space invaders.prg"));

        Assert.Equal("my games/π day ← 2.bas", snapshot.Changes[0].Path);
        Assert.Equal("new folder/space invaders.prg", snapshot.Changes[1].Path);
    }

    [Fact]
    public void Parse_Rename_ReadsOriginalPathFromNextRecord()
    {
        var snapshot = GitStatusParser.Parse(Records(
            "2 R. N... 100644 100644 100644 aaaa aaaa R100 new name.bas",
            "old name.bas",
            "1 .M N... 100644 100644 100644 aaaa aaaa OTHER.BAS"));

        Assert.Equal(2, snapshot.Changes.Count);
        Assert.Equal("new name.bas", snapshot.Changes[0].Path);
        Assert.Equal("old name.bas", snapshot.Changes[0].OriginalPath);
        Assert.Equal(GitDisplayStatus.Renamed, snapshot.Changes[0].StagedStatus);
        Assert.Equal("OTHER.BAS", snapshot.Changes[1].Path);
    }

    [Fact]
    public void Parse_Conflict_IsConflictedAndNeitherStagedNorUnstaged()
    {
        var snapshot = GitStatusParser.Parse(Records(
            "u UU N... 100644 100644 100644 100644 aaaa bbbb cccc GAME.BAS"));

        var change = Assert.Single(snapshot.Changes);
        Assert.True(change.IsConflicted);
        Assert.False(change.HasStagedChanges);
        Assert.False(change.HasUnstagedChanges);
        Assert.Equal(GitDisplayStatus.Conflicted, change.OverallStatus);
    }

    [Fact]
    public void Parse_UntrackedAndIgnored_AreRecognized()
    {
        var snapshot = GitStatusParser.Parse(Records("? NEW.BAS", "! build/out.prg"));

        Assert.True(snapshot.Changes[0].IsUntracked);
        Assert.True(snapshot.Changes[0].HasUnstagedChanges);
        Assert.Equal(GitDisplayStatus.Untracked, snapshot.Changes[0].OverallStatus);
        Assert.True(snapshot.Changes[1].IsIgnored);
        Assert.False(snapshot.Changes[1].HasUnstagedChanges);
    }

    [Fact]
    public void Parse_EmptyOrMalformedOutput_ReturnsNoChanges()
    {
        Assert.Empty(GitStatusParser.Parse(string.Empty).Changes);
        Assert.Empty(GitStatusParser.Parse(Records("1 M", "2 R. too few fields", "u XY")).Changes);
    }

    [Theory]
    [InlineData('M', '.', GitDisplayStatus.Modified)]
    [InlineData('A', 'D', GitDisplayStatus.Deleted)]   // added then deleted: the more important one wins
    [InlineData('.', 'M', GitDisplayStatus.Modified)]
    [InlineData('A', 'M', GitDisplayStatus.Modified)]
    public void OverallStatus_PicksMostImportant(char index, char workTree, GitDisplayStatus expected)
    {
        var change = new GitFileChange("F.BAS", null, index, workTree, GitEntryType.Ordinary);
        Assert.Equal(expected, change.OverallStatus);
    }

    [Theory]
    [InlineData(GitDisplayStatus.Modified, "M")]
    [InlineData(GitDisplayStatus.Untracked, "U")]
    [InlineData(GitDisplayStatus.Conflicted, "!")]
    [InlineData(GitDisplayStatus.None, "")]
    public void LetterFor_MatchesVsCode(GitDisplayStatus status, string expected)
    {
        Assert.Equal(expected, GitFileChange.LetterFor(status));
    }

    #endregion

    #region Private Methods

    // Joins records the way "git status -z" separates them: each one terminated by a NUL.
    private static string Records(params string[] records) => string.Concat(records.Select(r => r + "\0"));

    #endregion
}
