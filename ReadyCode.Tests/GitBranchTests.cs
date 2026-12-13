// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using ReadyCode.Git;
using Xunit;

namespace ReadyCode.Tests;

/// <summary>
/// Listing, creating, switching, renaming, deleting and merging branches, against real Git.
/// </summary>
public class GitBranchTests
{
    #region Public Methods

    [Fact]
    public void ParseBranchList_LocalFirst_SkipsRemoteHead()
    {
        const char Sep = '\u001f';
        string Line(params string[] fields) => string.Join(Sep, fields) + "\n";
        string output =
            Line("refs/heads/feature/sound", "feature/sound", "1a2b3c4", "1700000000", "", " ", "Add SID player") +
            Line("refs/heads/main", "main", "5d6e7f8", "1700000100", "origin/main", "*", "Title screen") +
            Line("refs/remotes/origin/HEAD", "origin", "5d6e7f8", "1700000100", "", " ", "Title screen") +
            Line("refs/remotes/origin/main", "origin/main", "5d6e7f8", "1700000100", "", " ", "Title screen");

        var branches = GitRepository.ParseBranchList(output);

        Assert.Equal(["feature/sound", "main", "origin/main"], branches.Select(b => b.Name));
        var main = branches[1];
        Assert.True(main.IsCurrent);
        Assert.False(main.IsRemote);
        Assert.Equal("origin/main", main.Upstream);
        Assert.Equal("Title screen", main.Subject);
        Assert.Equal("5d6e7f8", main.CommitId);
        Assert.Null(branches[0].Upstream);

        var remote = branches[2];
        Assert.True(remote.IsRemote);
        Assert.Equal("origin", remote.RemoteName);
        Assert.Equal("main", remote.LocalName);
    }

    [GitFact]
    public async Task CreateBranch_AndSwitch_ListsItAsCurrent()
    {
        using var repo = await GitTestRepo.CreateAsync();
        await repo.CommitFileAsync("GAME.BAS", "10 PRINT \"HI\"\n");
        var git = await repo.OpenAsync();

        await git.CreateBranchAsync("feature/sound", startPoint: null, switchTo: true);

        var branches = await git.GetBranchesAsync();
        Assert.Equal(["feature/sound", "main"], branches.Select(b => b.Name));
        Assert.Equal("feature/sound", branches.Single(b => b.IsCurrent).Name);
        Assert.Equal("feature/sound", (await git.GetStatusAsync()).Branch.Head);
    }

    [GitFact]
    public async Task CreateBranch_WithoutSwitching_StaysPut_AndStartsFromTheGivenBranch()
    {
        using var repo = await GitTestRepo.CreateAsync();
        await repo.CommitFileAsync("GAME.BAS", "10 PRINT \"HI\"\n", "First");
        var git = await repo.OpenAsync();
        await git.CreateBranchAsync("old", startPoint: null, switchTo: false);
        await repo.CommitFileAsync("LIB.BAS", "10 REM LIB\n", "Second");

        await git.CreateBranchAsync("from-old", startPoint: "old", switchTo: false);

        Assert.Equal("main", (await git.GetStatusAsync()).Branch.Head);
        Assert.Equal("First", (await repo.GitAsync("log", "-1", "--format=%s", "from-old")).Trim());
    }

    [GitFact]
    public async Task CreateBranch_OnUnbornBranch_Works()
    {
        using var repo = await GitTestRepo.CreateAsync();
        var git = await repo.OpenAsync();

        await git.CreateBranchAsync("develop", startPoint: null, switchTo: true);

        Assert.Equal("develop", (await git.GetStatusAsync()).Branch.Head);
    }

    [GitFact]
    public async Task ValidateBranchName_ExplainsProblems()
    {
        using var repo = await GitTestRepo.CreateAsync();
        await repo.CommitFileAsync("GAME.BAS", "10 PRINT \"HI\"\n");
        var git = await repo.OpenAsync();

        Assert.Null(await git.ValidateBranchNameAsync("feature/title-screen"));
        Assert.Contains("Enter a name", await git.ValidateBranchNameAsync("  "));
        Assert.Contains("spaces", await git.ValidateBranchNameAsync("title screen"));
        Assert.Contains("isn't a valid branch name", await git.ValidateBranchNameAsync("bad..name"));
        Assert.Contains("already exists", await git.ValidateBranchNameAsync("main"));
    }

    [GitFact]
    public async Task SwitchBranch_ChangesTheFiles()
    {
        using var repo = await GitTestRepo.CreateAsync();
        await repo.CommitFileAsync("GAME.BAS", "10 PRINT \"MAIN\"\n");
        var git = await repo.OpenAsync();
        await git.CreateBranchAsync("feature", startPoint: null, switchTo: true);
        await repo.CommitFileAsync("GAME.BAS", "10 PRINT \"FEATURE\"\n");

        var main = (await git.GetBranchesAsync()).Single(b => b.Name == "main");
        Assert.Equal("main", await git.SwitchBranchAsync(main));

        Assert.Equal("10 PRINT \"MAIN\"\n", File.ReadAllText(Path.Combine(repo.Root, "GAME.BAS")));
    }

    [GitFact]
    public async Task SwitchBranch_ToRemoteBranch_CreatesATrackingBranch()
    {
        using var remote = GitTestRepo.CreateFolder();
        await remote.GitAsync("init", "--quiet", "--bare", "--initial-branch=main");
        using var repo = await GitTestRepo.CreateAsync();
        await repo.GitAsync("remote", "add", "origin", remote.Root);
        await repo.CommitFileAsync("GAME.BAS", "10 PRINT \"HI\"\n");
        await repo.GitAsync("push", "--quiet", "origin", "HEAD:refs/heads/feature/sound");
        await repo.GitAsync("fetch", "--quiet", "origin");
        var git = await repo.OpenAsync();

        var remoteBranch = (await git.GetBranchesAsync()).Single(b => b.Name == "origin/feature/sound");
        Assert.Equal("feature/sound", await git.SwitchBranchAsync(remoteBranch));

        var status = (await git.GetStatusAsync()).Branch;
        Assert.Equal("feature/sound", status.Head);
        Assert.Equal("origin/feature/sound", status.Upstream);
    }

    [GitFact]
    public async Task RenameBranch_RenamesTheCurrentBranch()
    {
        using var repo = await GitTestRepo.CreateAsync();
        await repo.CommitFileAsync("GAME.BAS", "10 PRINT \"HI\"\n");
        var git = await repo.OpenAsync();

        await git.RenameBranchAsync("main", "trunk");

        Assert.Equal("trunk", (await git.GetStatusAsync()).Branch.Head);
        Assert.Equal(["trunk"], (await git.GetBranchesAsync()).Select(b => b.Name));
    }

    [GitFact]
    public async Task DeleteBranch_Unmerged_NeedsForce()
    {
        using var repo = await GitTestRepo.CreateAsync();
        await repo.CommitFileAsync("GAME.BAS", "10 PRINT \"HI\"\n");
        var git = await repo.OpenAsync();
        await git.CreateBranchAsync("experiment", startPoint: null, switchTo: true);
        await repo.CommitFileAsync("LIB.BAS", "10 REM ONLY HERE\n");
        await git.SwitchBranchAsync((await git.GetBranchesAsync()).Single(b => b.Name == "main"));

        var ex = await Assert.ThrowsAsync<GitCommandException>(() => git.DeleteBranchAsync("experiment", force: false));
        Assert.True(GitRepository.IsNotFullyMerged(ex));

        await git.DeleteBranchAsync("experiment", force: true);
        Assert.Equal(["main"], (await git.GetBranchesAsync()).Select(b => b.Name));
    }

    [GitFact]
    public async Task DeleteBranch_Merged_WorksWithoutForce()
    {
        using var repo = await GitTestRepo.CreateAsync();
        await repo.CommitFileAsync("GAME.BAS", "10 PRINT \"HI\"\n");
        var git = await repo.OpenAsync();
        await git.CreateBranchAsync("done", startPoint: null, switchTo: false);

        await git.DeleteBranchAsync("done", force: false);

        Assert.Equal(["main"], (await git.GetBranchesAsync()).Select(b => b.Name));
    }

    [GitFact]
    public async Task DeleteRemoteBranch_RemovesItFromTheRemote()
    {
        using var remote = GitTestRepo.CreateFolder();
        await remote.GitAsync("init", "--quiet", "--bare", "--initial-branch=main");
        using var repo = await GitTestRepo.CreateAsync();
        await repo.GitAsync("remote", "add", "origin", remote.Root);
        await repo.CommitFileAsync("GAME.BAS", "10 PRINT \"HI\"\n");
        await repo.GitAsync("push", "--quiet", "origin", "HEAD:refs/heads/old-idea");
        await repo.GitAsync("fetch", "--quiet", "origin");
        var git = await repo.OpenAsync();

        await git.DeleteRemoteBranchAsync((await git.GetBranchesAsync()).Single(b => b.Name == "origin/old-idea"));

        Assert.DoesNotContain("old-idea", await remote.GitAsync("branch", "--list"));
        Assert.DoesNotContain((await git.GetBranchesAsync()), b => b.Name == "origin/old-idea");
    }

    [GitFact]
    public async Task MergeBranch_Clean_Completes()
    {
        using var repo = await GitTestRepo.CreateAsync();
        await repo.CommitFileAsync("GAME.BAS", "10 PRINT \"HI\"\n");
        var git = await repo.OpenAsync();
        await git.CreateBranchAsync("feature", startPoint: null, switchTo: true);
        await repo.CommitFileAsync("LIB.BAS", "10 REM LIB\n");
        await git.SwitchBranchAsync((await git.GetBranchesAsync()).Single(b => b.Name == "main"));

        Assert.Equal(GitMergeOutcome.Merged, await git.MergeBranchAsync("feature"));

        Assert.True(File.Exists(Path.Combine(repo.Root, "LIB.BAS")));
        Assert.False(git.IsMergeInProgress);
    }

    [GitFact]
    public async Task MergeBranch_NothingNew_IsAlreadyUpToDate()
    {
        using var repo = await GitTestRepo.CreateAsync();
        await repo.CommitFileAsync("GAME.BAS", "10 PRINT \"HI\"\n");
        var git = await repo.OpenAsync();
        await git.CreateBranchAsync("dev1", startPoint: null, switchTo: true);
        string head = (await repo.GitAsync("rev-parse", "HEAD")).Trim();

        Assert.Equal(GitMergeOutcome.AlreadyUpToDate, await git.MergeBranchAsync("main"));

        Assert.Equal(head, (await repo.GitAsync("rev-parse", "HEAD")).Trim());
    }

    [GitFact]
    public async Task MergeBranch_Conflict_StopsWithMergeInProgress_AndAbortPutsItBack()
    {
        using var repo = await GitTestRepo.CreateAsync();
        await repo.CommitFileAsync("GAME.BAS", "10 PRINT \"HI\"\n");
        var git = await repo.OpenAsync();
        await git.CreateBranchAsync("feature", startPoint: null, switchTo: true);
        await repo.CommitFileAsync("GAME.BAS", "10 PRINT \"FEATURE\"\n", "Feature change");
        await git.SwitchBranchAsync((await git.GetBranchesAsync()).Single(b => b.Name == "main"));
        await repo.CommitFileAsync("GAME.BAS", "10 PRINT \"MAIN\"\n", "Main change");

        Assert.Equal(GitMergeOutcome.Conflicts, await git.MergeBranchAsync("feature"));

        Assert.True(git.IsMergeInProgress);
        Assert.Contains("feature", git.GetMergeMessage());
        Assert.Contains((await git.GetStatusAsync()).Changes, c => c.IsConflicted && c.Path == "GAME.BAS");

        await git.AbortMergeAsync();

        Assert.False(git.IsMergeInProgress);
        Assert.Null(git.GetMergeMessage());
        Assert.Equal("10 PRINT \"MAIN\"\n", File.ReadAllText(Path.Combine(repo.Root, "GAME.BAS")));
    }

    [GitFact]
    public async Task MergeBranch_ConflictResolved_CommitFinishesTheMerge()
    {
        using var repo = await GitTestRepo.CreateAsync();
        await repo.CommitFileAsync("GAME.BAS", "10 PRINT \"HI\"\n");
        var git = await repo.OpenAsync();
        await git.CreateBranchAsync("feature", startPoint: null, switchTo: true);
        await repo.CommitFileAsync("GAME.BAS", "10 PRINT \"FEATURE\"\n");
        await git.SwitchBranchAsync((await git.GetBranchesAsync()).Single(b => b.Name == "main"));
        await repo.CommitFileAsync("GAME.BAS", "10 PRINT \"MAIN\"\n");
        await git.MergeBranchAsync("feature");

        repo.WriteFile("GAME.BAS", "10 PRINT \"BOTH\"\n");
        await git.StageAsync(["GAME.BAS"]);
        await git.CommitAsync(git.GetMergeMessage()!);

        Assert.False(git.IsMergeInProgress);
        // A merge commit: two parents.
        Assert.Equal(2, (await repo.GitAsync("log", "-1", "--format=%P")).Trim().Split(' ').Length);
    }

    #endregion
}
