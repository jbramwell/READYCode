// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using ReadyCode.Git;
using Xunit;

namespace ReadyCode.Tests;

/// <summary>
/// Tests for <see cref="GitStatusMonitor"/>.
/// </summary>
public class GitStatusMonitorTests
{
    #region Private Fields

    private static readonly string GitDir = Path.Combine(Path.GetTempPath(), "ReadyCodeMonitor", ".git");

    #endregion

    #region Public Methods

    [Fact]
    public async Task Trigger_Burst_RaisesOneRefresh()
    {
        using var monitor = new GitStatusMonitor(TimeSpan.FromMilliseconds(150));
        int count = 0;
        monitor.RefreshRequested += (_, _) => Interlocked.Increment(ref count);

        for (int i = 0; i < 10; i++)
        {
            monitor.Trigger();
            await Task.Delay(20);
        }
        await Task.Delay(600);

        Assert.Equal(1, Volatile.Read(ref count));
    }

    [Fact]
    public async Task Trigger_AfterQuietPeriod_RaisesAgain()
    {
        using var monitor = new GitStatusMonitor(TimeSpan.FromMilliseconds(50));
        int count = 0;
        monitor.RefreshRequested += (_, _) => Interlocked.Increment(ref count);

        monitor.Trigger();
        await Task.Delay(400);
        monitor.Trigger();
        await Task.Delay(400);

        Assert.Equal(2, Volatile.Read(ref count));
    }

    [Fact]
    public async Task Trigger_AfterDispose_DoesNothing()
    {
        var monitor = new GitStatusMonitor(TimeSpan.FromMilliseconds(20));
        int count = 0;
        monitor.RefreshRequested += (_, _) => Interlocked.Increment(ref count);
        monitor.Dispose();

        monitor.Trigger();
        await Task.Delay(200);

        Assert.Equal(0, count);
    }

    [Theory]
    [InlineData("HEAD")]
    [InlineData("index")]
    [InlineData("packed-refs")]
    [InlineData("MERGE_HEAD")]
    [InlineData("ORIG_HEAD")]
    [InlineData("refs/heads/main")]
    [InlineData("refs/remotes/origin/main")]
    public void IsRelevantChange_GitStateFiles_AreRelevant(string relative)
    {
        Assert.True(GitStatusMonitor.IsRelevantChange(InGitDir(relative), GitDir));
    }

    [Theory]
    [InlineData("objects/ab/cdef0123")]
    [InlineData("logs/HEAD")]
    [InlineData("index.lock")]
    [InlineData("refs/heads/main.lock")]
    [InlineData("COMMIT_EDITMSG")]
    [InlineData("FETCH_HEAD")]
    public void IsRelevantChange_GitHousekeeping_IsIgnored(string relative)
    {
        Assert.False(GitStatusMonitor.IsRelevantChange(InGitDir(relative), GitDir));
    }

    [Fact]
    public void IsRelevantChange_WorkTreeFile_IsRelevant()
    {
        string workTreeFile = Path.Combine(Path.GetDirectoryName(GitDir)!, "SRC", "GAME.BAS");

        Assert.True(GitStatusMonitor.IsRelevantChange(workTreeFile, GitDir));
        Assert.True(GitStatusMonitor.IsRelevantChange(workTreeFile, null));
    }

    [Fact]
    public void IsRelevantChange_LockFileInWorkTree_IsIgnored()
    {
        string lockFile = Path.Combine(Path.GetDirectoryName(GitDir)!, "build.lock");

        Assert.False(GitStatusMonitor.IsRelevantChange(lockFile, GitDir));
    }

    [Fact]
    public void IsRelevantChange_SiblingFolderStartingWithGitDirName_IsWorkTree()
    {
        // ".git-backup" starts with ".git" but isn't inside it.
        string sibling = Path.Combine(Path.GetDirectoryName(GitDir)!, ".git-backup", "objects", "x");

        Assert.True(GitStatusMonitor.IsRelevantChange(sibling, GitDir));
    }

    [Fact]
    public void IsRelevantChange_EmptyPath_IsIgnored()
    {
        Assert.False(GitStatusMonitor.IsRelevantChange("", GitDir));
    }

    [GitFact]
    public async Task Watch_FileWrittenInWorkTree_RaisesRefresh()
    {
        using var repo = await GitTestRepo.CreateAsync();
        using var monitor = new GitStatusMonitor(TimeSpan.FromMilliseconds(100));
        using var raised = new SemaphoreSlim(0);
        monitor.RefreshRequested += (_, _) => raised.Release();

        monitor.Watch(repo.Root, Path.Combine(repo.Root, ".git"));
        repo.WriteFile("NEW.BAS", "10 PRINT \"HI\"");

        Assert.True(await raised.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    #endregion

    #region Private Methods

    private static string InGitDir(string relative) => Path.Combine(GitDir, relative.Replace('/', Path.DirectorySeparatorChar));

    #endregion
}
