// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using ReadyCode.Assembler;
using ReadyCode.Diagnostics;
using Xunit;

namespace ReadyCode.Tests;

/// <summary>
/// Tests for "_name" labels and constants, which belong to the ordinary label above them. Except
/// where a test says otherwise, the expected bytes are 64tass's own output.
/// </summary>
public class AsmLocalLabelTests
{
    #region Public Methods

    [Theory]
    [InlineData("one ldx #2\n_l dex\n bne _l\ntwo ldx #3\n_l dex\n bne _l\n beq _e\n nop\n_e rts", "A2 02 CA D0 FD A2 03 CA D0 FD F0 01 EA 60")]
    [InlineData("one nop\n_l nop\ntwo jmp _l\n_l nop", "EA EA 4C 05 10 EA")]                                  // the label on the same line counts
    [InlineData("one nop\n_c = 5\n lda #_c\ntwo nop\n_c = 6\n lda #_c", "EA A9 05 EA A9 06")]                 // constants too
    [InlineData("_l nop\none nop\n_l nop\n jmp _l", "EA EA EA 4C 02 10")]                                      // one before the first label
    [InlineData("one nop\n_l nop\nK = 5\n+ nop\n jmp _l\ntwo nop\n_l nop", "EA EA EA 4C 01 10 EA EA")]        // constants and "+" don't start a group
    [InlineData("one nop\n_l nop\n .if 0\nzzz nop\n .endif\n jmp _l\ntwo nop\n_l nop", "EA EA 4C 01 10 EA EA")] // nor does excluded code
    public void LocalNames_BelongToTheLabelAbove(string source, string expected) => AssertAssembles(source, expected);

    [Fact]
    public void LocalNames_WorkEverywhereASymbolDoes() =>
        AssertAssembles(
            "one nop\n_t nop\ntwo nop\n_t .word _t, _t+1*2\n .byte <_t, <_t+1\n .text format(\"%d\", _t)\n .fill _t-two\n lda _t+1*2\n lda (_t-two,x)\n_s = *-_t\n lda #_s",
            "EA EA EA 03 10 05 10 03 04 34 30 39 39 00 AD 05 10 A1 01 A9 10");

    [Fact]
    public void LocalConstants_ChooseTheirOwnIfBlocks() =>
        AssertAssembles("one nop\n_c = 1\n .if _c\n nop\n .endif\ntwo nop\n_c = 0\n .if _c\n rts\n .endif", "EA EA EA");

    [Fact]
    public void LocalNames_CarryOnThroughAnInclude()
    {
        var result = new Asm6502Assembler().Assemble("* = $1000\none nop\n_l nop\n .include \"inc.asm\"\n jmp _l",
            sourcePath: @"C:\game\main.asm", readFile: _ => "three nop\n_l nop\n jmp _l\n");

        Assert.True(result.Success, string.Join("; ", result.Errors.Select(e => e.Message)));
        Assert.Equal("EA EA EA EA 4C 03 10 4C 03 10", Hex(result.PrgBytes![2..]));
    }

    // 64tass rejects this, but READYCode has always accepted it.
    [Fact]
    public void ALocalNameDefinedOnce_CanBeUsedFromAnywhere()
    {
        var result = AssertAssembles("one nop\n_l nop\ntwo jmp _l", "EA EA 4C 01 10");

        Assert.Contains("_l", result.Labels.Keys);
    }

    [Fact]
    public void ALocalNameFromElsewhere_IsAnErrorWhenItIsAmbiguous() =>
        AssertError("one nop\n_l nop\ntwo nop\n_l nop\nend jmp _l", 6, "\"_l\" isn't defined under \"end\"");

    [Fact]
    public void ALocalNameDefinedTwiceUnderOneLabel_IsADuplicate()
    {
        AssertError("one nop\n_l nop\n_l nop", 4, "Duplicate label \"_l\"");
        AssertError("one nop\n_l nop\n_l nop\ntwo nop\n_l nop", 4, "Duplicate label \"one._l\"");
    }

    [Fact]
    public void Symbols_TellLocalNamesApart()
    {
        var result = AssertAssembles("one nop\n_l jmp _l\ntwo nop\n_l jmp _l", "EA 4C 01 10 EA 4C 05 10");

        Assert.Equal(0x1001, result.Labels["one._l"]);
        Assert.Equal(0x1005, result.Labels["two._l"]);
        Assert.Equal([3, 3], AsmSymbolIndex.Analyze(result.ParsedLines).Where(o => o.Name == "one._l").Select(o => o.LineNumber));
        Assert.Equal("one._l", AsmSymbolIndex.FullNameAt(result.ParsedLines, 3, "_l"));
        Assert.Equal("two._l", AsmSymbolIndex.FullNameAt(result.ParsedLines, 5, "_l"));
        Assert.Equal("two", AsmSymbolIndex.FullNameAt(result.ParsedLines, 4, "two"));
        Assert.Equal("_other", AsmSymbolIndex.FullNameAt(result.ParsedLines, 3, "_other"));
    }

    #endregion

    #region Private Methods

    private static string Hex(byte[] bytes) => string.Join(" ", bytes.Select(b => b.ToString("X2")));

    private static AssemblyResult AssertAssembles(string source, string expected)
    {
        var result = new Asm6502Assembler().Assemble("* = $1000\n" + source);

        Assert.True(result.Success, string.Join("; ", result.Errors.Select(e => $"L{e.LineNumber}: {e.Message}")));
        Assert.Equal(expected, Hex(result.PrgBytes![2..]));
        return result;
    }

    // Line numbers include the "* = $1000" line that comes first.
    private static void AssertError(string source, int line, string message)
    {
        var result = new Asm6502Assembler().Assemble("* = $1000\n" + source);

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.LineNumber == line && e.Message.Contains(message));
    }

    #endregion
}
