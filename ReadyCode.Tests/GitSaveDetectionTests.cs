// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text;
using ReadyCode.Git;
using ReadyCode.IO;
using Xunit;

namespace ReadyCode.Tests;

/// <summary>
/// Saving a file in the editor (an atomic write: temp file, then replace) must be noticed by
/// <see cref="GitStatusMonitor"/> and show up in <c>git status</c>.
/// </summary>
public class GitSaveDetectionTests
{
    #region Public Methods

    [GitFact]
    public async Task AtomicSave_OfCommittedFile_RaisesRefresh_AndShowsAsModified()
    {
        using var repo = await GitTestRepo.CreateAsync();
        await repo.CommitFileAsync("GAME.BAS", "10 PRINT \"HI\"\n");
        var git = await repo.OpenAsync();

        using var monitor = new GitStatusMonitor(TimeSpan.FromMilliseconds(100));
        using var raised = new SemaphoreSlim(0);
        monitor.RefreshRequested += (_, _) => raised.Release();
        monitor.Watch(git.Root, git.GitDirectory);
        await Task.Delay(200);

        AtomicFile.WriteAllText(Path.Combine(repo.Root, "GAME.BAS"), "10 PRINT \"CHANGED\"\n", Encoding.UTF8);

        Assert.True(await raised.WaitAsync(TimeSpan.FromSeconds(5)), "The watcher didn't notice the save.");
        var change = Assert.Single((await git.GetStatusAsync()).Changes);
        Assert.Equal("GAME.BAS", change.Path);
    }

    #endregion
}
