// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using ReadyCode.Git;
using Xunit;

namespace ReadyCode.Tests;

/// <summary>
/// Tests for <see cref="GitRunner"/>, against the real git.exe.
/// </summary>
public class GitRunnerTests
{
    #region Public Methods

    [GitFact]
    public async Task RunAsync_Version_SucceedsAndParses()
    {
        using var repo = GitTestRepo.CreateFolder();

        var result = await repo.Runner.RunAsync(repo.Root, ["--version"]);

        Assert.True(result.Success);
        Assert.NotNull(GitLocator.ParseVersion(result.StdOut));
    }

    [GitFact]
    public async Task RunAsync_FailingCommand_CapturesExitCodeAndStdErr()
    {
        using var repo = GitTestRepo.CreateFolder();

        var result = await repo.Runner.RunAsync(repo.Root, ["rev-parse", "--show-toplevel"]);

        Assert.False(result.Success);
        Assert.Contains("not a git repository", result.StdErr, StringComparison.OrdinalIgnoreCase);
    }

    [GitFact]
    public async Task RunAsync_Stdin_IsPassedAsUtf8()
    {
        using var repo = GitTestRepo.CreateFolder();

        // hash-object reads the bytes from stdin; the same text hashed from a file must match.
        const string text = "10 PRINT \"π ← HELLO\"\n";
        string file = Path.Combine(repo.Root, "x.txt");
        File.WriteAllText(file, text); // File.WriteAllText writes UTF-8 without a BOM

        var fromStdin = await repo.Runner.RunAsync(repo.Root, ["hash-object", "--stdin"], stdin: text);
        var fromFile  = await repo.Runner.RunAsync(repo.Root, ["hash-object", "x.txt"]);

        Assert.True(fromStdin.Success, fromStdin.StdErr);
        Assert.Equal(fromFile.StdOut, fromStdin.StdOut);
    }

    [GitFact]
    public async Task RunAsync_LargeOutput_DoesNotDeadlock()
    {
        using var repo = GitTestRepo.CreateFolder();

        // Well beyond a pipe buffer (64 KB), echoed back through stdin and stdout together.
        string big = string.Concat(Enumerable.Repeat("0123456789ABCDEF", 64 * 1024)) + "\n";
        var result = await repo.Runner.RunAsync(repo.Root, ["stripspace"], stdin: big, timeout: TimeSpan.FromSeconds(30));

        Assert.True(result.Success, result.StdErr);
        Assert.Equal(big.Length, result.StdOut.Length);
    }

    [GitFact]
    public async Task RunAsync_AlreadyCancelled_Throws()
    {
        using var repo = GitTestRepo.CreateFolder();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            repo.Runner.RunAsync(repo.Root, ["--version"], cancellationToken: cts.Token));
    }

    [GitFact]
    public async Task RunAsync_Timeout_KillsCommandAndThrowsTimeout()
    {
        using var repo = GitTestRepo.CreateFolder();

        // A shell alias that sleeps far longer than the timeout. Git for Windows runs "!" aliases
        // with its bundled sh, and the runner kills the whole process tree, sleep included.
        var started = DateTime.UtcNow;
        await Assert.ThrowsAsync<TimeoutException>(() =>
            repo.Runner.RunAsync(repo.Root, ["-c", "alias.wait=!sleep 30", "wait"], timeout: TimeSpan.FromMilliseconds(500)));

        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(15), "The command wasn't stopped at the timeout.");
    }

    [GitFact]
    public async Task RunAsync_CancelledWhileRunning_KillsCommandAndThrowsCancelled()
    {
        using var repo = GitTestRepo.CreateFolder();
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));

        // What Cancel in the status bar does to a push stuck waiting on a server.
        var started = DateTime.UtcNow;
        var ex = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            repo.Runner.RunAsync(repo.Root, ["-c", "alias.wait=!sleep 30", "wait"], cancellationToken: cts.Token));

        Assert.IsNotType<TimeoutException>(ex);
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(15), "The command wasn't stopped when cancelled.");
    }

    #endregion
}
