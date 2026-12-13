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

    #endregion
}
