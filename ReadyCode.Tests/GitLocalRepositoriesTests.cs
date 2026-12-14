// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using ReadyCode.Git;
using Xunit;

namespace ReadyCode.Tests;

/// <summary>
/// Git › Local Repositories: finding a folder's repository without running Git, and building the
/// list from the recent folders.
/// </summary>
public sealed class GitLocalRepositoriesTests : IDisposable
{
    #region Private Fields

    private readonly string _root = Directory.CreateTempSubdirectory("ReadyCodeTests_").FullName;

    #endregion

    #region Public Methods

    [Fact]
    public void FindWorkTreeRoot_FindsTheRepositoryFromItsTopFolderOrAnyFolderInside()
    {
        string repo = CreateFolder("Game");
        Directory.CreateDirectory(Path.Combine(repo, ".git"));
        string inner = CreateFolder(Path.Combine("Game", "src", "levels"));

        Assert.Equal(repo, GitRepository.FindWorkTreeRoot(repo));
        Assert.Equal(repo, GitRepository.FindWorkTreeRoot(inner));
        Assert.Equal(repo, GitRepository.FindWorkTreeRoot(repo + Path.DirectorySeparatorChar));
    }

    [Fact]
    public void FindWorkTreeRoot_RecognizesAWorktreesGitFile()
    {
        string worktree = CreateFolder("Game-feature");
        File.WriteAllText(Path.Combine(worktree, ".git"), "gitdir: C:/src/Game/.git/worktrees/Game-feature\n");

        Assert.Equal(worktree, GitRepository.FindWorkTreeRoot(worktree));
    }

    [Fact]
    public void FindWorkTreeRoot_IsNullForAMissingFolder_AndDoesntStopAtAPlainFolder()
    {
        string plain = CreateFolder("Notes");

        Assert.Null(GitRepository.FindWorkTreeRoot(Path.Combine(_root, "Gone")));
        // Whatever is above the temp folder, a plain folder isn't itself a repository root.
        Assert.NotEqual(plain, GitRepository.FindWorkTreeRoot(plain));
    }

    [Fact]
    public void FromRecentFolders_KeepsRepositoriesInOrder_OncePerRepository_WithTheNewestFolder()
    {
        var roots = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            [@"C:\src\Game\src"] = @"C:\src\Game",
            [@"C:\src\Notes"]    = null,
            [@"C:\src\Demo"]     = @"C:\src\Demo\",
            [@"c:\SRC\game"]     = @"c:\SRC\game",
        };

        var repositories = GitLocalRepositories.FromRecentFolders(roots.Keys, f => roots[f]);

        Assert.Equal(
            [new GitLocalRepository(@"C:\src\Game", @"C:\src\Game\src"), new GitLocalRepository(@"C:\src\Demo", @"C:\src\Demo")],
            repositories);
        Assert.Equal("Game", repositories[0].Name);
    }

    [Fact]
    public void Name_IsTheDriveForARepositoryAtADriveRoot()
    {
        Assert.Equal(@"D:\", new GitLocalRepository(@"D:\", @"D:\").Name);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); }
        catch (IOException) { }
    }

    #endregion

    #region Private Methods

    private string CreateFolder(string relativePath) =>
        Directory.CreateDirectory(Path.Combine(_root, relativePath)).FullName;

    #endregion
}
