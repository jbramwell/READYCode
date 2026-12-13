// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using ReadyCode.Git;
using Xunit;

namespace ReadyCode.Tests;

/// <summary>
/// Tests for <see cref="GitDecorationMap"/>.
/// </summary>
public class GitDecorationMapTests
{
    #region Private Fields

    private static readonly string Root = Path.Combine(Path.GetTempPath(), "ReadyCodeDecorations");

    #endregion

    #region Public Methods

    [Fact]
    public void Get_ChangedFile_ReturnsItsStatus()
    {
        var map = GitDecorationMap.Build(Root, [Change("SRC/GAME.BAS", ' ', 'M')]);

        Assert.Equal(GitDisplayStatus.Modified, map.Get(Full("SRC", "GAME.BAS"), isFolder: false));
        Assert.Equal(GitDisplayStatus.None, map.Get(Full("SRC", "OTHER.BAS"), isFolder: false));
    }

    [Fact]
    public void Get_Folder_RollsUpEveryAncestorButNotTheRoot()
    {
        var map = GitDecorationMap.Build(Root, [Change("A/B/C/NEW.BAS", '?', '?', GitEntryType.Untracked)]);

        Assert.Equal(GitDisplayStatus.Untracked, map.Get(Full("A"), isFolder: true));
        Assert.Equal(GitDisplayStatus.Untracked, map.Get(Full("A", "B"), isFolder: true));
        Assert.Equal(GitDisplayStatus.Untracked, map.Get(Full("A", "B", "C"), isFolder: true));
        Assert.Equal(GitDisplayStatus.None, map.Get(Root, isFolder: true));
    }

    [Fact]
    public void Get_FolderWithMixedChanges_TakesTheMostImportant()
    {
        var map = GitDecorationMap.Build(Root,
        [
            Change("LIB/NEW.BAS", '?', '?', GitEntryType.Untracked),
            Change("LIB/OLD.BAS", ' ', 'M'),
            Change("LIB/ADDED.BAS", 'A', ' '),
        ]);

        Assert.Equal(GitDisplayStatus.Modified, map.Get(Full("LIB"), isFolder: true));
    }

    [Fact]
    public void Get_Conflict_OutranksEverything()
    {
        var map = GitDecorationMap.Build(Root,
        [
            Change("LIB/OLD.BAS", ' ', 'D'),
            Change("LIB/BOTH.BAS", 'U', 'U', GitEntryType.Conflicted),
        ]);

        Assert.Equal(GitDisplayStatus.Conflicted, map.Get(Full("LIB"), isFolder: true));
    }

    [Fact]
    public void Build_IgnoredFiles_AreSkipped()
    {
        var map = GitDecorationMap.Build(Root, [Change("BIN/OUT.PRG", '!', '!', GitEntryType.Ignored)]);

        Assert.Equal(GitDisplayStatus.None, map.Get(Full("BIN", "OUT.PRG"), isFolder: false));
        Assert.Equal(GitDisplayStatus.None, map.Get(Full("BIN"), isFolder: true));
    }

    [Fact]
    public void Get_IgnoresCaseAndTrailingSeparator()
    {
        var map = GitDecorationMap.Build(Root, [Change("Src/Game.bas", ' ', 'M')]);

        Assert.Equal(GitDisplayStatus.Modified, map.Get(Full("SRC", "GAME.BAS").ToLowerInvariant(), isFolder: false));
        Assert.Equal(GitDisplayStatus.Modified, map.Get(Full("SRC") + Path.DirectorySeparatorChar, isFolder: true));
    }

    [Fact]
    public void Get_FileAndFolderWithSameName_AreKeptApart()
    {
        var map = GitDecorationMap.Build(Root, [Change("SRC/GAME.BAS", ' ', 'M')]);

        Assert.Equal(GitDisplayStatus.None, map.Get(Full("SRC"), isFolder: false));
        Assert.Equal(GitDisplayStatus.None, map.Get(Full("SRC", "GAME.BAS"), isFolder: true));
    }

    [Fact]
    public void Empty_DecoratesNothing()
    {
        Assert.Equal(GitDisplayStatus.None, GitDecorationMap.Empty.Get(Full("ANY.BAS"), isFolder: false));
        Assert.Equal(GitDisplayStatus.None, GitDecorationMap.Empty.Get("", isFolder: true));
    }

    #endregion

    #region Private Methods

    private static GitFileChange Change(string path, char index, char workTree, GitEntryType type = GitEntryType.Ordinary)
        => new(path, null, index, workTree, type);

    private static string Full(params string[] parts) => Path.Combine([Root, .. parts]);

    #endregion
}
