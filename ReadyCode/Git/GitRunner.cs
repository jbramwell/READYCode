// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Diagnostics;
using System.IO;
using System.Text;

namespace ReadyCode.Git;

/// <summary>
/// Runs git.exe and captures what it prints. Arguments are passed as a list, so paths never need
/// quoting, and Git's own prompts are turned off so a command can never sit waiting for input
/// that the app can't give it.
/// </summary>
public sealed class GitRunner
{
    #region Private Fields

    private static readonly UTF8Encoding _utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    // Applied to every command: keep non-ASCII paths readable rather than octal-escaped, and keep
    // color codes out of output that gets parsed.
    private static readonly string[] _globalArgs = ["-c", "core.quotepath=off", "-c", "color.ui=false"];

    #endregion

    #region Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="GitRunner"/> class.
    /// </summary>
    /// <param name="gitExePath">The full path to git.exe, as found by <see cref="GitLocator"/>.</param>
    public GitRunner(string gitExePath)
    {
        GitExePath = gitExePath;
    }

    #endregion

    #region Public Properties

    /// <summary>
    /// Gets the default time limit for a command. Commands that talk to a remote server pass a
    /// longer one.
    /// </summary>
    public static TimeSpan DefaultTimeout { get; } = TimeSpan.FromSeconds(60);

    /// <summary>Gets the full path to git.exe.</summary>
    public string GitExePath { get; }

    /// <summary>
    /// Gets extra environment variables for every command - a null value removes the variable.
    /// Used by tests to keep the machine's own Git configuration out of the way.
    /// </summary>
    public IDictionary<string, string?> EnvironmentOverrides { get; } = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

    #endregion

    #region Public Methods

    /// <summary>
    /// Runs a Git command and returns its exit code and output as text.
    /// </summary>
    /// <param name="workingDirectory">The folder to run the command in.</param>
    /// <param name="args">The command and its arguments, such as <c>["status", "--porcelain=v2"]</c>.</param>
    /// <param name="stdin">Text to send to the command's standard input, or null.</param>
    /// <param name="timeout">How long to wait before stopping the command, or null for <see cref="DefaultTimeout"/>.</param>
    /// <param name="cancellationToken">Stops the command when cancelled.</param>
    /// <exception cref="TimeoutException">The command took longer than <paramref name="timeout"/>.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public async Task<GitResult> RunAsync(string workingDirectory, IReadOnlyList<string> args,
        string? stdin = null, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        var (exitCode, stdOut, stdErr) = await RunCoreAsync(workingDirectory, args, stdin, timeout, cancellationToken);
        return new GitResult(exitCode, _utf8NoBom.GetString(stdOut), stdErr);
    }

    /// <summary>
    /// Runs a Git command and returns its standard output as raw bytes - for file contents from
    /// <c>git show</c>, which may be binary.
    /// </summary>
    /// <param name="workingDirectory">The folder to run the command in.</param>
    /// <param name="args">The command and its arguments.</param>
    /// <param name="timeout">How long to wait before stopping the command, or null for <see cref="DefaultTimeout"/>.</param>
    /// <param name="cancellationToken">Stops the command when cancelled.</param>
    /// <returns>The exit code, standard output bytes and standard error text.</returns>
    public Task<(int ExitCode, byte[] StdOut, string StdErr)> RunForBytesAsync(string workingDirectory,
        IReadOnlyList<string> args, TimeSpan? timeout = null, CancellationToken cancellationToken = default) =>
        RunCoreAsync(workingDirectory, args, stdin: null, timeout, cancellationToken);

    #endregion

    #region Private Methods

    private async Task<(int ExitCode, byte[] StdOut, string StdErr)> RunCoreAsync(string workingDirectory,
        IReadOnlyList<string> args, string? stdin, TimeSpan? timeout, CancellationToken cancellationToken)
    {
        var psi = new ProcessStartInfo(GitExePath)
        {
            WorkingDirectory       = workingDirectory,
            UseShellExecute        = false,
            CreateNoWindow         = true,
            RedirectStandardInput  = true,
            RedirectStandardOutput = true,
            RedirectStandardError  = true,
            StandardInputEncoding  = _utf8NoBom,
            StandardErrorEncoding  = _utf8NoBom,
        };
        foreach (string arg in _globalArgs) psi.ArgumentList.Add(arg);
        foreach (string arg in args) psi.ArgumentList.Add(arg);

        // Never let Git wait for typed input (a username, password or "continue?" question) - the
        // app has no console to answer it. Git Credential Manager still shows its own window.
        psi.Environment["GIT_TERMINAL_PROMPT"] = "0";
        // Read-only commands like status mustn't take the index lock and block the user's own
        // Git commands in a terminal.
        psi.Environment["GIT_OPTIONAL_LOCKS"] = "0";
        // Paths the app passes are always exact file names, never patterns - a BASIC file named
        // "TEST*.prg" or "[1].prg" must match only itself.
        psi.Environment["GIT_LITERAL_PATHSPECS"] = "1";
        // English output, so the few error messages the app recognizes match.
        psi.Environment["LC_ALL"] = "en_US.UTF-8";
        psi.Environment["LANG"] = "en_US.UTF-8";
        foreach (var (name, value) in EnvironmentOverrides)
        {
            if (value == null) psi.Environment.Remove(name);
            else psi.Environment[name] = value;
        }

        using var process = new Process { StartInfo = psi };
        process.Start();

        using var timeoutCts = new CancellationTokenSource(timeout ?? DefaultTimeout);
        using var linkedCts  = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);
        var token = linkedCts.Token;

        try
        {
            // Read both streams while writing stdin - waiting on one while the other's pipe buffer
            // fills is the classic redirected-process deadlock.
            var stdOutBuffer = new MemoryStream();
            Task stdOutTask  = process.StandardOutput.BaseStream.CopyToAsync(stdOutBuffer, token);
            Task<string> stdErrTask = process.StandardError.ReadToEndAsync(token);

            if (stdin != null)
                await process.StandardInput.WriteAsync(stdin.AsMemory(), token);
            process.StandardInput.Close();

            await Task.WhenAll(stdOutTask, stdErrTask);
            await process.WaitForExitAsync(token);

            return (process.ExitCode, stdOutBuffer.ToArray(), stdErrTask.Result);
        }
        catch (OperationCanceledException)
        {
            KillQuietly(process);
            if (timeoutCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
                throw new TimeoutException($"git {(args.Count > 0 ? args[0] : string.Empty)} didn't finish within {(timeout ?? DefaultTimeout).TotalSeconds:0} seconds.");
            throw;
        }
        catch
        {
            KillQuietly(process);
            throw;
        }
    }

    private static void KillQuietly(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException) { } // already exited
        catch (System.ComponentModel.Win32Exception) { } // exiting as we tried
    }

    #endregion
}
