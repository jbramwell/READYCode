// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using ReadyCode.Diff;
using ReadyCode.Git;
using ReadyCode.Models;
using ReadyCode.Tokenizer;
using Xunit;

namespace ReadyCode.Tests;

/// <summary>
/// Integration tests for <see cref="GitRepository"/>, against real repositories in temp folders.
/// </summary>
public class GitRepositoryTests
{
    #region Public Methods

    [GitFact]
    public async Task DiscoverAsync_FromSubfolder_FindsTopLevel()
    {
        using var repo = await GitTestRepo.CreateAsync();
        string sub = Path.Combine(repo.Root, "src", "games");
        Directory.CreateDirectory(sub);

        var found = await GitRepository.DiscoverAsync(repo.Runner, sub);

        Assert.NotNull(found);
        Assert.Equal(Path.GetFullPath(repo.Root), found.Root, ignoreCase: true);
        Assert.True(Directory.Exists(found.GitDirectory));
    }

    [GitFact]
    public async Task DiscoverAsync_NotARepository_ReturnsNull()
    {
        using var folder = GitTestRepo.CreateFolder();

        Assert.Null(await GitRepository.DiscoverAsync(folder.Runner, folder.Root));
        Assert.Null(await GitRepository.DiscoverAsync(folder.Runner, Path.Combine(folder.Root, "missing")));
    }

    [GitFact]
    public async Task InitAsync_CreatesRepository()
    {
        using var folder = GitTestRepo.CreateFolder();

        var repo = await GitRepository.InitAsync(folder.Runner, folder.Root);

        Assert.True(Directory.Exists(Path.Combine(folder.Root, ".git")));
        Assert.True((await repo.GetStatusAsync()).Branch.IsUnborn);
    }

    [GitFact]
    public async Task DiscoverAsync_FolderOwnedByAnotherAccount_ThrowsUnsafeRepository()
    {
        using var repo = await GitTestRepo.CreateAsync();
        AssumeDifferentOwner(repo);

        var ex = await Assert.ThrowsAsync<GitUnsafeRepositoryException>(() => GitRepository.DiscoverAsync(repo.Runner, repo.Root));

        Assert.Equal(Path.GetFullPath(repo.Root), Path.GetFullPath(ex.RepositoryPath));
    }

    [GitFact]
    public async Task InitAsync_FolderOwnedByAnotherAccount_CreatesRepositoryThenThrowsUnsafeRepository()
    {
        using var folder = GitTestRepo.CreateFolder();
        AssumeDifferentOwner(folder);

        await Assert.ThrowsAsync<GitUnsafeRepositoryException>(() => GitRepository.InitAsync(folder.Runner, folder.Root));

        Assert.True(Directory.Exists(Path.Combine(folder.Root, ".git")));
    }

    [GitFact]
    public async Task TrustFolderAsync_LetsGitOpenTheRepository()
    {
        using var repo = await GitTestRepo.CreateAsync();
        AssumeDifferentOwner(repo);
        var ex = await Assert.ThrowsAsync<GitUnsafeRepositoryException>(() => GitRepository.DiscoverAsync(repo.Runner, repo.Root));

        await GitRepository.TrustFolderAsync(repo.Runner, ex.RepositoryPath);

        Assert.NotNull(await GitRepository.DiscoverAsync(repo.Runner, repo.Root));
        string globalConfig = File.ReadAllText(repo.GlobalConfigPath);
        Assert.Contains("[safe]", globalConfig);
        Assert.Contains(ex.RepositoryPath, globalConfig);
    }

    [Theory]
    [InlineData("fatal: detected dubious ownership in repository at 'C:/src/C64 Sample Programs'\n'C:/src/C64 Sample Programs' is owned by:\n", "C:/src/C64 Sample Programs")]
    [InlineData("fatal: detected dubious ownership in repository at 'D:/Games'\r\nTo add an exception for this directory, call:\r\n", "D:/Games")]
    [InlineData("fatal: not a git repository (or any of the parent directories): .git\n", null)]
    [InlineData("", null)]
    public void ParseUnsafeRepositoryPath_ReadsGitsMessage(string stdErr, string? expected)
    {
        Assert.Equal(expected, GitRepository.ParseUnsafeRepositoryPath(stdErr));
    }

    [GitFact]
    public async Task StageUnstageCommit_RoundTrip()
    {
        using var repo = await GitTestRepo.CreateAsync();
        await repo.CommitFileAsync("GAME.BAS", "10 PRINT \"HI\"\n");
        var git = await repo.OpenAsync();

        repo.WriteFile("GAME.BAS", "10 PRINT \"HELLO\"\n");
        repo.WriteFile("NEW.BAS", "10 END\n");

        var status = await git.GetStatusAsync();
        Assert.All(status.Changes, c => Assert.True(c.HasUnstagedChanges));
        Assert.Contains(status.Changes, c => c.Path == "NEW.BAS" && c.IsUntracked);

        await git.StageAsync(["GAME.BAS", "NEW.BAS"]);
        status = await git.GetStatusAsync();
        Assert.All(status.Changes, c => Assert.True(c.HasStagedChanges && !c.HasUnstagedChanges));

        await git.UnstageAsync(["NEW.BAS"], isUnbornBranch: false);
        status = await git.GetStatusAsync();
        Assert.True(status.Changes.Single(c => c.Path == "NEW.BAS").IsUntracked);

        await git.CommitAsync("Say hello");
        status = await git.GetStatusAsync();
        Assert.Equal("NEW.BAS", Assert.Single(status.Changes).Path);
        Assert.Equal("Say hello", (await repo.GitAsync("log", "-1", "--format=%s")).Trim());
    }

    [GitFact]
    public async Task StageAsync_Deletion_IsStaged()
    {
        using var repo = await GitTestRepo.CreateAsync();
        await repo.CommitFileAsync("OLD.BAS", "10 END\n");
        var git = await repo.OpenAsync();

        File.Delete(Path.Combine(repo.Root, "OLD.BAS"));
        await git.StageAsync(["OLD.BAS"]);

        var change = Assert.Single((await git.GetStatusAsync()).Changes);
        Assert.Equal(GitDisplayStatus.Deleted, change.StagedStatus);
    }

    [GitFact]
    public async Task StageAsync_FileNamesThatLookLikePatterns_MatchOnlyThemselves()
    {
        using var repo = await GitTestRepo.CreateAsync();
        repo.WriteFile("[1].bas", "10 END\n");
        repo.WriteFile("1.bas", "10 END\n");
        var git = await repo.OpenAsync();

        await git.StageAsync(["[1].bas"]);

        var status = await git.GetStatusAsync();
        Assert.True(status.Changes.Single(c => c.Path == "[1].bas").HasStagedChanges);
        Assert.True(status.Changes.Single(c => c.Path == "1.bas").IsUntracked);
    }

    [GitFact]
    public async Task StageAsync_ThousandPaths_AllStaged()
    {
        using var repo = await GitTestRepo.CreateAsync();
        var paths = Enumerable.Range(0, 1000).Select(i => $"files/a fairly long file name number {i:D4}.bas").ToList();
        foreach (string path in paths) repo.WriteFile(path, "10 END\n");
        var git = await repo.OpenAsync();

        await git.StageAsync(paths);

        var status = await git.GetStatusAsync();
        Assert.Equal(1000, status.Changes.Count(c => c.HasStagedChanges));
    }

    [GitFact]
    public async Task UnstageAsync_UnbornBranch_RemovesFromIndex()
    {
        using var repo = await GitTestRepo.CreateAsync();
        repo.WriteFile("FIRST.BAS", "10 END\n");
        var git = await repo.OpenAsync();
        await git.StageAsync(["FIRST.BAS"]);

        await git.UnstageAsync(["FIRST.BAS"], isUnbornBranch: true);

        var change = Assert.Single((await git.GetStatusAsync()).Changes);
        Assert.True(change.IsUntracked);
        Assert.True(File.Exists(Path.Combine(repo.Root, "FIRST.BAS")));
    }

    [GitFact]
    public async Task StashUnstaged_KeepsStagedChanges_AndPopBringsTheRestBack()
    {
        using var repo = await GitTestRepo.CreateAsync();
        await repo.CommitFileAsync("GAME.BAS", "10 PRINT \"HI\"\n");
        await repo.CommitFileAsync("LIB.BAS", "10 REM LIB\n");
        var git = await repo.OpenAsync();
        string game = repo.WriteFile("GAME.BAS", "10 PRINT \"STAGED\"\n");
        await git.StageAsync(["GAME.BAS"]);
        string lib = repo.WriteFile("LIB.BAS", "10 REM UNSTAGED\n");
        string extra = repo.WriteFile("NEW.BAS", "10 END\n");

        await git.StashUnstagedAsync();

        var status = await git.GetStatusAsync();
        var change = Assert.Single(status.Changes);
        Assert.Equal("GAME.BAS", change.Path);
        Assert.True(change.HasStagedChanges && !change.HasUnstagedChanges);
        Assert.Equal("10 PRINT \"STAGED\"\n", File.ReadAllText(game));
        Assert.Equal("10 REM LIB\n", File.ReadAllText(lib));
        Assert.False(File.Exists(extra));
        Assert.Equal(["GAME.BAS", "LIB.BAS", "NEW.BAS"], (await git.GetLatestStashPathsAsync()).Order());

        await git.CommitAsync("Commit the staged part");
        await git.PopStashAsync();

        Assert.Equal("10 REM UNSTAGED\n", File.ReadAllText(lib));
        Assert.Equal("10 END\n", File.ReadAllText(extra));
        Assert.Empty(await git.GetLatestStashPathsAsync());
    }

    [GitFact]
    public async Task PushAsync_NoUpstream_PublishesBranch_ThenPushesToIt()
    {
        using var remote = await CreateBareRemoteAsync();
        using var repo = await GitTestRepo.CreateAsync();
        await repo.GitAsync("remote", "add", "origin", remote.Root);
        await repo.CommitFileAsync("GAME.BAS", "10 PRINT \"HI\"\n");
        var git = await repo.OpenAsync();

        Assert.Equal("origin/main", await git.PushAsync((await git.GetStatusAsync()).Branch));

        var branch = (await git.GetStatusAsync()).Branch;
        Assert.Equal("origin/main", branch.Upstream);
        Assert.Equal(0, branch.Ahead);

        await repo.CommitFileAsync("GAME.BAS", "10 PRINT \"AGAIN\"\n", "Second");
        Assert.Equal(1, (await git.GetStatusAsync()).Branch.Ahead);
        await git.PushAsync((await git.GetStatusAsync()).Branch);

        Assert.Equal(0, (await git.GetStatusAsync()).Branch.Ahead);
        Assert.Equal("Second", (await remote.GitAsync("log", "-1", "--format=%s", "main")).Trim());
    }

    [GitFact]
    public async Task PushAsync_NoRemote_ThrowsWithExplanation()
    {
        using var repo = await GitTestRepo.CreateAsync();
        await repo.CommitFileAsync("GAME.BAS", "10 PRINT \"HI\"\n");
        var git = await repo.OpenAsync();

        var ex = await Assert.ThrowsAsync<GitCommandException>(async () => await git.PushAsync((await git.GetStatusAsync()).Branch));

        Assert.Contains("no remote", ex.Message);
    }

    [GitFact]
    public async Task PushAsync_NoCommits_ThrowsWithExplanation()
    {
        using var repo = await GitTestRepo.CreateAsync();
        var git = await repo.OpenAsync();

        var ex = await Assert.ThrowsAsync<GitCommandException>(async () => await git.PushAsync((await git.GetStatusAsync()).Branch));

        Assert.Contains("Make a commit first", ex.Message);
    }

    [GitFact]
    public async Task FetchAndPull_BringInCommitsPushedFromAnotherClone()
    {
        using var remote = await CreateBareRemoteAsync();
        using var repo = await GitTestRepo.CreateAsync();
        await repo.GitAsync("remote", "add", "origin", remote.Root);
        await repo.CommitFileAsync("GAME.BAS", "10 PRINT \"HI\"\n");
        var git = await repo.OpenAsync();
        await git.PushAsync((await git.GetStatusAsync()).Branch);

        using var other = GitTestRepo.CreateFolder();
        await other.GitAsync("clone", "--quiet", remote.Root, ".");
        await other.GitAsync("config", "user.name", "Other User");
        await other.GitAsync("config", "user.email", "other@example.com");
        await other.CommitFileAsync("LIB.BAS", "10 REM LIB\n", "From the other clone");
        await other.GitAsync("push", "--quiet");

        await git.FetchAsync();
        Assert.Equal(1, (await git.GetStatusAsync()).Branch.Behind);

        await git.PullAsync();
        Assert.Equal(0, (await git.GetStatusAsync()).Branch.Behind);
        Assert.True(File.Exists(Path.Combine(repo.Root, "LIB.BAS")));
    }

    [GitFact]
    public async Task FetchInBackgroundAsync_DefaultRemote_FetchesTheBranchesRemote()
    {
        using var remote = await CreateBareRemoteAsync();
        using var repo = await GitTestRepo.CreateAsync();
        await repo.GitAsync("remote", "add", "upstream", remote.Root);
        await repo.CommitFileAsync("GAME.BAS", "10 PRINT \"HI\"\n");
        var git = await repo.OpenAsync();
        var branch = (await git.GetStatusAsync()).Branch;
        await git.PushAsync(branch);

        using var other = GitTestRepo.CreateFolder();
        await other.GitAsync("clone", "--quiet", remote.Root, ".");
        await other.GitAsync("config", "user.name", "Other User");
        await other.GitAsync("config", "user.email", "other@example.com");
        await other.CommitFileAsync("LIB.BAS", "10 REM LIB\n", "From the other clone");
        await other.GitAsync("push", "--quiet");

        // Not "origin": the branch's own remote is the default.
        Assert.True(await git.FetchInBackgroundAsync(allRemotes: false, branch.Head));

        Assert.Equal(1, (await git.GetStatusAsync()).Branch.Behind);
        Assert.False(File.Exists(Path.Combine(repo.Root, "LIB.BAS")));
    }

    [GitFact]
    public async Task FetchInBackgroundAsync_AllRemotes_FetchesEveryRemote()
    {
        using var first = await CreateBareRemoteAsync();
        using var second = await CreateBareRemoteAsync();
        using var repo = await GitTestRepo.CreateAsync();
        await repo.CommitFileAsync("GAME.BAS", "10 PRINT \"HI\"\n");
        await repo.GitAsync("remote", "add", "origin", first.Root);
        await repo.GitAsync("remote", "add", "backup", second.Root);
        await repo.GitAsync("push", "--quiet", "backup", "HEAD:refs/heads/side");
        var git = await repo.OpenAsync();

        Assert.True(await git.FetchInBackgroundAsync(allRemotes: true, head: null));

        Assert.Contains("backup/side", await repo.GitAsync("branch", "-r"));
    }

    [GitFact]
    public async Task FetchInBackgroundAsync_NoRemote_ReturnsFalse()
    {
        using var repo = await GitTestRepo.CreateAsync();
        await repo.CommitFileAsync("GAME.BAS", "10 PRINT \"HI\"\n");
        var git = await repo.OpenAsync();

        Assert.False(await git.FetchInBackgroundAsync(allRemotes: false, head: "main"));
        Assert.False(await git.FetchInBackgroundAsync(allRemotes: true, head: "main"));
    }

    [GitFact]
    public async Task FetchInBackgroundAsync_UnreachableRemote_Throws()
    {
        using var repo = await GitTestRepo.CreateAsync();
        await repo.CommitFileAsync("GAME.BAS", "10 PRINT \"HI\"\n");
        await repo.GitAsync("remote", "add", "origin", Path.Combine(repo.Root, "no-such-remote"));
        var git = await repo.OpenAsync();

        await Assert.ThrowsAsync<GitCommandException>(() => git.FetchInBackgroundAsync(allRemotes: false, head: null));
    }

    [GitFact]
    public async Task PullAsync_Merge_WhenDiverged_MakesMergeCommit()
    {
        var (remote, other, repo, git) = await CreateDivergedAsync();
        using (remote) using (other) using (repo)
        {
            await git.PullAsync(GitPullMode.Merge);

            Assert.Equal("2", await ParentCountAsync(repo));
            Assert.True(File.Exists(Path.Combine(repo.Root, "LIB.BAS")));
        }
    }

    [GitFact]
    public async Task PullAsync_Rebase_WhenDiverged_KeepsHistoryLinear()
    {
        var (remote, other, repo, git) = await CreateDivergedAsync();
        using (remote) using (other) using (repo)
        {
            await git.PullAsync(GitPullMode.Rebase);

            Assert.Equal("1", await ParentCountAsync(repo));
            var branch = (await git.GetStatusAsync()).Branch;
            Assert.Equal((1, 0), (branch.Ahead, branch.Behind));
            Assert.True(File.Exists(Path.Combine(repo.Root, "LIB.BAS")));
        }
    }

    [GitFact]
    public async Task PullAsync_FastForwardOnly_WhenDiverged_ThrowsAndExplains()
    {
        var (remote, other, repo, git) = await CreateDivergedAsync();
        using (remote) using (other) using (repo)
        {
            var ex = await Assert.ThrowsAsync<GitCommandException>(() => git.PullAsync(GitPullMode.FastForwardOnly));

            Assert.Contains("Preferences", ex.Message);
            Assert.False(File.Exists(Path.Combine(repo.Root, "LIB.BAS")));
        }
    }

    [GitFact]
    public async Task PullAsync_GitConfig_FollowsPullRebase()
    {
        var (remote, other, repo, git) = await CreateDivergedAsync();
        using (remote) using (other) using (repo)
        {
            await repo.GitAsync("config", "pull.rebase", "true");

            await git.PullAsync(GitPullMode.GitConfig);

            Assert.Equal("1", await ParentCountAsync(repo));
        }
    }

    // A clone and its remote that have each gained a commit the other doesn't have.
    private static async Task<(GitTestRepo Remote, GitTestRepo Other, GitTestRepo Repo, GitRepository Git)> CreateDivergedAsync()
    {
        var remote = await CreateBareRemoteAsync();
        var repo = await GitTestRepo.CreateAsync();
        await repo.GitAsync("remote", "add", "origin", remote.Root);
        await repo.CommitFileAsync("GAME.BAS", "10 REM GAME", "First");
        var git = await repo.OpenAsync();
        await git.PushAsync((await git.GetStatusAsync()).Branch);

        var other = GitTestRepo.CreateFolder();
        await other.GitAsync("clone", "--quiet", remote.Root, ".");
        await other.GitAsync("config", "user.name", "Other User");
        await other.GitAsync("config", "user.email", "other@example.com");
        await other.CommitFileAsync("LIB.BAS", "10 REM LIB", "From the other clone");
        await other.GitAsync("push", "--quiet");

        await repo.CommitFileAsync("MORE.BAS", "10 REM MORE", "Local commit");
        return (remote, other, repo, git);
    }

    // How many parents HEAD has: 2 for a merge commit.
    private static async Task<string> ParentCountAsync(GitTestRepo repo) =>
        (await repo.GitAsync("log", "-1", "--format=%P", "HEAD")).Split(' ', StringSplitOptions.RemoveEmptyEntries).Length.ToString();

    [GitFact]
    public async Task CommitAsync_Amend_ReplacesLastCommit()
    {
        using var repo = await GitTestRepo.CreateAsync();
        await repo.CommitFileAsync("GAME.BAS", "10 PRINT \"HI\"\n", "First");
        await repo.CommitFileAsync("GAME.BAS", "10 PRINT \"TYPO\"\n", "Second");
        var git = await repo.OpenAsync();

        repo.WriteFile("GAME.BAS", "10 PRINT \"FIXED\"\n");
        await git.StageAsync(["GAME.BAS"]);
        await git.CommitAsync("", amend: true);

        Assert.Equal("2", (await repo.GitAsync("rev-list", "--count", "HEAD")).Trim());
        Assert.Equal("Second", (await repo.GitAsync("log", "-1", "--format=%s")).Trim());
        Assert.Contains("FIXED", await repo.GitAsync("show", "HEAD:GAME.BAS"));

        await git.CommitAsync("Second, reworded", amend: true);
        Assert.Equal("2", (await repo.GitAsync("rev-list", "--count", "HEAD")).Trim());
        Assert.Equal("Second, reworded", (await repo.GitAsync("log", "-1", "--format=%s")).Trim());
    }

    [GitFact]
    public async Task GetRemotesAndUrl_ListTheRemotes()
    {
        using var repo = await GitTestRepo.CreateAsync();
        var git = await repo.OpenAsync();
        Assert.Empty(await git.GetRemotesAsync());

        await repo.GitAsync("remote", "add", "origin", "git@github.com:someone/project.git");

        Assert.Equal(["origin"], await git.GetRemotesAsync());
        Assert.Equal("git@github.com:someone/project.git", await git.GetRemoteUrlAsync("origin"));
        Assert.Null(await git.GetRemoteUrlAsync("upstream"));
    }

    [GitFact]
    public async Task PopStashAsync_NoStash_Throws()
    {
        using var repo = await GitTestRepo.CreateAsync();
        await repo.CommitFileAsync("GAME.BAS", "10 PRINT \"HI\"\n");
        var git = await repo.OpenAsync();

        await Assert.ThrowsAsync<GitCommandException>(() => git.PopStashAsync());
    }

    [GitFact]
    public async Task DiscardAsync_RestoresCommittedContent()
    {
        using var repo = await GitTestRepo.CreateAsync();
        await repo.CommitFileAsync("GAME.BAS", "10 PRINT \"HI\"\n");
        var git = await repo.OpenAsync();
        string path = repo.WriteFile("GAME.BAS", "10 PRINT \"CHANGED\"\n");

        await git.DiscardAsync(["GAME.BAS"]);

        Assert.Equal("10 PRINT \"HI\"\n", File.ReadAllText(path));
        Assert.Empty((await git.GetStatusAsync()).Changes);
    }

    [GitFact]
    public async Task CommitAsync_MultiLineUnicodeMessage_KeptExactly()
    {
        using var repo = await GitTestRepo.CreateAsync();
        repo.WriteFile("GAME.BAS", "10 END\n");
        var git = await repo.OpenAsync();
        await git.StageAsync(["GAME.BAS"]);

        const string message = "Add π ← game\n\n# not a comment: keep this line\nSecond paragraph";
        await git.CommitAsync(message);

        Assert.Equal(message, (await repo.GitAsync("log", "-1", "--format=%B")).TrimEnd('\n'));
    }

    [GitFact]
    public async Task CommitAsync_NoIdentity_ReportsMissingIdentity()
    {
        using var repo = await GitTestRepo.CreateAsync();
        await repo.GitAsync("config", "--unset", "user.name");
        await repo.GitAsync("config", "--unset", "user.email");
        // Without this, Git may invent an identity from the computer and user name.
        await repo.GitAsync("config", "user.useConfigOnly", "true");
        repo.WriteFile("GAME.BAS", "10 END\n");
        var git = await repo.OpenAsync();
        await git.StageAsync(["GAME.BAS"]);

        var ex = await Assert.ThrowsAsync<GitCommandException>(() => git.CommitAsync("First"));
        Assert.True(ex.IsMissingIdentity, ex.StdErr);

        await git.SetIdentityAsync("Fixed User", "fixed@example.com", global: false);
        await git.CommitAsync("First");
        Assert.Equal("Fixed User", (await repo.GitAsync("log", "-1", "--format=%an")).Trim());
    }

    [GitFact]
    public async Task CommitAsync_NothingStaged_Throws()
    {
        using var repo = await GitTestRepo.CreateAsync();
        await repo.CommitFileAsync("GAME.BAS", "10 END\n");
        var git = await repo.OpenAsync();

        await Assert.ThrowsAsync<GitCommandException>(() => git.CommitAsync("Nothing"));
    }

    [GitFact]
    public async Task GetFileBytesAsync_BinaryPrg_RoundTripsAndDiffsAsBasic()
    {
        using var repo = await GitTestRepo.CreateAsync();
        byte[] committed = new PrgConverter().ConvertToPrg("10 PRINT \"HI\"\n20 GOTO 10");
        File.WriteAllBytes(Path.Combine(repo.Root, "GAME.PRG"), committed);
        await repo.GitAsync("add", "GAME.PRG");
        await repo.GitAsync("commit", "-m", "Add game");
        var git = await repo.OpenAsync();

        byte[] working = new PrgConverter().ConvertToPrg("10 PRINT \"HELLO\"\n20 GOTO 10");
        File.WriteAllBytes(Path.Combine(repo.Root, "GAME.PRG"), working);

        byte[]? head = await git.GetFileBytesAsync("HEAD", "GAME.PRG");
        Assert.Equal(committed, head);
        Assert.Null(await git.GetFileBytesAsync("HEAD", "MISSING.PRG"));

        // What the diff tab shows: both sides detokenized to BASIC text.
        var left  = CompareFileResolver.Resolve("GAME.PRG (HEAD)", head!, C64UFileKind.Prg);
        var right = CompareFileResolver.Resolve("GAME.PRG", working, C64UFileKind.Prg);
        Assert.Contains("PRINT \"HI\"", left.Text);
        Assert.Contains("PRINT \"HELLO\"", right.Text);
    }

    [GitFact]
    public async Task GetFileBytesAsync_EmptyRevision_ReadsStagedVersion()
    {
        using var repo = await GitTestRepo.CreateAsync();
        await repo.CommitFileAsync("GAME.BAS", "committed\n");
        var git = await repo.OpenAsync();
        repo.WriteFile("GAME.BAS", "staged\n");
        await git.StageAsync(["GAME.BAS"]);
        repo.WriteFile("GAME.BAS", "working\n");

        byte[]? staged = await git.GetFileBytesAsync(string.Empty, "GAME.BAS");

        Assert.Equal("staged\n", System.Text.Encoding.UTF8.GetString(staged!));
    }

    [GitFact]
    public async Task ToRelativePath_And_ToFullPath_RoundTrip()
    {
        using var repo = await GitTestRepo.CreateAsync();
        var git = await repo.OpenAsync();
        string full = Path.Combine(repo.Root, "src", "GAME.BAS");

        Assert.Equal("src/GAME.BAS", git.ToRelativePath(full));
        Assert.Equal(full, git.ToFullPath("src/GAME.BAS"), ignoreCase: true);
        Assert.Null(git.ToRelativePath(Path.GetTempPath()));
        Assert.Null(git.ToRelativePath(repo.Root));
    }

    #endregion

    #region Private Methods

    // Git's own test hook: treats every repository as owned by another account, as a folder
    // created by a different Windows user (or copied from another machine) is.
    private static void AssumeDifferentOwner(GitTestRepo repo) =>
        repo.Runner.EnvironmentOverrides["GIT_TEST_ASSUME_DIFFERENT_OWNER"] = "1";

    // An empty bare repository to use as "origin".
    private static async Task<GitTestRepo> CreateBareRemoteAsync()
    {
        var remote = GitTestRepo.CreateFolder();
        await remote.GitAsync("init", "--quiet", "--bare", "--initial-branch=main");
        return remote;
    }

    #endregion
}
