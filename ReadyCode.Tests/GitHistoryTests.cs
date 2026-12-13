// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text;
using ReadyCode.Git;
using Xunit;

namespace ReadyCode.Tests;

/// <summary>
/// Reading the commit history and what each commit changed, for the Source Control Graph.
/// </summary>
public class GitHistoryTests
{
    #region Public Methods

    [Fact]
    public void ParseLog_ReadsFields_AndDecorations()
    {
        const char F = '\u001f';
        const char R = '\u001e';
        string output =
            string.Join(F, "aaaa1111", "aaaa111", "bbbb2222", "Ada", "ada@example.com", "1700000100",
                "HEAD -> main, origin/main, origin/HEAD, tag: v1.0", "Title screen") + R + "\n" +
            string.Join(F, "bbbb2222", "bbbb222", "", "Bob", "bob@example.com", "1700000000", "", "First") + R + "\n";

        var commits = GitRepository.ParseLog(output);

        Assert.Equal(2, commits.Count);
        var top = commits[0];
        Assert.Equal("aaaa1111", top.Id);
        Assert.Equal("aaaa111", top.ShortId);
        Assert.Equal(["bbbb2222"], top.ParentIds);
        Assert.Equal("Ada", top.AuthorName);
        Assert.Equal("ada@example.com", top.AuthorEmail);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1700000100), top.Authored);
        Assert.Equal("main", top.HeadBranch);
        Assert.Equal(["main", "origin/main", "tag: v1.0"], top.Refs);
        Assert.Equal("Title screen", top.Subject);
        Assert.False(top.IsMerge);

        Assert.Empty(commits[1].ParentIds);
        Assert.Empty(commits[1].Refs);
        Assert.Null(commits[1].HeadBranch);
    }

    [Fact]
    public void ParseLog_DetachedHead_HasNoBranchLabel()
    {
        const char F = '\u001f';
        string output = string.Join(F, "aaaa1111", "aaaa111", "p1 p2", "Ada", "a@x", "1700000000", "HEAD, feature", "Merge") + '\u001e';

        var commit = Assert.Single(GitRepository.ParseLog(output));

        Assert.Equal("HEAD", commit.HeadBranch);
        Assert.Equal(["feature"], commit.Refs);
        Assert.True(commit.IsMerge);
    }

    [GitFact]
    public async Task GetLog_NewestFirst_InPages()
    {
        using var repo = await GitTestRepo.CreateAsync();
        for (int i = 1; i <= 5; i++)
            await repo.CommitFileAsync("GAME.BAS", $"{i * 10} PRINT {i}\n", $"Commit {i}");
        var git = await repo.OpenAsync();

        var first = await git.GetLogAsync(["HEAD"], skip: 0, count: 3);
        var rest = await git.GetLogAsync(["HEAD"], skip: 3, count: 3);

        Assert.Equal(["Commit 5", "Commit 4", "Commit 3"], first.Select(c => c.Subject));
        Assert.Equal(["Commit 2", "Commit 1"], rest.Select(c => c.Subject));
        Assert.Equal("main", first[0].HeadBranch);
        Assert.Contains("main", first[0].Refs);
        Assert.Empty(rest[1].ParentIds);
    }

    [GitFact]
    public async Task GetLog_OtherBranch_ShowsItsCommits()
    {
        using var repo = await GitTestRepo.CreateAsync();
        await repo.CommitFileAsync("GAME.BAS", "10 PRINT 1\n", "On main");
        await repo.GitAsync("switch", "--quiet", "-c", "feature");
        await repo.CommitFileAsync("SOUND.BAS", "10 POKE 54296,15\n", "On feature");
        await repo.GitAsync("switch", "--quiet", "main");
        var git = await repo.OpenAsync();

        var log = await git.GetLogAsync(["feature"], 0, 10);

        Assert.Equal(["On feature", "On main"], log.Select(c => c.Subject));
        Assert.Contains("feature", log[0].Refs);
        Assert.Null(log[0].HeadBranch);
    }

    [GitFact]
    public async Task GetLog_AllBranches_ListsChildrenBeforeParents()
    {
        using var repo = await GitTestRepo.CreateAsync();
        await repo.CommitFileAsync("GAME.BAS", "10 PRINT 1\n", "On main");
        await repo.GitAsync("switch", "--quiet", "-c", "feature");
        await repo.CommitFileAsync("SOUND.BAS", "10 POKE 54296,15\n", "On feature");
        await repo.GitAsync("switch", "--quiet", "main");
        await repo.CommitFileAsync("TITLE.BAS", "10 PRINT \"TITLE\"\n", "Main again");
        var git = await repo.OpenAsync();

        var log = await git.GetLogAsync(["--branches", "--remotes", "--tags", "HEAD"], 0, 10);

        Assert.Equal(3, log.Count);
        Assert.Equal("On main", log[^1].Subject);
        Assert.Equal(["Main again", "On feature"], log.Take(2).Select(c => c.Subject).Order());
    }

    [GitFact]
    public async Task GetLog_NoCommitsYet_IsEmpty()
    {
        using var repo = await GitTestRepo.CreateAsync();
        var git = await repo.OpenAsync();

        Assert.Empty(await git.GetLogAsync(["HEAD"], 0, 10));
        Assert.Empty(await git.GetLogAsync(["--branches", "--remotes", "--tags", "HEAD"], 0, 10));
    }

    [GitFact]
    public async Task GetLog_UnknownBranch_Throws()
    {
        using var repo = await GitTestRepo.CreateAsync();
        await repo.CommitFileAsync("GAME.BAS", "10 PRINT 1\n");
        var git = await repo.OpenAsync();

        await Assert.ThrowsAsync<GitCommandException>(() => git.GetLogAsync(["no-such-branch"], 0, 10));
    }

    [GitFact]
    public async Task GetCommitMessage_ReturnsTheWholeMessage()
    {
        using var repo = await GitTestRepo.CreateAsync();
        await repo.CommitFileAsync("GAME.BAS", "10 PRINT 1\n", "Title screen\n\nDraws the logo — and plays a tune.");
        var git = await repo.OpenAsync();
        var commit = (await git.GetLogAsync(["HEAD"], 0, 1))[0];

        string message = await git.GetCommitMessageAsync(commit.Id);

        Assert.Equal("Title screen", commit.Subject);
        Assert.Equal("Title screen\n\nDraws the logo — and plays a tune.", message.Replace("\r\n", "\n"));
    }

    [GitFact]
    public async Task GetCommitFiles_FirstCommit_ListsEveryFileAsAdded()
    {
        using var repo = await GitTestRepo.CreateAsync();
        repo.WriteFile("GAME.BAS", "10 PRINT 1\n");
        repo.WriteFile("src/SOUND.BAS", "10 POKE 54296,15\n");
        await repo.GitAsync("add", "--all");
        await repo.GitAsync("commit", "--quiet", "-m", "First");
        var git = await repo.OpenAsync();
        var commit = (await git.GetLogAsync(["HEAD"], 0, 1))[0];

        var files = await git.GetCommitFilesAsync(commit);

        Assert.Equal(["GAME.BAS", "src/SOUND.BAS"], files.Select(f => f.Path));
        Assert.All(files, f => Assert.Equal(GitDisplayStatus.Added, f.Status));
    }

    [GitFact]
    public async Task GetCommitFiles_LaterCommit_ListsAddedModifiedAndDeleted()
    {
        using var repo = await GitTestRepo.CreateAsync();
        repo.WriteFile("GAME.BAS", "10 PRINT 1\n");
        repo.WriteFile("OLD.BAS", "10 END\n");
        await repo.GitAsync("add", "--all");
        await repo.GitAsync("commit", "--quiet", "-m", "First");

        repo.WriteFile("GAME.BAS", "10 PRINT 2\n");
        repo.WriteFile("NEW.BAS", "10 REM\n");
        await repo.GitAsync("rm", "--quiet", "OLD.BAS");
        await repo.GitAsync("add", "--all");
        await repo.GitAsync("commit", "--quiet", "-m", "Second");
        var git = await repo.OpenAsync();
        var commit = (await git.GetLogAsync(["HEAD"], 0, 1))[0];

        var files = await git.GetCommitFilesAsync(commit);

        Assert.Equal(
            [("GAME.BAS", GitDisplayStatus.Modified), ("NEW.BAS", GitDisplayStatus.Added), ("OLD.BAS", GitDisplayStatus.Deleted)],
            files.Select(f => (f.Path, f.Status)));
    }

    [GitFact]
    public async Task GetCommitFiles_Merge_ListsWhatTheMergeBroughtIn()
    {
        using var repo = await GitTestRepo.CreateAsync();
        await repo.CommitFileAsync("GAME.BAS", "10 PRINT 1\n", "First");
        await repo.GitAsync("switch", "--quiet", "-c", "feature");
        await repo.CommitFileAsync("SOUND.BAS", "10 POKE 54296,15\n", "Sound");
        await repo.GitAsync("switch", "--quiet", "main");
        await repo.CommitFileAsync("TITLE.BAS", "10 PRINT \"TITLE\"\n", "Title");
        await repo.GitAsync("merge", "--quiet", "--no-edit", "feature");
        var git = await repo.OpenAsync();
        var merge = (await git.GetLogAsync(["HEAD"], 0, 1))[0];

        var files = await git.GetCommitFilesAsync(merge);

        Assert.True(merge.IsMerge);
        Assert.Equal(["SOUND.BAS"], files.Select(f => f.Path));
    }

    [GitFact]
    public async Task GetCommitFileVersions_ReturnsBeforeAndAfter()
    {
        using var repo = await GitTestRepo.CreateAsync();
        await repo.CommitFileAsync("GAME.BAS", "10 PRINT 1\n", "First");
        await repo.CommitFileAsync("GAME.BAS", "10 PRINT 2\n", "Second");
        await repo.CommitFileAsync("NEW.BAS", "10 REM\n", "Third");
        var git = await repo.OpenAsync();
        var log = await git.GetLogAsync(["HEAD"], 0, 3);

        var (before, after) = await git.GetCommitFileVersionsAsync(log[1], new GitCommitFile("GAME.BAS", GitDisplayStatus.Modified));
        var (addedBefore, addedAfter) = await git.GetCommitFileVersionsAsync(log[0], new GitCommitFile("NEW.BAS", GitDisplayStatus.Added));
        var (rootBefore, rootAfter) = await git.GetCommitFileVersionsAsync(log[2], new GitCommitFile("GAME.BAS", GitDisplayStatus.Added));

        Assert.Equal("10 PRINT 1\n", Text(before));
        Assert.Equal("10 PRINT 2\n", Text(after));
        Assert.Null(addedBefore);
        Assert.Equal("10 REM\n", Text(addedAfter));
        Assert.Null(rootBefore);
        Assert.Equal("10 PRINT 1\n", Text(rootAfter));
    }

    #endregion

    #region Private Methods

    private static string? Text(byte[]? bytes) => bytes == null ? null : Encoding.UTF8.GetString(bytes).Replace("\r\n", "\n");

    #endregion
}
