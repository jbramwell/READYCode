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
    public void Trigger_Burst_RaisesOneRefresh()
    {
        var clock = new ManualClock();
        using var monitor = new GitStatusMonitor(TimeSpan.FromMilliseconds(150), clock);
        int count = 0;
        monitor.RefreshRequested += (_, _) => count++;

        for (int i = 0; i < 10; i++)
        {
            monitor.Trigger();
            clock.Advance(149);
        }
        Assert.Equal(0, count);

        clock.Advance(1);
        Assert.Equal(1, count);

        clock.Advance(1000);
        Assert.Equal(1, count);
    }

    [Fact]
    public void Trigger_AfterQuietPeriod_RaisesAgain()
    {
        var clock = new ManualClock();
        using var monitor = new GitStatusMonitor(TimeSpan.FromMilliseconds(50), clock);
        int count = 0;
        monitor.RefreshRequested += (_, _) => count++;

        monitor.Trigger();
        clock.Advance(50);
        monitor.Trigger();
        clock.Advance(50);

        Assert.Equal(2, count);
    }

    [Fact]
    public void Trigger_AfterDispose_DoesNothing()
    {
        var clock = new ManualClock();
        var monitor = new GitStatusMonitor(TimeSpan.FromMilliseconds(20), clock);
        int count = 0;
        monitor.RefreshRequested += (_, _) => count++;
        monitor.Trigger();
        monitor.Dispose();

        monitor.Trigger();
        clock.Advance(200);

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

    #region Private Classes

    /// <summary>
    /// A clock that only moves when told to, so a slow machine can't change a test's result.
    /// Supports the one single-shot timer that <see cref="GitStatusMonitor"/> creates.
    /// </summary>
    private sealed class ManualClock : TimeProvider, ITimer
    {
        private TimerCallback? _callback;
        private object? _state;
        private TimeSpan _now;
        private TimeSpan? _due;

        public void Advance(int milliseconds)
        {
            _now += TimeSpan.FromMilliseconds(milliseconds);
            if (_due == null || _due > _now) return;
            _due = null;
            _callback?.Invoke(_state);
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            _callback = callback;
            _state    = state;
            Change(dueTime, period);
            return this;
        }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            _due = dueTime == Timeout.InfiniteTimeSpan ? null : _now + dueTime;
            return true;
        }

        public void Dispose() => _due = null;

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }

    #endregion
}
