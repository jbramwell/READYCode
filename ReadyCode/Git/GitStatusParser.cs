// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Globalization;

namespace ReadyCode.Git;

/// <summary>
/// Parses the output of <c>git status --porcelain=v2 --branch -z</c>, the stable
/// machine-readable format meant for tools (see the "Porcelain Format Version 2" section of the
/// git-status documentation).
/// </summary>
public static class GitStatusParser
{
    #region Public Methods

    /// <summary>
    /// Parses NUL-separated porcelain v2 status output.
    /// </summary>
    /// <param name="output">The output of <c>git status --porcelain=v2 --branch -z</c>.</param>
    /// <returns>The branch information and every changed file.</returns>
    public static GitStatusSnapshot Parse(string output)
    {
        string? head = null, commitId = null, upstream = null;
        int ahead = 0, behind = 0;
        var changes = new List<GitFileChange>();

        string[] records = output.Split('\0');
        for (int i = 0; i < records.Length; i++)
        {
            string record = records[i];
            if (record.Length < 2) continue;

            switch (record[0])
            {
                case '#':
                    ParseHeader(record, ref head, ref commitId, ref upstream, ref ahead, ref behind);
                    break;

                case '1':
                {
                    // 1 <XY> <sub> <mH> <mI> <mW> <hH> <hI> <path>
                    string[] f = record.Split(' ', 9);
                    if (f.Length < 9 || f[1].Length != 2) break;
                    changes.Add(new GitFileChange(f[8], null, f[1][0], f[1][1], GitEntryType.Ordinary));
                    break;
                }

                case '2':
                {
                    // 2 <XY> <sub> <mH> <mI> <mW> <hH> <hI> <X><score> <path>, then the original
                    // path as the next NUL-separated record.
                    string[] f = record.Split(' ', 10);
                    if (f.Length < 10 || f[1].Length != 2) break;
                    string? original = i + 1 < records.Length ? records[++i] : null;
                    changes.Add(new GitFileChange(f[9], original, f[1][0], f[1][1], GitEntryType.RenamedOrCopied));
                    break;
                }

                case 'u':
                {
                    // u <XY> <sub> <m1> <m2> <m3> <mW> <h1> <h2> <h3> <path>
                    string[] f = record.Split(' ', 11);
                    if (f.Length < 11 || f[1].Length != 2) break;
                    changes.Add(new GitFileChange(f[10], null, f[1][0], f[1][1], GitEntryType.Conflicted));
                    break;
                }

                case '?':
                    if (record[1] == ' ')
                        changes.Add(new GitFileChange(record[2..], null, '.', '.', GitEntryType.Untracked));
                    break;

                case '!':
                    if (record[1] == ' ')
                        changes.Add(new GitFileChange(record[2..], null, '.', '.', GitEntryType.Ignored));
                    break;
            }
        }

        return new GitStatusSnapshot(new GitBranchInfo(head, commitId, upstream, ahead, behind), changes);
    }

    #endregion

    #region Private Methods

    private static void ParseHeader(string record, ref string? head, ref string? commitId,
        ref string? upstream, ref int ahead, ref int behind)
    {
        // # branch.oid <commit> | (initial)
        // # branch.head <branch> | (detached)
        // # branch.upstream <upstream>
        // # branch.ab +<ahead> -<behind>
        string[] f = record.Split(' ', 3);
        if (f.Length < 3) return;

        switch (f[1])
        {
            case "branch.oid":
                commitId = f[2] == "(initial)" ? null : f[2];
                break;
            case "branch.head":
                head = f[2] == "(detached)" ? null : f[2];
                break;
            case "branch.upstream":
                upstream = f[2];
                break;
            case "branch.ab":
                string[] counts = f[2].Split(' ');
                if (counts.Length == 2)
                {
                    int.TryParse(counts[0].TrimStart('+'), NumberStyles.None, CultureInfo.InvariantCulture, out ahead);
                    int.TryParse(counts[1].TrimStart('-'), NumberStyles.None, CultureInfo.InvariantCulture, out behind);
                }
                break;
        }
    }

    #endregion
}
