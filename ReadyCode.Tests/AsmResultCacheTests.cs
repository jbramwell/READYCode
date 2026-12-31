// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using ICSharpCode.AvalonEdit.Document;
using ReadyCode.Assembler;
using ReadyCode.ViewModels;
using Xunit;

namespace ReadyCode.Tests;

/// <summary>
/// Tests for <see cref="AsmResultCache"/>: an unchanged program isn't assembled again, and any
/// change to what it depends on is noticed.
/// </summary>
public sealed class AsmResultCacheTests : IDisposable
{
    #region Private Fields

    private readonly string _folder = Directory.CreateTempSubdirectory("readycode-asm-").FullName;
    private readonly Dictionary<string, TextDocument> _open = new(StringComparer.OrdinalIgnoreCase);
    private readonly TextDocument _main = new("* = $1000\n .include \"lib.asm\"\n .binary \"data.bin\"");
    private readonly AsmResultCache _cache;

    #endregion

    #region Constructors

    public AsmResultCacheTests()
    {
        _cache = new AsmResultCache(path => _open.GetValueOrDefault(path));
        File.WriteAllText(PathOf("lib.asm"), " .byte 1");
        File.WriteAllBytes(PathOf("data.bin"), [2]);
    }

    #endregion

    #region Public Methods

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void Unchanged_ReturnsTheSameResult()
    {
        var first = AssertBytes(1, 2);

        Assert.Same(first, Assemble());
    }

    [Fact]
    public void EditingTheDocument_AssemblesAgain()
    {
        AssertBytes(1, 2);
        _main.Insert(_main.TextLength, "\n .byte 3");

        AssertBytes(1, 2, 3);
    }

    [Fact]
    public void ChangingAnIncludedFileOnDisk_AssemblesAgain()
    {
        AssertBytes(1, 2);
        File.WriteAllText(PathOf("lib.asm"), " .byte 1, 9");

        AssertBytes(1, 9, 2);
    }

    [Fact]
    public void ChangingABinaryFile_AssemblesAgain()
    {
        AssertBytes(1, 2);
        File.WriteAllBytes(PathOf("data.bin"), [2, 8]);

        AssertBytes(1, 2, 8);
    }

    [Fact]
    public void AnOpenIncludedFile_IsUsedAsItIsInItsTab()
    {
        AssertBytes(1, 2);

        var lib = _open[PathOf("lib.asm")] = new TextDocument(" .byte 5");
        AssertBytes(5, 2);

        lib.Text = " .byte 6";
        AssertBytes(6, 2);

        _open.Clear();
        AssertBytes(1, 2);
    }

    [Fact]
    public void CreatingAMissingFile_AssemblesAgain()
    {
        File.Delete(PathOf("data.bin"));
        Assert.False(Assemble().Success);

        File.WriteAllBytes(PathOf("data.bin"), [7]);
        AssertBytes(1, 7);
    }

    [Fact]
    public void AFileThatCouldNotBeRead_IsTriedAgain()
    {
        using (new FileStream(PathOf("data.bin"), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.False(Assemble().Success);

        AssertBytes(1, 2);
    }

    [Fact]
    public void ChangingAnOutputSetting_AssemblesAgain()
    {
        var document = new TextDocument(" nop");

        Assert.Equal(new byte[] { 0x00, 0xC0, 0xEA }, _cache.Assemble(document, null, true, 0xC000).PrgBytes);
        Assert.Equal(new byte[] { 0x00, 0x20, 0xEA }, _cache.Assemble(document, null, true, 0x2000).PrgBytes);
        Assert.True(_cache.Assemble(document, null, false, 0x2000).PrgBytes!.Length > 3);
    }

    #endregion

    #region Private Methods

    private string PathOf(string name) => Path.Combine(_folder, name);

    private AssemblyResult Assemble() => _cache.Assemble(_main, PathOf("main.asm"), false, 0xC000);

    private AssemblyResult AssertBytes(params byte[] expected)
    {
        var result = Assemble();
        Assert.True(result.Success, string.Join("; ", result.Errors.Select(e => e.Message)));
        Assert.Equal(expected, result.PrgBytes![2..]);
        return result;
    }

    #endregion
}
