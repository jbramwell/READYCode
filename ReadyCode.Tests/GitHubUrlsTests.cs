// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using ReadyCode.Git;
using Xunit;

namespace ReadyCode.Tests;

/// <summary>
/// Tests for <see cref="GitHubUrls"/>.
/// </summary>
public class GitHubUrlsTests
{
    #region Public Methods

    [Theory]
    [InlineData("https://github.com/jbramwell/READYCode.git")]
    [InlineData("https://github.com/jbramwell/READYCode")]
    [InlineData("https://github.com/jbramwell/READYCode/")]
    [InlineData("https://someone@github.com/jbramwell/READYCode.git")]
    [InlineData("git@github.com:jbramwell/READYCode.git")]
    [InlineData("git@github.com:jbramwell/READYCode")]
    [InlineData("ssh://git@github.com/jbramwell/READYCode.git")]
    [InlineData("ssh://git@github.com:22/jbramwell/READYCode.git")]
    [InlineData("  https://GitHub.com/jbramwell/READYCode.git\n")]
    public void TryGetRepository_GitHubRemote_ReturnsOwnerAndRepo(string url)
    {
        Assert.Equal("jbramwell/READYCode", GitHubUrls.TryGetRepository(url), ignoreCase: true);
    }

    [Theory]
    [InlineData("https://gitlab.com/someone/project.git")]
    [InlineData("https://github.com.evil.example/someone/project.git")]
    [InlineData("git@bitbucket.org:someone/project.git")]
    [InlineData("C:/repos/project.git")]
    [InlineData("https://github.com/only-owner")]
    [InlineData("")]
    public void TryGetRepository_OtherRemote_ReturnsNull(string url)
    {
        Assert.Null(GitHubUrls.TryGetRepository(url));
    }

    [Fact]
    public void GetCompareUrl_EscapesBranchButKeepsSlashes()
    {
        Assert.Equal("https://github.com/jbramwell/READYCode/compare/feature/sprite%23editor?expand=1",
            GitHubUrls.GetCompareUrl("git@github.com:jbramwell/READYCode.git", "feature/sprite#editor"));
    }

    [Fact]
    public void GetCompareUrl_NotGitHub_ReturnsNull()
    {
        Assert.Null(GitHubUrls.GetCompareUrl("https://gitlab.com/a/b.git", "main"));
    }

    [Fact]
    public void RepositoryPages_BuiltFromAnyRemoteForm()
    {
        const string Remote = "git@github.com:jbramwell/READYCode.git";

        Assert.Equal("https://github.com/jbramwell/READYCode", GitHubUrls.GetRepositoryUrl(Remote));
        Assert.Equal("https://github.com/jbramwell/READYCode/tree/feature/sound", GitHubUrls.GetTreeUrl(Remote, "feature/sound"));
        Assert.Equal("https://github.com/jbramwell/READYCode/pulls", GitHubUrls.GetPullRequestsUrl(Remote));
        Assert.Equal("https://github.com/jbramwell/READYCode/issues", GitHubUrls.GetIssuesUrl(Remote));
    }

    [Theory]
    [InlineData(null, null, "")]
    [InlineData(12, null, "#L12")]
    [InlineData(12, 12, "#L12")]
    [InlineData(12, 20, "#L12-L20")]
    public void GetFileUrl_AddsLineAnchor(int? start, int? end, string anchor)
    {
        Assert.Equal($"https://github.com/jbramwell/READYCode/blob/main/src/GAME.BAS{anchor}",
            GitHubUrls.GetFileUrl("https://github.com/jbramwell/READYCode.git", "main", "src/GAME.BAS", start, end));
    }

    [Fact]
    public void GetFileUrl_EscapesPathAndReference()
    {
        Assert.Equal("https://github.com/a/b/blob/feature/sprite%23editor/My%20Games/SPACE%20RACE.bas",
            GitHubUrls.GetFileUrl("https://github.com/a/b", "feature/sprite#editor", "My Games/SPACE RACE.bas"));
    }

    [Fact]
    public void RepositoryPages_NotGitHub_ReturnNull()
    {
        const string Remote = "https://gitlab.com/a/b.git";

        Assert.Null(GitHubUrls.GetRepositoryUrl(Remote));
        Assert.Null(GitHubUrls.GetTreeUrl(Remote, "main"));
        Assert.Null(GitHubUrls.GetFileUrl(Remote, "main", "GAME.BAS"));
        Assert.Null(GitHubUrls.GetPullRequestsUrl(Remote));
        Assert.Null(GitHubUrls.GetIssuesUrl(Remote));
    }

    #endregion
}
