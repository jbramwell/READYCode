// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using ReadyCode.Assembler;
using ReadyCode.Diagnostics;
using ReadyCode.Formatting;
using Xunit;

namespace ReadyCode.Tests;

/// <summary>
/// Tests for the 64tass syntax READYCode supports: anonymous labels, ".fill", ".if" and ".weak".
/// The expected bytes were checked against 64tass 1.60. Every program starts at $1000.
/// </summary>
public class Asm64TassSyntaxTests
{
    #region Public Methods

    // ── Anonymous labels ─────────────────────────────────────────────────────────

    [Theory]
    [InlineData("- bne -", "D0 FE")]                                    // "-" can mean its own line
    [InlineData("+ bne +\n+ nop", "D0 00 EA")]                          // "+" never does
    [InlineData(" bne +\n nop\n+ rts", "D0 01 EA 60")]
    [InlineData(" bne ++\n+ nop\n+ rts", "D0 01 EA 60")]
    [InlineData("- nop\n- nop\n bne --\n bne -", "EA EA D0 FC D0 FB")]
    [InlineData(" beq +\n+\n+ rts", "F0 00 60")]                        // a label on a line of its own
    [InlineData(" beq +\n   + rts", "F0 00 60")]                        // indented
    [InlineData(" beq +   ; skip\n+       ; here\n rts", "F0 00 60")]
    [InlineData(" jmp (+)\n+ .word 0", "6C 03 10 00 00")]
    [InlineData(" lda (+)+1\n+ .word 0", "AD 04 10 00 00")]
    [InlineData(" lda #<+\n lda +,x\n+ rts", "A9 05 BD 05 10 60")]
    [InlineData("- .word +, -, (+)+1, (-)-1\n+ .byte <-", "08 10 00 10 09 10 FF 0F 00")]
    public void AnonymousLabels(string source, string expected) => AssertAssembles(source, expected);

    [Theory]
    [InlineData(" bne +", "There is no \"+\" label after this line.")]
    [InlineData("+ bne +", "There is no \"+\" label after this line.")]
    [InlineData(" bne -\n- rts", "There is no \"-\" label before this line.")]
    [InlineData(" bne ++\n+ rts", "There aren't 2 \"+\" labels after this line")]
    [InlineData(" .fill 1, +", "There is no \"+\" label after this line.")]
    public void AnonymousLabels_WithNoMatch_AreErrors(string source, string message) => AssertError(source, 2, message);

    [Fact]
    public void AnonymousLabels_AreNotListedAsSymbols()
    {
        const string source = "* = $1000\nstart: bne +\n- nop\n+ bne -\n .word +\n+ rts";

        Assert.Equal(["start"], new Asm6502Assembler().Assemble(source).Labels.Keys);
        Assert.Equal(["start"], AsmSymbolIndex.Analyze(source).Select(o => o.Name));
    }

    // ── .fill ────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(" .fill 3\n rts", "00 00 00 60")]
    [InlineData(" .fill 2, $ff", "FF FF")]
    [InlineData(" .fill 2, ?\n rts", "00 00 60")]
    [InlineData(" .fill 0\n rts", "60")]
    [InlineData("N = 2\n .fill (N+1)*2-3, N", "02 02 02")]
    [InlineData(" nop\n .fill $1004-*, $ea\n rts", "EA EA EA EA 60")]
    [InlineData("one nop\n nop\ntwo .fill two-one\n .word two", "EA EA 00 00 02 10")]
    [InlineData(" .fill 2, >later\nlater rts", "10 10 60")]
    [InlineData("buf .fill 3\n lda buf,x", "00 00 00 BD 00 10")]
    public void Fill(string source, string expected) => AssertAssembles(source, expected);

    [Theory]
    [InlineData(" .fill", "A value is required")]
    [InlineData(" .fill -1", "can't be negative")]
    [InlineData(" .fill 2, 300", "doesn't fit a byte")]
    [InlineData(" .fill 1, 2, 3", "one value")]
    [InlineData(" .fill 3 4", "Expected an operator")]
    [InlineData(" .fill $ffff", "past the end of memory")]
    [InlineData(" .fill 1/0", "Division by zero")]
    [InlineData(" .fill later-*\nlater rts", "\"later\" isn't defined before this line")]
    [InlineData(" .fill 1, nowhere", "Undefined label \"nowhere\"")]
    public void Fill_Errors(string source, string message) => AssertError(source, 2, message);

    // ── .if ──────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("0", "03")]
    [InlineData("1", "01")]
    [InlineData("2", "02")]
    public void If_AssemblesOnlyTheFirstMatchingPart(string value, string expected) =>
        AssertAssembles($"N = {value}\n .if N == 1\n .byte 1\n .elsif N >= 1\n .byte 2\n .else\n .byte 3\n .endif", expected);

    [Fact]
    public void If_Nested()
    {
        AssertAssembles(" .if 1\n .if 0\n .byte 1\n .else\n .byte 2\n .endif\n .else\n .if 1\n .byte 3\n .endif\n .fi\n .byte 4", "02 04");
    }

    [Fact]
    public void If_ExcludedCodeHasNoEffect()
    {
        AssertAssembles(
            " .if 0\n bogus (((\nX = 1\nlab nop\n .encoding \"screencode_upper\"\n .org 5\n .endif\nX = 2\nlab .byte X\n .text \"A\"",
            "02 41");
    }

    [Fact]
    public void If_CanUseConstantsFromFurtherDown_AndFromOtherIfBlocks()
    {
        AssertAssembles(" .if B\n .byte B\n .endif\n .if A == 1\nB = A+4\n .endif\nA = 1", "05");
    }

    [Fact]
    public void If_KeepsLabelsOnItsOwnLines()
    {
        AssertAssembles("a1 .if 1\n nop\na2 .endif\n .word a1, a2", "EA 00 10 01 10");
    }

    [Fact]
    public void If_AnonymousLabelsInExcludedCodeAreNotCounted()
    {
        AssertAssembles(" bne +\n .if 0\n+ nop\n .endif\n nop\n+ rts", "D0 01 EA 60");
    }

    [Theory]
    [InlineData(" .if 1\n nop", 2, "'.if' has no matching '.endif'")]
    [InlineData(" .endif", 2, "'.endif' has no matching '.if'")]
    [InlineData(" .else", 2, "'.else' has no matching '.if'")]
    [InlineData(" .if 1\n .else\n .else\n .endif", 4, "can't follow '.else'")]
    [InlineData(" .if\n .endif", 2, "invalid condition")]
    [InlineData(" .if NOWHERE\n .endif", 2, "\"NOWHERE\" can't be used in a condition")]
    [InlineData("here .if here\n .endif", 2, "\"here\" can't be used in a condition")]
    [InlineData(" .if X == 0\nX = 1\n .else\nX = 0\n .endif", 2, "can't be resolved")]
    [InlineData("Y = 0\n .if X\n .else\n .endif\n .weak\nX = 0\n .endweak\n .if X == 0\nX = 1\n .endif", 3, "can't be resolved")]
    public void If_Errors(string source, int line, string message) => AssertError(source, line, message);

    // ── .weak ────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(" .weak\nX = 1\n .endweak\n .byte X", "01")]
    [InlineData(" .weak\nX = 1\n .endweak\n .byte X\nX = 7", "07")]
    [InlineData("X = 7\n .weak\nX = 1\n .endweak\n .byte X", "07")]
    [InlineData(" .weak\nX = 1\n .endweak\n .if X != 0\n .byte 9\n .endif\n rts\nX = 0", "60")]
    [InlineData(" .weak\nzp = $3b\n .endweak\n lda (zp),y\n lda zp", "B1 3B A5 3B")]
    [InlineData(" .weak\nsub nop\n .endweak\nsub rts\n jsr sub", "EA 60 20 01 10")]   // the label moves, the code stays
    public void Weak(string source, string expected) => AssertAssembles(source, expected);

    [Theory]
    [InlineData(" .weak", 2, "'.weak' has no matching '.endweak'")]
    [InlineData(" .endweak", 2, "'.endweak' has no matching '.weak'")]
    [InlineData(" .weak\nX = 1\nX = 2\n .endweak", 4, "Duplicate constant")]
    [InlineData(" .weak extra\n .endweak", 2, "on a line of its own")]
    public void Weak_Errors(string source, int line, string message) => AssertError(source, line, message);

    [Fact]
    public void Weak_OverriddenDefinition_IsNotTheSymbolsDefinition()
    {
        var kinds = AsmSymbolIndex.Analyze(" .weak\nX = 1\n .endweak\nX = 2\n .if X\n .fill X\n .endif")
            .Select(o => (o.LineNumber, o.Kind));

        Assert.Equal(
            [(2, AsmSymbolKind.Reference), (4, AsmSymbolKind.ConstantDefinition), (5, AsmSymbolKind.Reference), (6, AsmSymbolKind.Reference)],
            kinds);
    }

    // ── Expressions ──────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("1+2*3", 7)]
    [InlineData("(1+2)*3", 9)]
    [InlineData("8-2-1", 5)]
    [InlineData("-7/2", -4)]
    [InlineData("-7%4", 1)]
    [InlineData("7 % %100", 3)]
    [InlineData("1+1<<2", 8)]
    [InlineData("6 & 3 | 8", 10)]
    [InlineData("5 ^ 1", 4)]
    [InlineData("1|2==2", 0)]          // unlike in C, "|" comes before "=="
    [InlineData("<$1234+1", 0x35)]     // "<" applies to everything after it
    [InlineData(">$12ff+1", 0x13)]
    [InlineData("!1+1", 1)]
    [InlineData("-2**2", -4)]
    [InlineData("2**3**1", 8)]
    [InlineData("10-+3", 7)]
    [InlineData("~0", -1)]
    [InlineData("5&&3", 3)]
    [InlineData("0||4", 4)]
    [InlineData("1||0&&0", 1)]
    [InlineData("3 != 3", 0)]
    [InlineData("3 <> 4", 1)]
    [InlineData("3 >= 3", 1)]
    [InlineData("3 <= 2", 0)]
    public void Expression_Values(string text, long expected)
    {
        Assert.True(AsmExpression.TryParse(text, out var expression, out string? error), error);
        Assert.True(expression!.TryEvaluate(NoSymbols, out long value, out error), error);
        Assert.Equal(expected, value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("1+")]
    [InlineData("(1")]
    [InlineData("1)")]
    [InlineData("$xyz")]
    [InlineData("%12")]
    [InlineData("1 + <2")]
    [InlineData("\"a\"")]
    public void Expression_Malformed(string text)
    {
        Assert.False(AsmExpression.TryParse(text, out _, out string? error));
        Assert.NotNull(error);
    }

    [Theory]
    [InlineData("2**99999999")]
    [InlineData("$7fffffff*$7fffffff*$7fffffff")]
    [InlineData("1<<64")]
    [InlineData("1<<-1")]
    [InlineData("1%0")]
    public void Expression_WithNoUsableValue_IsAnErrorNotACrash(string text)
    {
        Assert.True(AsmExpression.TryParse(text, out var expression, out _));
        Assert.False(expression!.TryEvaluate(NoSymbols, out long _, out string? error));
        Assert.NotNull(error);
    }

    [Theory]
    [InlineData("(")]
    [InlineData("~")]
    [InlineData("<")]
    [InlineData("1+")]
    [InlineData("2**")]
    public void Expression_VeryLong_IsAnErrorNotACrash(string repeated)
    {
        string text = string.Concat(Enumerable.Repeat(repeated, 50_000)) + "1";
        Assert.False(AsmExpression.TryParse(text, out _, out _));
    }

    // ── Editor ───────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("+   lda #1", 0)]
    [InlineData("  - rts", 2)]
    [InlineData("+", 0)]
    public void TryMatchLabel_FindsAnonymousLabels_ForHighlighting(string line, int expectedStart)
    {
        Assert.True(AsmLineParser.TryMatchLabel(line, out int start, out int length, out bool hasColon));
        Assert.Equal((expectedStart, 1, false), (start, length, hasColon));
    }

    [Fact]
    public void FormatCode_DoesNotChangeWhatIsAssembled()
    {
        const string source = "* = $1000\n .weak\nN = 2 ; default\n .endweak\n- lda buf,x ; next\n beq +\n .if N != 0\n dex\n .endif\n bpl -\n+ rts\nbuf .fill N ; data";

        Assert.Equal(Assemble(source), Assemble(AsmCodeFormatter.Format(source, 9, 33)));
    }

    // The warning catches a mistyped mnemonic, so it doesn't apply to longer names, such as the
    // routines a library file offers to other programs.
    [Fact]
    public void UnusedLabelWithoutColon_IsOnlyWarnedAboutWhenItCouldBeAMnemonic()
    {
        var result = new Asm6502Assembler().Assemble("mus_play\n nop\nTAB1\nRST\n rts");

        Assert.Equal(4, Assert.Single(result.Warnings).LineNumber);
    }

    #endregion

    #region Arithmetic in operands, data and constants

    // The expected bytes are 64tass's own output for this source.
    [Fact]
    public void Arithmetic_WorksEverywhereAValueDoes()
    {
        const string source = """
             * = $1000+16
            W = 40
            SIZE = end-start
            Z = ZB*2+1
            ZB = 8
            start lda #W*2
             lda #SIZE
             lda W*2,x
             lda $0400+W*2,x
             lda (ZB+1)*2
             lda (ZB+1)*(ZB-1)
             lda (ZB*2),y
             lda (ZB*2,x)
             sta start+W*2+1
             lda #<start+W*10
             lda #>(start+W*10)
             lda #(<start)+1
             lda #~W&255
             lda Z
            end .byte W*2, <W*10, >W*10, end-start, (W+2)/2
             .word W*25, end-start, start+W*2, -1&$ffff
             .word *, *
            """;

        Assert.Equal("A9 50 A9 1E B5 50 BD 50 04 A5 12 A5 3F B1 10 A1 10 8D 61 10 A9 A0 A9 11 A9 11 A9 D7 A5 11 50 90 01 1E 15 E8 03 1E 00 60 10 FF FF 3B 10 3B 10",
            string.Join(" ", Assemble(source).Select(b => b.ToString("X2"))));
    }

    [Theory]
    [InlineData("W = 40\n lda #W*2", "A9 50")]
    [InlineData("W = 40\n lda W*2", "A5 50")]
    [InlineData("W = 40\n sta $0400+W*12,x", "9D E0 05")]
    [InlineData(" lda #<($0400 + 12 * 40 + 12)\n lda #>($0400 + 12 * 40 + 12)", "A9 EC A9 05")]
    [InlineData(" lda #-1\n lda #<-5\n lda #>-5", "A9 FF A9 FB A9 FF")]
    [InlineData("N = -3\n .byte <N, >N, <-5, >-5", "FD FF FB FF")]
    [InlineData("A1 = 3\n lda (A1+1)*(A1-1)", "A5 08")]
    [InlineData("P = $10\n lda (P*2),y\n lda (P*2,x)", "B1 20 A1 20")]
    [InlineData("s nop\n jmp s+2*3", "EA 4C 06 10")]
    [InlineData("s nop\ne lda #(e-s)*4", "EA A9 04")]
    [InlineData("s nop\n nop\ne lda #(e-s)*4", "EA EA A9 08")]
    [InlineData(" bne *+2*2\n nop\n nop", "D0 02 EA EA")]
    [InlineData(" lda (+)+2*1\n+ nop", "AD 05 10 EA")]
    public void Arithmetic_InOperandsAndData_Assembles(string source, string expected) => AssertAssembles(source, expected);

    [Theory]
    [InlineData("A1 = B1*2\nB1 = C1+1\nC1 = 4\n lda #A1", "A9 0A")]
    [InlineData("SIZE = last-first\nfirst nop\n nop\nlast lda #SIZE*2", "EA EA A9 04")]
    public void Constants_CanUseNamesDefinedLater(string source, string expected) => AssertAssembles(source, expected);

    [Fact]
    public void Constants_DefinedByEachOther_AreAnError()
    {
        var result = new Asm6502Assembler().Assemble("A1 = B1+1\nB1 = A1+1\n lda #A1");

        Assert.False(result.Success);
        Assert.NotEmpty(result.Errors);
    }

    [Fact]
    public void Origin_CanUseConstantsAndArithmetic()
    {
        var result = new Asm6502Assembler().Assemble("BASE = $0800\n* = BASE*2+1\n nop");

        Assert.True(result.Success, string.Join("; ", result.Errors.Select(e => e.Message)));
        Assert.Equal(new byte[] { 0x01, 0x10, 0xEA }, result.PrgBytes);
    }

    // The value would fit zero page, but a label's address isn't final while sizes are chosen.
    [Fact]
    public void Address_UsingALabel_IsAbsoluteUnlessForced() =>
        AssertAssembles("s nop\ne lda e-s\n lda @b e-s", "EA AD 01 00 A5 01");

    [Theory]
    [InlineData(" lda #200*2", "does not fit an 8-bit")]
    [InlineData(" lda $FFFF*2", "does not fit")]
    [InlineData(" lda #missing*2", "missing")]
    [InlineData(" lda #5/0", "zero")]
    [InlineData(" lda #5*", "Malformed operand")]
    [InlineData(" .byte -1", "out of range")]
    [InlineData(" .word -1", "out of range")]
    public void Arithmetic_Mistakes_AreReported(string source, string message) => AssertError(source, 2, message);

    [Fact]
    public void Arithmetic_CountsAsUsingALabel()
    {
        var result = new Asm6502Assembler().Assemble("abc nop\n lda #<(abc*2)");

        Assert.True(result.Success);
        Assert.Empty(result.Warnings);
    }

    #endregion

    #region Private Methods

    private static byte[] Assemble(string source)
    {
        var result = new Asm6502Assembler().Assemble(source);
        Assert.True(result.Success, string.Join("; ", result.Errors.Select(e => $"L{e.LineNumber}: {e.Message}")));
        return result.PrgBytes![2..];
    }

    private static void AssertAssembles(string source, string expected) =>
        Assert.Equal(expected, string.Join(" ", Assemble("* = $1000\n" + source).Select(b => b.ToString("X2"))));

    // Line numbers include the "* = $1000" line that comes first.
    private static void AssertError(string source, int line, string message)
    {
        var result = new Asm6502Assembler().Assemble("* = $1000\n" + source);

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.LineNumber == line && e.Message.Contains(message));
    }

    private static bool NoSymbols(string name, out int value, out string? error)
    {
        value = 0;
        error = $"No value for {name}.";
        return false;
    }

    #endregion
}
