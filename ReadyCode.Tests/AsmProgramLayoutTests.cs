// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using ReadyCode.Assembler;
using ReadyCode.Tokenizer;
using Xunit;

namespace ReadyCode.Tests;

/// <summary>
/// Tests for what decides where a program's bytes go and how it starts: more than one ".org",
/// ".binary" files, format() text, and a BASIC line written in the source. The expected bytes are
/// 64tass's own output.
/// </summary>
public class AsmProgramLayoutTests
{
    #region Private Fields

    private const string _mainPath = @"C:\game\main.asm";

    private readonly Dictionary<string, byte[]> _binaries = new(StringComparer.OrdinalIgnoreCase)
    {
        [@"C:\game\f.bin"] = [0x01, 0x08, 0x41, 0x42, 0x43, 0x44, 0x45, 0x46, 0x47, 0x48],
    };

    #endregion

    #region Public Methods

    // ── format() ─────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("format(\"%d,%x,%X\", 2061, 255, 255), 1", "2061,ff,FF\x01")]
    [InlineData("format(\"%5d|%05d|%-5d|%4x|%04x\", 42, 42, 42, 171, 171)", "   42|00042|42   |  ab|00ab")]
    [InlineData("format(\"%%%d\", -7)", "%-7")]
    [InlineData("format(\"%b\", 5)", "101")]
    [InlineData("\"a\", format(\"%d\", (2+1)*4), \"b\", format(\"%d\", 5), 33", "a12b5!")]
    [InlineData("format(\"hi, %d\", *)", "hi, 4096")]
    public void Format_WritesNumbersIntoText(string list, string expected)
    {
        // The default encoding swaps the case of letters, so compare in one that doesn't matter.
        byte[] bytes = Assemble($"* = $1000\n .text {list}").PrgBytes![2..];
        byte[] plain = [.. expected.Select(c => AsmTextEncoder.Encode(c, AsmTextEncoding.Ascii))];

        Assert.Equal(plain, bytes);
    }

    // The start of Composer 64's show.asm: the text's length moves the label it names.
    [Fact]
    public void Format_CanUseALabelAfterIt()
    {
        var result = Assemble("sys = $9e\n* = $0801\n .word (+), 2026\n .null $9e, format(\"%d\", start)\n+ .word 0\nstart sei");

        Assert.Equal("01 08 0B 08 EA 07 9E 32 30 36 31 00 00 00 78", Hex(result.PrgBytes!));
        Assert.Equal(0x080D, result.Labels["start"]);
    }

    [Fact]
    public void Format_MovesTheSymbolsAfterItInTheSameList() =>
        AssertAssembles("n = 1234\n .byte <n, format(\"%d\", n), <n, >n", "D2 31 32 33 34 D2 04");

    [Theory]
    [InlineData("format(\"%d\")", "1 place(s) for a number, but 0 value(s)")]
    [InlineData("format(\"%d\", 1, 2)", "but 2 value(s)")]
    [InlineData("format(\"%q\", 1)", "\"%q\" isn't supported")]
    [InlineData("format(\"%999d\", 1)", "too large")]
    [InlineData("format(\"%d\", missing)", "Undefined label \"missing\"")]
    [InlineData("format(5)", "Write it like")]
    [InlineData("format(\"%d\", 1", "Write it like")]
    public void Format_Mistakes_AreReported(string list, string message) => AssertError($" .text {list}", 2, message);

    // A name that merely starts with "format" is still an ordinary symbol.
    [Fact]
    public void Format_WithoutParentheses_IsASymbol() => AssertAssembles("format = 7\n .byte format, format+1", "07 08");

    // ── More than one ".org" ─────────────────────────────────────────────────────

    [Fact]
    public void Origin_LaterOnesMoveTheCode_FillingGapsWithZeros() =>
        AssertAssembles("s .byte 3\n*=*+3\n .byte 4\n* = (*+7)&$fff8\n .byte 5\n .word s", "03 00 00 00 04 00 00 00 05 00 10");

    [Fact]
    public void Origin_LowerThanTheFirst_LoadsThereButStartsAtTheFirstCode()
    {
        var result = Assemble("* = $1004\nmain rts\n* = $1000\n .byte 1,2");

        Assert.Equal("00 10 01 02 00 00 60", Hex(result.PrgBytes!));
        Assert.Equal(0x1004, result.Origin);
        Assert.Equal(0x1004, result.Labels["main"]);
    }

    [Fact]
    public void Origin_SpaceReservedAtTheEnd_IsNotInTheFile()
    {
        var result = Assemble("* = $1000\n lda buffer\nbuffer\n* = *+100\nafter = *");

        Assert.Equal("00 10 AD 03 10", Hex(result.PrgBytes!));
        Assert.Equal(0x1067, result.Constants["after"]);
    }

    [Fact]
    public void Origin_OverlappingBlocks_KeepTheLaterBytesAndWarnOnce()
    {
        var result = Assemble("* = $1000\n .byte 1,2,3\n* = $1001\n .byte 9\n .byte 8");

        Assert.Equal("00 10 01 09 08", Hex(result.PrgBytes!));
        var warning = Assert.Single(result.Warnings);
        Assert.Equal(4, warning.LineNumber);
        Assert.Contains("overlap", warning.Message);
    }

    [Fact]
    public void Origin_UsingALaterLabel_IsAnError() => AssertError(" nop\n* = later\nlater nop", 3, "isn't defined before this line");

    [Theory]
    [InlineData("* = $ffff\n nop", null)]
    [InlineData("* = $ffff\n nop\n nop", 4)]
    [InlineData("* = $fffe\n lda $1234", 3)]
    [InlineData("* = $ffff\n nop\n* = $2000\n nop", null)]
    public void Code_PastTheEndOfMemory_IsAnError(string source, int? line)
    {
        var result = new Asm6502Assembler().Assemble("* = $1000\n" + source);

        Assert.Equal(line == null, result.Success);
        if (line != null) Assert.Contains(result.Errors, e => e.LineNumber == line && e.Message.Contains("end of memory"));
    }

    // ── ".binary" ────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("\"f.bin\"", "01 08 41 42 43 44 45 46 47 48")]
    [InlineData("'f.bin', SKIP", "41 42 43 44 45 46 47 48")]
    [InlineData("\"f.bin\", SKIP, SKIP+1", "41 42 43")]
    [InlineData("\"f.bin\", 2, 50", "41 42 43 44 45 46 47 48")]
    [InlineData("\"f.bin\", -2", "47 48")]
    [InlineData("\"f.bin\", 50", "")]
    public void Binary_EmitsTheFilesBytes(string arguments, string expected) =>
        AssertAssembles($"SKIP = 2\ndata .binary {arguments}\n .word data", (expected + " 00 10").TrimStart());

    [Theory]
    [InlineData("\"missing.bin\"", "wasn't found")]
    [InlineData("f.bin", "needs a file name in quotes")]
    [InlineData("\"f.bin\", 1, 2, 3", "takes a file name")]
    [InlineData("\"f.bin\", nowhere", "isn't a constant")]
    [InlineData("\"f.bin\", 0, -1", "can't be negative")]
    [InlineData("\"\\\\server\\share\\f.bin\"", "network share")]
    public void Binary_Mistakes_AreReported(string arguments, string message) => AssertError($" .binary {arguments}", 2, message);

    [Fact]
    public void Binary_InAnIncludedFile_IsFoundFromThatFilesFolder()
    {
        _binaries[@"C:\game\art\s.bin"] = [7];

        var result = new Asm6502Assembler().Assemble("* = $1000\n .include \"art/a.asm\"", sourcePath: _mainPath,
            readFile: _ => " .binary \"s.bin\"", readBinary: _binaries.GetValueOrDefault);

        Assert.True(result.Success, string.Join("; ", result.Errors.Select(e => e.Message)));
        Assert.Equal("00 10 07", Hex(result.PrgBytes!));
    }

    [Fact]
    public void Binary_InExcludedCode_IsIgnored() => AssertAssembles(" .if 0\n .binary \"missing.bin\"\n .endif\n nop", "EA");

    // ── Starting the program ─────────────────────────────────────────────────────

    [Theory]
    [InlineData(" nop", true)]                                                            // the stub added without ".org"
    [InlineData("* = $0801\n .word (+), 2026\n .null $9e, \"2061\"\n+ .word 0\n nop", true)]
    [InlineData("* = $0801\n .byte $0c,$08,$0a,0,$9e,\"2061\",0,0,0\n nop", true)]         // a link that's one out, which BASIC corrects
    [InlineData("* = $0801\n sei\n lda #$7f\n sta $dc0d\n lda #0\n rts", false)]           // machine code, not BASIC
    [InlineData("* = $c000\n lda #0\n rts", false)]
    public void StartsWithBasicLine_TellsRunFromSys(string source, bool expected) =>
        Assert.Equal(expected, new PrgConverter().StartsWithBasicLine(Assemble(source).PrgBytes!));

    #endregion

    #region Private Methods

    private static string Hex(byte[] bytes) => string.Join(" ", bytes.Select(b => b.ToString("X2")));

    private AssemblyResult Assemble(string source)
    {
        var result = new Asm6502Assembler().Assemble(source, sourcePath: _mainPath, readBinary: _binaries.GetValueOrDefault);
        Assert.True(result.Success, string.Join("; ", result.Errors.Select(e => $"L{e.LineNumber}: {e.Message}")));
        return result;
    }

    private void AssertAssembles(string source, string expected) =>
        Assert.Equal(expected, Hex(Assemble("* = $1000\n" + source).PrgBytes![2..]));

    // Line numbers include the "* = $1000" line that comes first.
    private void AssertError(string source, int line, string message)
    {
        var result = new Asm6502Assembler().Assemble("* = $1000\n" + source, sourcePath: _mainPath, readBinary: _binaries.GetValueOrDefault);

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.LineNumber == line && e.Message.Contains(message));
    }

    #endregion
}
