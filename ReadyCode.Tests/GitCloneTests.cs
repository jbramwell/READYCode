// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using ReadyCode.Git;
using ReadyCode.Views;
using Xunit;

namespace ReadyCode.Tests;

/// <summary>
/// Clone Repository: the default folder name, recognizing a URL on the clipboard, and cloning
/// against real Git (from a local repository, so no network is needed).
/// </summary>
public class GitCloneTests
{
    #region Public Methods

    [Theory]
    [InlineData("https://github.com/jbramwell/READYCode.git", "READYCode")]
    [InlineData("https://github.com/jbramwell/READYCode", "READYCode")]
    [InlineData("https://github.com/jbramwell/READYCode/", "READYCode")]
    [InlineData("git@github.com:jbramwell/READYCode.git", "READYCode")]
    [InlineData("ssh://git@example.com:2222/team/c64-demo.git", "c64-demo")]
    [InlineData(@"C:\Repos\Breakout", "Breakout")]
    [InlineData("  https://example.com/project.git  ", "project")]
    [InlineData("", "")]
    [InlineData("https://example.com/", "example.com")]
    public void GetCloneFolderName_FollowsGit(string url, string expected)
    {
        Assert.Equal(expected, GitRepository.GetCloneFolderName(url));
    }

    [Theory]
    [InlineData("https://github.com/user/project.git", true)]
    [InlineData("git@github.com:user/project.git", true)]
    [InlineData("ssh://git@example.com/project.git", true)]
    [InlineData("10 PRINT \"HELLO\"", false)]
    [InlineData("https://github.com/user/project.git\nsecond line", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void LooksLikeRepositoryUrl_OnlyForUrls(string? text, bool expected)
    {
        Assert.Equal(expected, GitCloneDialog.LooksLikeRepositoryUrl(text));
    }

    [GitFact]
    public async Task CloneAsync_CopiesTheRepository_AndSetsUpOrigin()
    {
        using var source = await GitTestRepo.CreateAsync();
        await source.CommitFileAsync("GAME.BAS", "10 PRINT \"HI\"\n", "First");
        using var destination = GitTestRepo.CreateFolder();
        string target = Path.Combine(destination.Root, "Clone");

        await GitRepository.CloneAsync(destination.Runner, source.Root, target);

        Assert.Equal("10 PRINT \"HI\"\n", File.ReadAllText(Path.Combine(target, "GAME.BAS")).Replace("\r\n", "\n"));
        var clone = await GitRepository.DiscoverAsync(destination.Runner, target);
        Assert.NotNull(clone);
        var status = await clone!.GetStatusAsync();
        Assert.Equal("main", status.Branch.Head);
        Assert.Equal("origin/main", status.Branch.Upstream);
    }

    [GitFact]
    public async Task CloneAsync_NoSuchRepository_ThrowsAndLeavesNoFolder()
    {
        using var destination = GitTestRepo.CreateFolder();
        string target = Path.Combine(destination.Root, "Clone");

        await Assert.ThrowsAsync<GitCommandException>(() =>
            GitRepository.CloneAsync(destination.Runner, Path.Combine(destination.Root, "missing"), target));

        Assert.False(Directory.Exists(target));
    }

    [GitFact]
    public async Task CloneAsync_TargetNotEmpty_Throws()
    {
        using var source = await GitTestRepo.CreateAsync();
        await source.CommitFileAsync("GAME.BAS", "10 PRINT \"HI\"\n");
        using var destination = GitTestRepo.CreateFolder();
        string target = Path.Combine(destination.Root, "Clone");
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, "MINE.TXT"), "keep me");

        await Assert.ThrowsAsync<GitCommandException>(() =>
            GitRepository.CloneAsync(destination.Runner, source.Root, target));

        Assert.True(File.Exists(Path.Combine(target, "MINE.TXT")));
    }

    #endregion
}
