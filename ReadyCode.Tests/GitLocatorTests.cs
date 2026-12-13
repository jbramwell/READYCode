// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using ReadyCode.Git;
using Xunit;

namespace ReadyCode.Tests;

/// <summary>
/// Tests for <see cref="GitLocator"/>.
/// </summary>
public class GitLocatorTests
{
    #region Public Methods

    [Fact]
    public void Find_ConfiguredPathExists_UsesItEvenWhenPathHasGit()
    {
        using var fake = FakeGitFolder.Create();
        using var other = FakeGitFolder.Create();

        string? found = GitLocator.Find(fake.GitExe, other.Folder, []);

        Assert.Equal(fake.GitExe, found, ignoreCase: true);
    }

    [Fact]
    public void Find_ConfiguredPathMissing_ReturnsNullRatherThanSearching()
    {
        using var onPath = FakeGitFolder.Create();

        string? found = GitLocator.Find(@"C:\does\not\exist\git.exe", onPath.Folder, []);

        Assert.Null(found);
    }

    [Fact]
    public void Find_NoConfiguredPath_SearchesPathInOrderThenStandardLocations()
    {
        using var first = FakeGitFolder.Create();
        using var second = FakeGitFolder.Create();
        using var standard = FakeGitFolder.Create();

        string path = $@"C:\nowhere;""{first.Folder}"";{second.Folder}";
        Assert.Equal(first.GitExe, GitLocator.Find(null, path, [standard.GitExe]), ignoreCase: true);
        Assert.Equal(standard.GitExe, GitLocator.Find("", @"C:\nowhere", [@"C:\missing\git.exe", standard.GitExe]), ignoreCase: true);
    }

    [Fact]
    public void Find_NothingAnywhere_ReturnsNull()
    {
        Assert.Null(GitLocator.Find(null, @"C:\nowhere;;bad|path", [@"C:\missing\git.exe"]));
    }

    [Theory]
    [InlineData("git version 2.56.1.windows.1\n", "2.56.1.windows.1")]
    [InlineData("git version 2.40.0", "2.40.0")]
    [InlineData("not git", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void ParseVersion_ReadsVersionNumber(string? output, string? expected)
    {
        Assert.Equal(expected, GitLocator.ParseVersion(output));
    }

    #endregion

    #region Private Types

    // A temp folder holding an empty file named git.exe - enough for the locator, which only
    // checks that the file exists.
    private sealed class FakeGitFolder : IDisposable
    {
        private FakeGitFolder(string folder)
        {
            Folder = folder;
            GitExe = Path.Combine(folder, "git.exe");
        }

        public string Folder { get; }

        public string GitExe { get; }

        public static FakeGitFolder Create()
        {
            string folder = Path.Combine(Path.GetTempPath(), "ReadyCodeTests_" + Guid.NewGuid());
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, "git.exe"), []);
            return new FakeGitFolder(folder);
        }

        public void Dispose() => Directory.Delete(Folder, recursive: true);
    }

    #endregion
}
