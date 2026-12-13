// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using ReadyCode.Git;
using Xunit;

namespace ReadyCode.Tests;

/// <summary>
/// Marks a test that runs the real git.exe. Skipped when Git for Windows isn't installed, so the
/// rest of the suite still runs on a machine without it. GitHub's Windows runners have Git.
/// </summary>
public sealed class GitFactAttribute : FactAttribute
{
    #region Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="GitFactAttribute"/> class.
    /// </summary>
    public GitFactAttribute()
    {
        if (GitLocator.Find(null) == null)
            Skip = "git.exe not found - install Git for Windows to run Git integration tests.";
    }

    #endregion
}

/// <summary>
/// A throwaway Git repository in a temp folder, isolated from the machine's own Git
/// configuration so tests behave the same everywhere. Deleted on dispose.
/// </summary>
public sealed class GitTestRepo : IDisposable
{
    #region Private Fields

    private readonly string _globalConfigPath;

    #endregion

    #region Constructors

    private GitTestRepo(string root, GitRunner runner, string globalConfigPath)
    {
        Root   = root;
        Runner = runner;
        _globalConfigPath = globalConfigPath;
    }

    #endregion

    #region Public Properties

    /// <summary>Gets the repository's top-level folder.</summary>
    public string Root { get; }

    /// <summary>Gets a runner configured to ignore the machine's global and system Git config.</summary>
    public GitRunner Runner { get; }

    /// <summary>Gets the file the runner uses as Git's global config.</summary>
    public string GlobalConfigPath => _globalConfigPath;

    #endregion

    #region Public Methods

    /// <summary>
    /// Creates an empty temp folder with an isolated runner, without running <c>git init</c>.
    /// </summary>
    public static GitTestRepo CreateFolder()
    {
        string root = Path.Combine(Path.GetTempPath(), "ReadyCodeTests_" + Guid.NewGuid());
        Directory.CreateDirectory(root);
        string globalConfig = Path.Combine(Path.GetTempPath(), "ReadyCodeTests_gitconfig_" + Path.GetFileName(root));
        File.WriteAllText(globalConfig, string.Empty);
        return new GitTestRepo(root, CreateIsolatedRunner(root, globalConfig), globalConfig);
    }

    /// <summary>
    /// Creates a temp folder, runs <c>git init</c> on branch "main" and sets a local identity.
    /// </summary>
    public static async Task<GitTestRepo> CreateAsync()
    {
        var repo = CreateFolder();
        await repo.GitAsync("init", "--initial-branch=main");
        await repo.GitAsync("config", "user.name", "Test User");
        await repo.GitAsync("config", "user.email", "test@example.com");
        await repo.GitAsync("config", "commit.gpgsign", "false");
        await repo.GitAsync("config", "core.autocrlf", "false");
        return repo;
    }

    /// <summary>
    /// Opens this folder as a <see cref="GitRepository"/>.
    /// </summary>
    public async Task<GitRepository> OpenAsync() =>
        await GitRepository.DiscoverAsync(Runner, Root) ?? throw new InvalidOperationException("Not a repository.");

    /// <summary>
    /// Runs a Git command in the repository and fails the test if it fails.
    /// </summary>
    /// <param name="args">The command and its arguments.</param>
    /// <returns>Standard output.</returns>
    public async Task<string> GitAsync(params string[] args)
    {
        var result = await Runner.RunAsync(Root, args);
        Assert.True(result.Success, $"git {string.Join(' ', args)} failed: {result.StdErr}");
        return result.StdOut;
    }

    /// <summary>
    /// Writes a text file, creating folders as needed.
    /// </summary>
    /// <param name="relativePath">The path relative to the repository root, with forward slashes.</param>
    /// <param name="text">The file's contents.</param>
    public string WriteFile(string relativePath, string text)
    {
        string path = Path.Combine(Root, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    /// <summary>
    /// Writes, stages and commits a file.
    /// </summary>
    public async Task CommitFileAsync(string relativePath, string text, string message = "Add file")
    {
        WriteFile(relativePath, text);
        await GitAsync("add", "--", relativePath);
        await GitAsync("commit", "-m", message);
    }

    /// <summary>
    /// Deletes the repository, clearing the read-only flag Git sets on its object files first.
    /// </summary>
    public void Dispose()
    {
        try
        {
            foreach (string file in Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(Root, recursive: true);
            File.Delete(_globalConfigPath);
        }
        catch (IOException) { }                 // a leftover temp folder isn't worth failing a test over
        catch (UnauthorizedAccessException) { }
    }

    #endregion

    #region Private Methods

    private static GitRunner CreateIsolatedRunner(string root, string globalConfig)
    {
        var runner = new GitRunner(GitLocator.Find(null) ?? "git.exe");
        // An empty file as the "global" config, and no system config: the developer's own
        // settings (hooks, signing, default branch, aliases) can't change what tests see.
        runner.EnvironmentOverrides["GIT_CONFIG_GLOBAL"]   = globalConfig;
        runner.EnvironmentOverrides["GIT_CONFIG_NOSYSTEM"] = "1";
        // Stop Git searching above the temp folder for an enclosing repository.
        runner.EnvironmentOverrides["GIT_CEILING_DIRECTORIES"] = Path.GetDirectoryName(root);
        return runner;
    }

    #endregion
}
