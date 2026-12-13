// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace ReadyCode.Git;

/// <summary>Which part of a graph row a <see cref="GitGraphLine"/> crosses.</summary>
public enum GitGraphLinePart
{
    /// <summary>From the top of the row to the bottom: a branch passing the commit by.</summary>
    Through,

    /// <summary>From the top of the row to the commit's dot: the commit continues a lane (or ends one, at a merge).</summary>
    Top,

    /// <summary>From the commit's dot to the bottom of the row: on to one of the commit's parents.</summary>
    Bottom,
}

/// <summary>
/// One line in a graph row, between two lane columns.
/// </summary>
/// <param name="From">The column the line starts in (at the top of the row, or at the dot).</param>
/// <param name="To">The column the line ends in (at the dot, or at the bottom of the row).</param>
/// <param name="Part">Which part of the row the line crosses.</param>
/// <param name="Color">The lane's color number, counted from 0; the UI picks colors in turn.</param>
public sealed record GitGraphLine(int From, int To, GitGraphLinePart Part, int Color);

/// <summary>
/// A lane leaving the bottom of a row - drawn straight down through rows that list a commit's files.
/// </summary>
/// <param name="Column">The lane's column.</param>
/// <param name="Color">The lane's color number.</param>
public sealed record GitGraphLane(int Column, int Color);

/// <summary>
/// How to draw one commit's row in the graph.
/// </summary>
/// <param name="Column">The column the commit's dot is in.</param>
/// <param name="Color">The dot's color number.</param>
/// <param name="Lines">The lines crossing the row.</param>
/// <param name="LanesBelow">The lanes leaving the bottom of the row.</param>
/// <param name="Width">How many columns the row needs.</param>
public sealed record GitGraphRow(int Column, int Color, IReadOnlyList<GitGraphLine> Lines, IReadOnlyList<GitGraphLane> LanesBelow, int Width);

/// <summary>
/// Lays commits out in lanes for the Source Control Graph, the way VS Code does: each lane
/// waits for one commit, a commit continues the first lane waiting for it (others waiting for
/// it end there), its first parent carries on in the same lane, and each further parent of a
/// merge joins a lane already waiting for it or starts a new one on the right.
/// </summary>
public static class GitGraphLayout
{
    #region Public Methods

    /// <summary>
    /// Lays out commits listed children-first (as <c>git log --topo-order</c> lists them).
    /// </summary>
    /// <param name="commits">The commits, newest first.</param>
    /// <returns>One row per commit, in the same order.</returns>
    public static IReadOnlyList<GitGraphRow> Compute(IReadOnlyList<GitCommit> commits)
    {
        var rows = new List<GitGraphRow>(commits.Count);
        var lanes = new List<Lane>();
        int nextColor = 0;

        foreach (var commit in commits)
        {
            int column = lanes.FindIndex(l => l.CommitId == commit.Id);
            bool isNew = column < 0;
            int color = isNew ? nextColor++ : lanes[column].Color;
            if (isNew) column = lanes.Count;

            var lines = new List<GitGraphLine>();
            var below = new List<Lane>();
            int firstParentColumn = -1;

            for (int i = 0; i < lanes.Count; i++)
            {
                var lane = lanes[i];
                if (lane.CommitId == commit.Id)
                {
                    // Every lane waiting for this commit runs into its dot; only the commit's own
                    // lane carries on below it, to the first parent.
                    lines.Add(new GitGraphLine(i, column, GitGraphLinePart.Top, lane.Color));
                    if (i == column && commit.ParentIds.Count > 0)
                    {
                        firstParentColumn = below.Count;
                        below.Add(new Lane(commit.ParentIds[0], color));
                    }
                }
                else
                {
                    lines.Add(new GitGraphLine(i, below.Count, GitGraphLinePart.Through, lane.Color));
                    below.Add(lane);
                }
            }

            if (isNew && commit.ParentIds.Count > 0)
            {
                firstParentColumn = below.Count;
                below.Add(new Lane(commit.ParentIds[0], color));
            }
            if (firstParentColumn >= 0)
                lines.Add(new GitGraphLine(column, firstParentColumn, GitGraphLinePart.Bottom, color));

            // A merge's other parents: join a lane already waiting for that commit, or start one.
            foreach (string parent in commit.ParentIds.Skip(1))
            {
                int target = below.FindIndex(l => l.CommitId == parent);
                if (target < 0)
                {
                    target = below.Count;
                    below.Add(new Lane(parent, nextColor++));
                }
                lines.Add(new GitGraphLine(column, target, GitGraphLinePart.Bottom, below[target].Color));
            }

            int width = Math.Max(isNew ? lanes.Count + 1 : lanes.Count, below.Count);
            rows.Add(new GitGraphRow(column, color, lines,
                below.Select((l, i) => new GitGraphLane(i, l.Color)).ToList(), Math.Max(width, 1)));
            lanes = below;
        }

        return rows;
    }

    #endregion

    #region Private Types

    // A lane: the commit it's waiting for, and its color.
    private sealed record Lane(string CommitId, int Color);

    #endregion
}
