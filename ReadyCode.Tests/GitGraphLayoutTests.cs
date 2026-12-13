// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using ReadyCode.Git;
using Xunit;

namespace ReadyCode.Tests;

/// <summary>
/// Laying commits out in lanes for the Source Control Graph.
/// </summary>
public class GitGraphLayoutTests
{
    #region Public Methods

    [Fact]
    public void Compute_StraightHistory_StaysInOneLane()
    {
        var rows = GitGraphLayout.Compute([C("c", "b"), C("b", "a"), C("a")]);

        Assert.All(rows, r => Assert.Equal(0, r.Column));
        Assert.All(rows, r => Assert.Equal(1, r.Width));
        Assert.All(rows, r => Assert.Equal(0, r.Color));

        // The top commit has nothing above it; the root has nothing below it.
        Assert.Equal([new GitGraphLine(0, 0, GitGraphLinePart.Bottom, 0)], rows[0].Lines);
        Assert.Equal([new GitGraphLine(0, 0, GitGraphLinePart.Top, 0), new GitGraphLine(0, 0, GitGraphLinePart.Bottom, 0)], rows[1].Lines);
        Assert.Equal([new GitGraphLine(0, 0, GitGraphLinePart.Top, 0)], rows[2].Lines);
        Assert.Empty(rows[2].LanesBelow);
    }

    [Fact]
    public void Compute_Merge_OpensALaneForTheSecondParent_AndClosesItAtTheForkPoint()
    {
        // m merges f (feature) into b (main); both come from a.
        var rows = GitGraphLayout.Compute([C("m", "b", "f"), C("f", "a"), C("b", "a"), C("a")]);

        var merge = rows[0];
        Assert.Equal(0, merge.Column);
        Assert.Equal(2, merge.Width);
        Assert.Contains(new GitGraphLine(0, 0, GitGraphLinePart.Bottom, 0), merge.Lines);
        Assert.Contains(new GitGraphLine(0, 1, GitGraphLinePart.Bottom, 1), merge.Lines);

        // f is waited for in lane 1; b in lane 0, passing f by.
        Assert.Equal(1, rows[1].Column);
        Assert.Equal(1, rows[1].Color);
        Assert.Contains(new GitGraphLine(0, 0, GitGraphLinePart.Through, 0), rows[1].Lines);

        Assert.Equal(0, rows[2].Column);
        Assert.Contains(new GitGraphLine(1, 1, GitGraphLinePart.Through, 1), rows[2].Lines);

        // Both lanes wait for a, so both run into its dot and nothing continues below.
        var root = rows[3];
        Assert.Equal(0, root.Column);
        Assert.Equal(
            [new GitGraphLine(0, 0, GitGraphLinePart.Top, 0), new GitGraphLine(1, 0, GitGraphLinePart.Top, 1)],
            root.Lines);
        Assert.Empty(root.LanesBelow);
    }

    [Fact]
    public void Compute_TwoBranchTips_StartsANewLaneForTheSecond()
    {
        // Two branches (x and y) both based on a, listed as git log --all lists them.
        var rows = GitGraphLayout.Compute([C("x", "a"), C("y", "a"), C("a")]);

        Assert.Equal(0, rows[0].Column);
        Assert.Equal(1, rows[1].Column);
        Assert.NotEqual(rows[0].Color, rows[1].Color);
        Assert.Equal(2, rows[1].Width);
        Assert.Equal([new GitGraphLane(0, rows[0].Color), new GitGraphLane(1, rows[1].Color)], rows[1].LanesBelow);
        Assert.Equal(2, rows[2].Lines.Count(l => l.Part == GitGraphLinePart.Top));
    }

    [Fact]
    public void Compute_LaneEnding_ShiftsLanesToTheRightOfIt()
    {
        // Lane 0 waits for a, lane 1 for b, lane 2 for c (three tips). a ends lane 0 as a root,
        // so b's and c's lanes move one column left beneath it.
        var rows = GitGraphLayout.Compute([C("x", "a"), C("y", "b"), C("z", "c"), C("a"), C("b"), C("c")]);

        var root = rows[3];
        Assert.Equal(0, root.Column);
        Assert.Contains(new GitGraphLine(1, 0, GitGraphLinePart.Through, rows[1].Color), root.Lines);
        Assert.Contains(new GitGraphLine(2, 1, GitGraphLinePart.Through, rows[2].Color), root.Lines);
        Assert.Equal(0, rows[4].Column);
        Assert.Equal(0, rows[5].Column);
    }

    [Fact]
    public void Compute_SecondParentAlreadyWaitedFor_JoinsThatLane()
    {
        // y's lane already waits for a when m (merging b and a) arrives, so m's second line joins it.
        var rows = GitGraphLayout.Compute([C("y", "a"), C("m", "b", "a"), C("b", "a"), C("a")]);

        var merge = rows[1];
        Assert.Equal(1, merge.Column);
        Assert.Contains(new GitGraphLine(1, 0, GitGraphLinePart.Bottom, rows[0].Color), merge.Lines);
        Assert.Equal(2, merge.LanesBelow.Count);
    }

    [Fact]
    public void Compute_Empty_ReturnsNoRows()
    {
        Assert.Empty(GitGraphLayout.Compute([]));
    }

    #endregion

    #region Private Methods

    private static GitCommit C(string id, params string[] parents) =>
        new(id, id, parents, "Ada", "ada@example.com", DateTimeOffset.UnixEpoch, [], null, $"Commit {id}");

    #endregion
}
