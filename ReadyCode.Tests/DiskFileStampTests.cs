// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using ReadyCode.Models;
using Xunit;

namespace ReadyCode.Tests;

/// <summary>
/// Tests for <see cref="DiskFileStamp"/>, which open tabs use to notice a file changed on disk.
/// </summary>
public class DiskFileStampTests
{
    #region Public Methods

    [Fact]
    public void Read_UnchangedFile_IsEqual()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "10 PRINT \"HI\"\n");

            Assert.Equal(DiskFileStamp.Read(path), DiskFileStamp.Read(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Read_RewrittenFile_Differs()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "10 PRINT \"HI\"\n");
            var before = DiskFileStamp.Read(path);

            // Same length, so only the write time can tell them apart.
            File.WriteAllText(path, "10 PRINT \"YO\"\n");
            File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(path).AddSeconds(2));

            Assert.NotEqual(before, DiskFileStamp.Read(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Read_ResizedFile_Differs()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "10 PRINT \"HI\"\n");
            var before = DiskFileStamp.Read(path);
            var writeTime = File.GetLastWriteTimeUtc(path);

            File.WriteAllText(path, "10 PRINT \"HELLO\"\n");
            File.SetLastWriteTimeUtc(path, writeTime);

            Assert.NotEqual(before, DiskFileStamp.Read(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Read_MissingFile_ReturnsNull()
    {
        Assert.Null(DiskFileStamp.Read(Path.Combine(Path.GetTempPath(), "ReadyCodeTests_missing_" + Guid.NewGuid() + ".bas")));
        Assert.Null(DiskFileStamp.Read(""));
    }

    #endregion
}
