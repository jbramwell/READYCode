// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using ReadyCode.Models;
using Xunit;

namespace ReadyCode.Tests;

/// <summary>
/// Tests for how <see cref="FileTreeItem"/> lists entries: hiding ".git", and the Markdown badge.
/// </summary>
public class FileTreeItemListingTests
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

    [Theory]
    [InlineData(@"C:\src\Project\README.md", false, "MD")]
    [InlineData(@"C:\src\Project\notes.MARKDOWN", false, "MD")]
    [InlineData(@"C:\src\Project\docs.md", true, null)]
    [InlineData(@"C:\src\Project\listing.txt", false, null)]
    [InlineData(@"C:\src\Project\GAME.BAS", false, "BAS")]
    public void Badge_MarkdownFilesShowMd(string path, bool isFolder, string? expected)
    {
        var item = new FileTreeItem(path, isFolder);

        Assert.Equal(expected, item.Badge);
        Assert.Equal(expected == "MD", item.IsMarkdown);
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
