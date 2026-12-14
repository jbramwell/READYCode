// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.RegularExpressions;

namespace ReadyCode.Git;

/// <summary>
/// Builds github.com web addresses from a repository's remote URL: the pages Git › GitHub opens.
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
        return $"https://github.com/{repository}/compare/{EscapePath(branch)}?expand=1";
    }

    /// <summary>
    /// Gets the repository's home page, or null if the remote isn't on github.com.
    /// </summary>
    /// <param name="remoteUrl">The remote's URL.</param>
    public static string? GetRepositoryUrl(string remoteUrl) =>
        TryGetRepository(remoteUrl) is { } repository ? $"https://github.com/{repository}" : null;

    /// <summary>
    /// Gets the page showing a branch's files, or null if the remote isn't on github.com.
    /// </summary>
    /// <param name="remoteUrl">The remote's URL.</param>
    /// <param name="branch">The branch's name on GitHub, such as <c>main</c> or <c>feature/sound</c>.</param>
    public static string? GetTreeUrl(string remoteUrl, string branch) =>
        GetRepositoryUrl(remoteUrl) is { } home ? $"{home}/tree/{EscapePath(branch)}" : null;

    /// <summary>
    /// Gets the page showing one file, optionally with lines highlighted, or null if the remote
    /// isn't on github.com.
    /// </summary>
    /// <param name="remoteUrl">The remote's URL.</param>
    /// <param name="reference">The branch or commit ID to show the file at.</param>
    /// <param name="path">The file's path in the repository, with forward slashes.</param>
    /// <param name="startLine">The first line to highlight (from 1), or null for none.</param>
    /// <param name="endLine">The last line to highlight; ignored unless after <paramref name="startLine"/>.</param>
    public static string? GetFileUrl(string remoteUrl, string reference, string path, int? startLine = null, int? endLine = null)
    {
        if (GetRepositoryUrl(remoteUrl) is not { } home) return null;
        string anchor = startLine is not { } start ? string.Empty
            : endLine is { } end && end > start ? $"#L{start}-L{end}"
            : $"#L{start}";
        return $"{home}/blob/{EscapePath(reference)}/{EscapePath(path)}{anchor}";
    }

    /// <summary>
    /// Gets the repository's list of pull requests, or null if the remote isn't on github.com.
    /// </summary>
    /// <param name="remoteUrl">The remote's URL.</param>
    public static string? GetPullRequestsUrl(string remoteUrl) =>
        GetRepositoryUrl(remoteUrl) is { } home ? $"{home}/pulls" : null;

    /// <summary>
    /// Gets the repository's list of issues, or null if the remote isn't on github.com.
    /// </summary>
    /// <param name="remoteUrl">The remote's URL.</param>
    public static string? GetIssuesUrl(string remoteUrl) =>
        GetRepositoryUrl(remoteUrl) is { } home ? $"{home}/issues" : null;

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

    // Escapes each part of a slash-separated path or branch name, keeping the slashes.
    private static string EscapePath(string path) => string.Join('/', path.Split('/').Select(Uri.EscapeDataString));

    // https://[user@]github.com/owner/repo[.git][/], ssh://git@github.com[:port]/owner/repo[.git]
    // or the scp-like git@github.com:owner/repo[.git].
    [GeneratedRegex(@"^(?:(?:https?|ssh|git)://(?:[^@/]+@)?github\.com(?::\d+)?/|[^@/:]+@github\.com:)(?<owner>[A-Za-z0-9_.-]+)/(?<repo>[A-Za-z0-9_.-]+?)(?:\.git)?/?$",
        RegexOptions.IgnoreCase)]
    private static partial Regex RemotePattern();

    #endregion
}
