// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.RegularExpressions;

namespace ReadyCode.Git;

/// <summary>
/// Builds github.com web addresses from a repository's remote URL.
/// </summary>
public static partial class GitHubUrls
{
    #region Public Methods

    /// <summary>
    /// Gets the address of GitHub's "Open a pull request" page for a branch, or null if the remote
    /// isn't on github.com.
    /// </summary>
    /// <param name="remoteUrl">
    /// The remote's URL in any form Git accepts for GitHub: <c>https://github.com/owner/repo.git</c>,
    /// <c>git@github.com:owner/repo.git</c> or <c>ssh://git@github.com/owner/repo</c>.
    /// </param>
    /// <param name="branch">The branch to open the pull request from.</param>
    public static string? GetCompareUrl(string remoteUrl, string branch)
    {
        if (TryGetRepository(remoteUrl) is not { } repository) return null;
        string escapedBranch = string.Join('/', branch.Split('/').Select(Uri.EscapeDataString));
        return $"https://github.com/{repository}/compare/{escapedBranch}?expand=1";
    }

    /// <summary>
    /// Gets "owner/repo" from a github.com remote URL, or null if it isn't one.
    /// </summary>
    /// <param name="remoteUrl">The remote's URL.</param>
    public static string? TryGetRepository(string remoteUrl)
    {
        var match = RemotePattern().Match(remoteUrl.Trim());
        return match.Success ? $"{match.Groups["owner"].Value}/{match.Groups["repo"].Value}" : null;
    }

    #endregion

    #region Private Methods

    // https://[user@]github.com/owner/repo[.git][/], ssh://git@github.com[:port]/owner/repo[.git]
    // or the scp-like git@github.com:owner/repo[.git].
    [GeneratedRegex(@"^(?:(?:https?|ssh|git)://(?:[^@/]+@)?github\.com(?::\d+)?/|[^@/:]+@github\.com:)(?<owner>[A-Za-z0-9_.-]+)/(?<repo>[A-Za-z0-9_.-]+?)(?:\.git)?/?$",
        RegexOptions.IgnoreCase)]
    private static partial Regex RemotePattern();

    #endregion
}
