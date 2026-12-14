// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using ReadyCode.Git;
using Xunit;

namespace ReadyCode.Tests;

/// <summary>
/// Listing, adding, renaming, changing, fetching from and removing remotes - Manage Remotes.
/// </summary>
public class GitRemoteTests
{
    #region Public Methods

    [Fact]
    public void ParseRemoteList_ReadsFetchAndPushUrls()
    {
        string output =
            "upstream\thttps://github.com/someone/game.git (fetch)\n" +
            "upstream\thttps://github.com/someone/game.git (push)\n" +
            "origin\tC:\\My Repos\\game.git (fetch)\n" +
            "origin\tgit@github.com:me/game.git (push)\n";

        var remotes = GitRepository.ParseRemoteList(output);

        Assert.Equal(["origin", "upstream"], remotes.Select(r => r.Name));
        Assert.Equal(@"C:\My Repos\game.git", remotes[0].FetchUrl);
        Assert.Equal("git@github.com:me/game.git", remotes[0].PushUrl);
        Assert.True(remotes[0].HasSeparatePushUrl);
        Assert.False(remotes[1].HasSeparatePushUrl);
    }

    [Fact]
    public void ParseRemoteList_Empty_ReturnsNone()
    {
        Assert.Empty(GitRepository.ParseRemoteList(string.Empty));
    }

    [GitFact]
    public async Task AddRenameChangeAndRemove_RoundTrip()
    {
        using var repo = await GitTestRepo.CreateAsync();
        var git = await repo.OpenAsync();

        await git.AddRemoteAsync("origin", "https://github.com/me/game.git");
        await git.AddRemoteAsync("upstream", " https://github.com/someone/game.git ");
        var remotes = await git.GetRemoteDetailsAsync();
        Assert.Equal(["origin", "upstream"], remotes.Select(r => r.Name));
        Assert.Equal("https://github.com/someone/game.git", remotes[1].FetchUrl);

        await git.RenameRemoteAsync("upstream", "theirs");
        await git.SetRemoteUrlAsync("origin", "git@github.com:me/game.git");
        remotes = await git.GetRemoteDetailsAsync();
        Assert.Equal(["origin", "theirs"], remotes.Select(r => r.Name));
        Assert.Equal("git@github.com:me/game.git", remotes[0].FetchUrl);
        Assert.Equal("git@github.com:me/game.git", remotes[0].PushUrl);

        await git.RemoveRemoteAsync("theirs");
        Assert.Equal(["origin"], (await git.GetRemoteDetailsAsync()).Select(r => r.Name));
    }

    [GitFact]
    public async Task ValidateRemoteName_ExplainsProblems()
    {
        using var repo = await GitTestRepo.CreateAsync();
        var git = await repo.OpenAsync();
        await git.AddRemoteAsync("origin", "https://github.com/me/game.git");

        Assert.Null(await git.ValidateRemoteNameAsync("upstream"));
        Assert.Contains("Enter a name", await git.ValidateRemoteNameAsync("  "));
        Assert.Contains("spaces", await git.ValidateRemoteNameAsync("my remote"));
        Assert.Contains("isn't a valid", await git.ValidateRemoteNameAsync("a..b"));
        Assert.Contains("isn't a valid", await git.ValidateRemoteNameAsync("team/main"));
        Assert.Contains("already exists", await git.ValidateRemoteNameAsync("origin"));
        Assert.Contains("already exists", await git.ValidateRemoteNameAsync("Origin"));

        // Renaming: keeping the name, or changing only its case, is fine.
        Assert.Null(await git.ValidateRemoteNameAsync("origin", currentName: "origin"));
        Assert.Null(await git.ValidateRemoteNameAsync("Origin", currentName: "origin"));
    }

    [GitFact]
    public async Task FetchRemote_ReadsItsBranches()
    {
        using var server = GitTestRepo.CreateFolder();
        await server.GitAsync("init", "--quiet", "--bare", "--initial-branch=main");
        using var other = await GitTestRepo.CreateAsync();
        await other.CommitFileAsync("GAME.BAS", "10 PRINT 1\n");
        await other.GitAsync("push", "--quiet", server.Root, "main");

        using var repo = await GitTestRepo.CreateAsync();
        var git = await repo.OpenAsync();
        await git.AddRemoteAsync("origin", server.Root);
        await git.FetchRemoteAsync("origin");

        var branches = await git.GetBranchesAsync();
        Assert.Contains(branches, b => b.IsRemote && b.Name == "origin/main");
    }

    [GitFact]
    public async Task RenameRemote_KeepsBranchesTrackingIt()
    {
        using var server = GitTestRepo.CreateFolder();
        await server.GitAsync("init", "--quiet", "--bare", "--initial-branch=main");
        using var repo = await GitTestRepo.CreateAsync();
        await repo.CommitFileAsync("GAME.BAS", "10 PRINT 1\n");
        await repo.GitAsync("remote", "add", "origin", server.Root);
        await repo.GitAsync("push", "--quiet", "-u", "origin", "main");
        var git = await repo.OpenAsync();

        await git.RenameRemoteAsync("origin", "home");

        Assert.Equal("home/main", (await git.GetStatusAsync()).Branch.Upstream);
        Assert.Equal("home", await git.GetPreferredRemoteAsync("home/main"));
    }

    [GitFact]
    public async Task RemoveRemote_BranchStopsTracking()
    {
        using var server = GitTestRepo.CreateFolder();
        await server.GitAsync("init", "--quiet", "--bare", "--initial-branch=main");
        using var repo = await GitTestRepo.CreateAsync();
        await repo.CommitFileAsync("GAME.BAS", "10 PRINT 1\n");
        await repo.GitAsync("remote", "add", "origin", server.Root);
        await repo.GitAsync("push", "--quiet", "-u", "origin", "main");
        var git = await repo.OpenAsync();

        await git.RemoveRemoteAsync("origin");

        Assert.Null((await git.GetStatusAsync()).Branch.Upstream);
        Assert.DoesNotContain(await git.GetBranchesAsync(), b => b.IsRemote);
    }

    [GitFact]
    public async Task PublishBranch_ToTheChosenRemote_TracksIt()
    {
        using var origin = GitTestRepo.CreateFolder();
        await origin.GitAsync("init", "--quiet", "--bare", "--initial-branch=main");
        using var backup = GitTestRepo.CreateFolder();
        await backup.GitAsync("init", "--quiet", "--bare", "--initial-branch=main");
        using var repo = await GitTestRepo.CreateAsync();
        await repo.CommitFileAsync("GAME.BAS", "10 PRINT 1\n");
        await repo.GitAsync("switch", "--quiet", "-c", "feature/sound");
        var git = await repo.OpenAsync();
        await git.AddRemoteAsync("origin", origin.Root);
        await git.AddRemoteAsync("backup", backup.Root);

        string upstream = await git.PublishBranchAsync("backup", "feature/sound");

        Assert.Equal("backup/feature/sound", upstream);
        var branch = (await git.GetStatusAsync()).Branch;
        Assert.Equal("backup/feature/sound", branch.Upstream);
        Assert.Equal(0, branch.Ahead);
        Assert.Contains("feature/sound", await backup.GitAsync("branch", "--list"));
        Assert.DoesNotContain("feature/sound", await origin.GitAsync("branch", "--list"));
    }

    [GitFact]
    public async Task Push_UnpublishedBranchWithSeveralRemotes_ExplainsPublishBranch()
    {
        using var repo = await GitTestRepo.CreateAsync();
        await repo.CommitFileAsync("GAME.BAS", "10 PRINT 1\n");
        var git = await repo.OpenAsync();
        await git.AddRemoteAsync("upstream", "https://example.invalid/a.git");
        await git.AddRemoteAsync("backup", "https://example.invalid/b.git");

        var ex = await Assert.ThrowsAsync<GitCommandException>(async () => await git.PushAsync((await git.GetStatusAsync()).Branch));

        Assert.Contains("Publish Branch", ex.Message);
    }

    [GitFact]
    public async Task GetPreferredRemote_PrefersUpstreamThenOrigin()
    {
        using var repo = await GitTestRepo.CreateAsync();
        var git = await repo.OpenAsync();
        Assert.Null(await git.GetPreferredRemoteAsync(null));

        await git.AddRemoteAsync("upstream", "https://github.com/someone/game.git");
        Assert.Equal("upstream", await git.GetPreferredRemoteAsync(null));   // the only one

        await git.AddRemoteAsync("origin", "https://github.com/me/game.git");
        Assert.Equal("origin", await git.GetPreferredRemoteAsync(null));
        Assert.Equal("upstream", await git.GetPreferredRemoteAsync("upstream/main"));
    }

    #endregion
}
