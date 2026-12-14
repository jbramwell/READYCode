// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using ReadyCode.Settings;
using Xunit;

namespace ReadyCode.Tests;

/// <summary>
/// The recent files and folders behind File › Open Recent.
/// </summary>
public class RecentItemsTests
{
    #region Public Methods

    [Fact]
    public void AddRecentFolder_NewestFirst_MovesRepeatsToTheFront_IgnoringCase()
    {
        var settings = new AppSettings();

        settings.AddRecentFolder(@"C:\src\Game");
        settings.AddRecentFolder(@"C:\src\Demo");
        settings.AddRecentFolder(@"c:\SRC\game\");

        Assert.Equal([@"c:\SRC\game", @"C:\src\Demo"], settings.RecentFolders);
    }

    [Fact]
    public void AddRecentFolder_KeepsADriveRootWhole()
    {
        var settings = new AppSettings();

        settings.AddRecentFolder(@"D:\");

        Assert.Equal([@"D:\"], settings.RecentFolders);
    }

    [Fact]
    public void AddRecentFile_KeepsAtMostTheLimit()
    {
        var settings = new AppSettings();

        for (int i = 0; i < AppSettings.MaxRecentItems + 3; i++)
            settings.AddRecentFile($@"C:\src\GAME{i}.BAS");

        Assert.Equal(AppSettings.MaxRecentItems, settings.RecentFiles.Count);
        Assert.Equal($@"C:\src\GAME{AppSettings.MaxRecentItems + 2}.BAS", settings.RecentFiles[0]);
    }

    [Fact]
    public void AddRecentFile_SameFileDifferentCase_ListedOnce()
    {
        var settings = new AppSettings();

        settings.AddRecentFile(@"C:\src\GAME.BAS");
        settings.AddRecentFile(@"C:\src\game.bas");

        Assert.Equal([@"C:\src\game.bas"], settings.RecentFiles);
    }

    [Fact]
    public void ClearRecent_ForgetsFilesAndFolders()
    {
        var settings = new AppSettings();
        settings.AddRecentFile(@"C:\src\GAME.BAS");
        settings.AddRecentFolder(@"C:\src");

        settings.ClearRecent();

        Assert.Empty(settings.RecentFiles);
        Assert.Empty(settings.RecentFolders);
    }

    #endregion
}
