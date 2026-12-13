// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using ReadyCode.Git;
using ReadyCode.Models;
using Xunit;

namespace ReadyCode.Tests;

/// <summary>
/// The stash list and the stash commands: stash, apply, pop, drop and clear, against real Git.
/// </summary>
public class GitStashTests
{
    #region Public Methods

    [Fact]
    public void ParseStashList_ReadsMessagesBranchesAndOrder()
    {
        string output =
            "aaa\u001f1700000100\u001fOn main: Half-done sprite code\0" +
            "bbb\u001f1700000000\u001fWIP on feature/sound: 1a2b3c4 Add SID player\0" +
            "ccc\u001f1699999999\u001fautostash\0";

        var stashes = GitRepository.ParseStashList(output);

        Assert.Equal(3, stashes.Count);

        Assert.Equal(0, stashes[0].Index);
        Assert.Equal("aaa", stashes[0].CommitId);
        Assert.Equal("main", stashes[0].Branch);
        Assert.Equal("Half-done sprite code", stashes[0].Message);
        Assert.Equal("stash@{0}", stashes[0].Reference);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1700000100), stashes[0].Created);

        // Git's own description is kept whole: it names the commit the stash was made on.
        Assert.Equal("feature/sound", stashes[1].Branch);
        Assert.Equal("WIP on feature/sound: 1a2b3c4 Add SID player", stashes[1].Message);

        Assert.Null(stashes[2].Branch);
        Assert.Equal("autostash", stashes[2].Message);
        Assert.Equal("stash@{2}", stashes[2].Reference);
    }

    [Fact]
    public void ParseStashList_Empty_ReturnsNoStashes()
    {
        Assert.Empty(GitRepository.ParseStashList(string.Empty));
    }

    [Theory]
    [InlineData(0, "just now")]
    [InlineData(60, "1 min ago")]
    [InlineData(5 * 60, "5 mins ago")]
    [InlineData(3 * 3600, "3 hrs ago")]
    [InlineData(86400, "1 day ago")]
    [InlineData(14 * 86400, "2 wks ago")]
    [InlineData(400 * 86400, "1 yr ago")]
    public void Age_DescribesHowLongAgo(int secondsAgo, string expected)
    {
        var now = new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);
        Assert.Equal(expected, GitStashItem.Age(now.AddSeconds(-secondsAgo), now));
    }

    [GitFact]
    public async Task StashAll_WithMessage_ListsTheStash_AndCleansTheWorkTree()
    {
        using var repo = await GitTestRepo.CreateAsync();
        await repo.CommitFileAsync("GAME.BAS", "10 PRINT \"HI\"\n");
        var git = await repo.OpenAsync();
        repo.WriteFile("GAME.BAS", "10 PRINT \"CHANGED\"\n");
        await git.StageAsync(["GAME.BAS"]);
        repo.WriteFile("NEW.BAS", "10 END\n");

        Assert.True(await git.StashAsync(GitStashMode.All, "Sprite experiment"));

        Assert.Empty((await git.GetStatusAsync()).Changes);
        var stash = Assert.Single(await git.GetStashesAsync());
        Assert.Equal("Sprite experiment", stash.Message);
        Assert.Equal("main", stash.Branch);

        var files = await git.GetStashFilesAsync(stash);
        Assert.Equal(
            [("GAME.BAS", GitDisplayStatus.Modified), ("NEW.BAS", GitDisplayStatus.Untracked)],
            files.Select(f => (f.Path, f.Status)));
    }

    [GitFact]
    public async Task Stash_NothingToStash_ReturnsFalse()
    {
        using var repo = await GitTestRepo.CreateAsync();
        await repo.CommitFileAsync("GAME.BAS", "10 PRINT \"HI\"\n");
        var git = await repo.OpenAsync();

        Assert.False(await git.StashAsync(GitStashMode.All));
        Assert.Empty(await git.GetStashesAsync());
    }

    [GitFact]
    public async Task StashStaged_LeavesUnstagedChanges()
    {
        using var repo = await GitTestRepo.CreateAsync();
        await repo.CommitFileAsync("GAME.BAS", "10 PRINT \"HI\"\n");
        await repo.CommitFileAsync("LIB.BAS", "10 REM LIB\n");
        var git = await repo.OpenAsync();
        repo.WriteFile("GAME.BAS", "10 PRINT \"STAGED\"\n");
        await git.StageAsync(["GAME.BAS"]);
        repo.WriteFile("LIB.BAS", "10 REM UNSTAGED\n");

        try
        {
            Assert.True(await git.StashAsync(GitStashMode.Staged));
        }
        catch (GitCommandException ex) when (ex.Message.Contains("2.35"))
        {
            return; // this machine's Git is too old for --staged; the message says so
        }

        var change = Assert.Single((await git.GetStatusAsync()).Changes);
        Assert.Equal("LIB.BAS", change.Path);
        var stash = Assert.Single(await git.GetStashesAsync());
        Assert.Equal(["GAME.BAS"], (await git.GetStashFilesAsync(stash)).Select(f => f.Path));
    }

    [GitFact]
    public async Task ApplyStash_KeepsIt_PopRemovesIt()
    {
        using var repo = await GitTestRepo.CreateAsync();
        await repo.CommitFileAsync("GAME.BAS", "10 PRINT \"HI\"\n");
        var git = await repo.OpenAsync();
        string game = repo.WriteFile("GAME.BAS", "10 PRINT \"STASHED\"\n");
        await git.StashAsync(GitStashMode.All, "First");
        var stash = Assert.Single(await git.GetStashesAsync());

        await git.ApplyStashAsync(stash);
        Assert.Equal("10 PRINT \"STASHED\"\n", File.ReadAllText(game));
        Assert.Single(await git.GetStashesAsync());

        await git.DiscardAsync(["GAME.BAS"]);
        await git.PopStashAsync(stash);
        Assert.Equal("10 PRINT \"STASHED\"\n", File.ReadAllText(game));
        Assert.Empty(await git.GetStashesAsync());
    }

    [GitFact]
    public async Task PopStash_OlderStash_FindsItAfterTheIndexesShift()
    {
        using var repo = await GitTestRepo.CreateAsync();
        await repo.CommitFileAsync("GAME.BAS", "10 PRINT \"HI\"\n");
        await repo.CommitFileAsync("LIB.BAS", "10 REM LIB\n");
        var git = await repo.OpenAsync();

        string game = repo.WriteFile("GAME.BAS", "10 PRINT \"OLDER\"\n");
        await git.StashAsync(GitStashMode.All, "Older");
        repo.WriteFile("LIB.BAS", "10 REM NEWER\n");
        await git.StashAsync(GitStashMode.All, "Newer");

        var stashes = await git.GetStashesAsync();
        var older = stashes.Single(s => s.Message == "Older");
        Assert.Equal(1, older.Index);

        // Dropping the newer one moves "Older" to stash@{0}; the old object still finds it.
        await git.DropStashAsync(stashes.Single(s => s.Message == "Newer"));
        await git.PopStashAsync(older);

        Assert.Equal("10 PRINT \"OLDER\"\n", File.ReadAllText(game));
        Assert.Empty(await git.GetStashesAsync());
    }

    [GitFact]
    public async Task DropStash_AlreadyGone_ThrowsAndExplains()
    {
        using var repo = await GitTestRepo.CreateAsync();
        await repo.CommitFileAsync("GAME.BAS", "10 PRINT \"HI\"\n");
        var git = await repo.OpenAsync();
        repo.WriteFile("GAME.BAS", "10 PRINT \"STASHED\"\n");
        await git.StashAsync(GitStashMode.All, "Gone soon");
        repo.WriteFile("GAME.BAS", "10 PRINT \"STAYS\"\n");
        await git.StashAsync(GitStashMode.All, "Stays");
        var gone = (await git.GetStashesAsync()).Single(s => s.Message == "Gone soon");
        await repo.GitAsync("stash", "drop", "stash@{1}");

        var ex = await Assert.ThrowsAsync<GitCommandException>(() => git.DropStashAsync(gone));

        Assert.Contains("no longer exists", ex.Message);
        Assert.Equal("Stays", Assert.Single(await git.GetStashesAsync()).Message);
    }

    [GitFact]
    public async Task ClearStashes_RemovesThemAll()
    {
        using var repo = await GitTestRepo.CreateAsync();
        await repo.CommitFileAsync("GAME.BAS", "10 PRINT \"HI\"\n");
        var git = await repo.OpenAsync();
        repo.WriteFile("GAME.BAS", "10 PRINT \"ONE\"\n");
        await git.StashAsync(GitStashMode.All);
        repo.WriteFile("GAME.BAS", "10 PRINT \"TWO\"\n");
        await git.StashAsync(GitStashMode.All);
        Assert.Equal(2, (await git.GetStashesAsync()).Count);

        await git.ClearStashesAsync();

        Assert.Empty(await git.GetStashesAsync());
    }

    [GitFact]
    public async Task GetStashFileVersions_ReturnsBeforeAndAfter()
    {
        using var repo = await GitTestRepo.CreateAsync();
        await repo.CommitFileAsync("GAME.BAS", "10 PRINT \"HI\"\n");
        await repo.CommitFileAsync("OLD.BAS", "10 REM OLD\n");
        var git = await repo.OpenAsync();
        repo.WriteFile("GAME.BAS", "10 PRINT \"CHANGED\"\n");
        File.Delete(Path.Combine(repo.Root, "OLD.BAS"));
        repo.WriteFile("NEW.BAS", "10 END\n");
        await git.StashAsync(GitStashMode.All);
        var stash = Assert.Single(await git.GetStashesAsync());
        var files = (await git.GetStashFilesAsync(stash)).ToDictionary(f => f.Path);

        var (before, after) = await git.GetStashFileVersionsAsync(stash, files["GAME.BAS"]);
        Assert.Equal("10 PRINT \"HI\"\n", Text(before));
        Assert.Equal("10 PRINT \"CHANGED\"\n", Text(after));

        Assert.Equal(GitDisplayStatus.Deleted, files["OLD.BAS"].Status);
        (before, after) = await git.GetStashFileVersionsAsync(stash, files["OLD.BAS"]);
        Assert.Equal("10 REM OLD\n", Text(before));
        Assert.Null(after);

        (before, after) = await git.GetStashFileVersionsAsync(stash, files["NEW.BAS"]);
        Assert.Null(before);
        Assert.Equal("10 END\n", Text(after));
    }

    [GitFact]
    public async Task ApplyStash_NoStashes_Throws()
    {
        using var repo = await GitTestRepo.CreateAsync();
        await repo.CommitFileAsync("GAME.BAS", "10 PRINT \"HI\"\n");
        var git = await repo.OpenAsync();

        var ex = await Assert.ThrowsAsync<GitCommandException>(() => git.ApplyStashAsync());

        Assert.Contains("no stashes", ex.Message);
    }

    #endregion

    #region Private Methods

    private static string? Text(byte[]? bytes) =>
        bytes == null ? null : System.Text.Encoding.UTF8.GetString(bytes).Replace("\r\n", "\n");

    #endregion
}
