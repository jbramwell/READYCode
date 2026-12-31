// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using ReadyCode.Models;
using ReadyCode.Tokenizer;
using Xunit;

namespace ReadyCode.Tests;

/// <summary>
/// Tests for <see cref="FileClassifier"/>.
/// </summary>
public class FileClassifierTests
{
    #region Public Methods

    // ── Extension classification ──────────────────────────────────────────────

    [Fact]
    public void Classify_Folder_ReturnsFolder()
    {
        Assert.Equal(C64UFileKind.Folder, FileClassifier.Classify("anything", isFolder: true));
    }

    [Theory]
    [InlineData("program.bas", C64UFileKind.Bas)]
    [InlineData("program.asm", C64UFileKind.Asm)]
    [InlineData("program.s", C64UFileKind.Asm)]
    [InlineData("disk.d64", C64UFileKind.D64)]
    [InlineData("disk.d81", C64UFileKind.D81)]
    [InlineData("readme.txt", C64UFileKind.Other)]
    [InlineData("noextension", C64UFileKind.Other)]
    public void Classify_ByExtension_ReturnsExpectedKind(string name, C64UFileKind expected)
    {
        Assert.Equal(expected, FileClassifier.Classify(name, isFolder: false));
    }

    [Fact]
    public void Classify_ExtensionIsCaseInsensitive()
    {
        Assert.Equal(C64UFileKind.D64, FileClassifier.Classify("DISK.D64", isFolder: false));
    }

    // ── .prg sniffing ──────────────────────────────────────────────────────────

    [Fact]
    public void Classify_PrgWithNoCallback_DefaultsToPrg()
    {
        Assert.Equal(C64UFileKind.Prg, FileClassifier.Classify("game.prg", isFolder: false));
    }

    [Fact]
    public void Classify_PrgWithBasicBytes_ReturnsPrg()
    {
        byte[] basic = new PrgConverter().ConvertToPrg("10 PRINT \"HI\"");
        var kind = FileClassifier.Classify("game.prg", isFolder: false, () => basic);
        Assert.Equal(C64UFileKind.Prg, kind);
    }

    [Fact]
    public void Classify_PrgWithMachineCodeBytes_ReturnsMl()
    {
        byte[] machineCode = [0x01, 0x08, 0xA9, 0x00, 0x60];
        var kind = FileClassifier.Classify("game.prg", isFolder: false, () => machineCode);
        Assert.Equal(C64UFileKind.Ml, kind);
    }

    [Fact]
    public void Classify_PrgWithEmptyBytes_ReturnsPrg()
    {
        // A brand-new blank .prg (e.g. from "New File...") has no machine code to speak of -
        // IsBasicProgram would call it "Ml" purely because it's too short to validate as a BASIC
        // line chain, which is misleading.
        var kind = FileClassifier.Classify("test.prg", isFolder: false, () => []);
        Assert.Equal(C64UFileKind.Prg, kind);
    }

    [Fact]
    public void Classify_PrgWithThrowingCallback_DefaultsToPrg()
    {
        // e.g. a remote entry whose content hasn't been downloaded yet, or an unreadable local file.
        var kind = FileClassifier.Classify("game.prg", isFolder: false, () => throw new IOException("locked"));
        Assert.Equal(C64UFileKind.Prg, kind);
    }

    // ── IsDiskImageKind ────────────────────────────────────────────────────────

    [Theory]
    [InlineData(C64UFileKind.D64, true)]
    [InlineData(C64UFileKind.D81, true)]
    [InlineData(C64UFileKind.Prg, false)]
    [InlineData(C64UFileKind.Bas, false)]
    [InlineData(C64UFileKind.Ml, false)]
    [InlineData(C64UFileKind.Asm, false)]
    [InlineData(C64UFileKind.Folder, false)]
    [InlineData(C64UFileKind.Other, false)]
    public void IsDiskImageKind_ReturnsExpected(C64UFileKind kind, bool expected)
    {
        Assert.Equal(expected, kind.IsDiskImageKind());
    }

    // ── IsOpenableKind ─────────────────────────────────────────────────────────

    [Theory]
    [InlineData(C64UFileKind.Bas, true)]
    [InlineData(C64UFileKind.Prg, true)]
    [InlineData(C64UFileKind.Ml, true)]
    [InlineData(C64UFileKind.Asm, true)]
    [InlineData(C64UFileKind.Other, true)]
    [InlineData(C64UFileKind.Folder, false)]
    [InlineData(C64UFileKind.D64, false)]
    [InlineData(C64UFileKind.D81, false)]
    public void IsOpenableKind_ReturnsExpected(C64UFileKind kind, bool expected)
    {
        Assert.Equal(expected, kind.IsOpenableKind());
    }

    [Theory]
    [InlineData("game.d71", true)]
    [InlineData("/Usb0/GAME.G64", true)]
    [InlineData("game.d64", false)]
    [InlineData("game.d81", false)]
    [InlineData("game.prg", false)]
    [InlineData("d71", false)]
    public void IsUnsupportedDiskImage_OnlyMatchesOtherFormats(string name, bool expected)
    {
        Assert.Equal(expected, FileClassifier.IsUnsupportedDiskImage(name));
    }

    #endregion

    [Theory]
    [InlineData("/USB1/game.d64!INTRO", "/USB1/game.d64", "INTRO")]
    [InlineData("C:\\wow!\\game.D81!HI!", "C:\\wow!\\game.D81", "HI!")]
    [InlineData("/USB1/wow!.prg", "/USB1/wow!.prg", null)]
    [InlineData("/USB1/game.prg", "/USB1/game.prg", null)]
    public void SplitDiskImagePath_OnlySplitsAtADiskImage(string path, string expectedPath, string? expectedName)
        => Assert.Equal((expectedPath, expectedName), FileClassifier.SplitDiskImagePath(path));
}
