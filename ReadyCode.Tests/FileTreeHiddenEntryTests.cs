// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using ReadyCode.Models;
using Xunit;

namespace ReadyCode.Tests;

/// <summary>
/// Tests for <see cref="FileTreeItem.IsHiddenEntry"/>, which keeps ".git" out of the Explorer.
/// </summary>
public class FileTreeHiddenEntryTests
{
    #region Public Methods

    [Theory]
    [InlineData(@"C:\src\Project\.git", true)]
    [InlineData(@"C:\src\Project\sub\.GIT", true)]
    [InlineData(@"C:\src\Project\.gitignore", false)]
    [InlineData(@"C:\src\Project\.github", false)]
    [InlineData(@"C:\src\Project\game.git", false)]
    [InlineData(@"C:\src\Project\GAME.BAS", false)]
    public void IsHiddenEntry_HidesOnlyGitItself(string path, bool hidden)
    {
        Assert.Equal(hidden, FileTreeItem.IsHiddenEntry(path));
    }

    [Fact]
    public void IsHiddenEntry_SettingOff_ShowsGit()
    {
        FileTreeItem.HideGitFolders = false;
        try
        {
            Assert.False(FileTreeItem.IsHiddenEntry(@"C:\src\Project\.git"));
        }
        finally
        {
            FileTreeItem.HideGitFolders = true;
        }
    }

    #endregion
}
