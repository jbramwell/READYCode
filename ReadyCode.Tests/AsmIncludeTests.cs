// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using ReadyCode.Assembler;
using ReadyCode.Diagnostics;
using Xunit;

namespace ReadyCode.Tests;

/// <summary>
/// Tests for the ".include" directive. The main file is C:\game\main.asm, starting at $1000.
/// </summary>
public class AsmIncludeTests
{
    #region Private Fields

    private const string _mainPath = @"C:\game\main.asm";

    private readonly Dictionary<string, string> _files = new(StringComparer.OrdinalIgnoreCase);

    #endregion

    #region Public Methods

    // ── What is assembled ────────────────────────────────────────────────────────

    [Fact]
    public void Include_PutsTheFilesLinesInPlace_SharingLabelsBothWays()
    {
        _files[@"C:\game\lib.asm"] = "helper lda size\n rts";

        AssertAssembles(" jsr helper\n .include \"lib.asm\"\nsize .byte 5", "20 03 10 AD 07 10 60 05");
    }

    [Theory]
    [InlineData("sub/b.asm")]
    [InlineData(@"sub\b.asm")]
    [InlineData(@"C:\game\sub\b.asm")]
    [InlineData("../game/sub/b.asm")]
    public void Include_NestedPathsStartFromTheIncludingFile(string name)
    {
        _files[@"C:\game\sub\b.asm"] = " .byte 2\n .include \"c.asm\"\n+ .byte 9";
        _files[@"C:\game\sub\c.asm"] = "cc .byte 3";

        // The label on the ".include" line, and the "+" inside the file, both match 64tass.
        AssertAssembles($" bne +\nlab .include \"{name}\"\n .word lab, cc", "D0 02 02 03 09 02 10 03 10");
    }

    [Fact]
    public void Include_AcceptsSingleQuotesAndAComment()
    {
        _files[@"C:\game\a.asm"] = " .byte 1";

        AssertAssembles(" .include 'a.asm'   ; the first\n .include \"a.asm\";again", "01 01");
    }

    [Fact]
    public void Include_InExcludedCode_IsIgnored()
    {
        AssertAssembles(" .if 0\n .include \"missing.asm\"\n .endif\n .byte 1", "01");
    }

    [Fact]
    public void Include_CanDefineTheConstantsAConditionUses()
    {
        _files[@"C:\game\config.asm"] = "DEBUG = 1";

        AssertAssembles(" .if DEBUG\n .byte 7\n .endif\n .include \"config.asm\"", "07");
    }

    [Fact]
    public void Include_InsideWeak_MakesTheWholeFileDefaults()
    {
        _files[@"C:\game\defaults.asm"] = "SPEED = 5\nLIVES = 3";

        AssertAssembles(" .weak\n .include \"defaults.asm\"\n .endweak\nSPEED = 6\n .byte SPEED, LIVES", "06 03");
    }

    [Fact]
    public void Include_EncodingCarriesOverToTheRestOfTheFile()
    {
        _files[@"C:\game\enc.asm"] = " .encoding \"screencode_upper\"";

        AssertAssembles(" .text \"A\"\n .include \"enc.asm\"\n .text \"A\"", "41 01");
    }

    [Fact]
    public void Include_FillInTwoFilesOnTheSameLineNumber()
    {
        _files[@"C:\game\a.asm"] = "\n .fill 3, 1";

        AssertAssembles(" .fill 1, 9\n .include \"a.asm\"", "09 01 01 01");
    }

    [Fact]
    public void Include_ReadsFromDiskByDefault()
    {
        string folder = Directory.CreateTempSubdirectory("readycode-include-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "data.asm"), " .byte 1, 2\r\n", new System.Text.UTF8Encoding(true));

            var result = new Asm6502Assembler().Assemble("* = $1000\n .include \"data.asm\"", sourcePath: Path.Combine(folder, "main.asm"));

            Assert.True(result.Success);
            Assert.Equal([0x00, 0x10, 1, 2], result.PrgBytes!);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    // ── Errors ───────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(" .include \"nope.asm\"", @"C:\game\nope.asm")]
    [InlineData(" .include nope.asm", "needs a file name in quotes")]
    [InlineData(" .include \"nope.asm", "needs a file name in quotes")]
    [InlineData(" .include \"\"", "needs a file name in quotes")]
    [InlineData(" .include", "needs a file name in quotes")]
    [InlineData(" .include \"main.asm\"", "already being included")]
    [InlineData(" .include \"loop.asm\"", "already being included")]
    [InlineData(@" .include ""\\server\share\a.asm""", "network share")]
    [InlineData(" .include \"locked.asm\"", "can't be read: locked")]
    public void Include_Errors(string source, string message)
    {
        _files[@"C:\game\loop.asm"] = " .include \"LOOP.asm\"";
        _files[@"C:\game\locked.asm"] = "throw";

        var error = Assert.Single(Assemble(source).Errors);

        Assert.Equal(2, error.SourceFile == null ? error.LineNumber : error.MainLineNumber);
        Assert.Contains(message, error.Message);
    }

    [Fact]
    public void Include_FromAnUnsavedFile_SaysToSaveIt()
    {
        var error = Assert.Single(new Asm6502Assembler().Assemble(" .include \"a.asm\"", readFile: ReadFile).Errors);

        Assert.Contains("until this file is saved", error.Message);
    }

    [Fact]
    public void Include_ThatMultiplies_IsStopped()
    {
        for (int i = 0; i < 9; i++)
            _files[$@"C:\game\f{i}.asm"] = string.Concat(Enumerable.Repeat($" .include \"f{i + 1}.asm\"\n", 10));
        _files[@"C:\game\f9.asm"] = " nop";

        Assert.Contains(Assemble(" .include \"f0.asm\"").Errors, e => e.Message.Contains("already includes 1000 files"));
    }

    [Fact]
    public void Include_BlocksMustEndInTheFileTheyStartIn()
    {
        _files[@"C:\game\open.asm"] = " .if 1";
        _files[@"C:\game\close.asm"] = "\n .endif";

        var errors = Assemble(" .if 1\n .include \"close.asm\"\n .endif\n .include \"open.asm\"").Errors;

        Assert.Equal([("close.asm", 2, 3), ("open.asm", 1, 5)],
            errors.Select(e => (Path.GetFileName(e.SourceFile), e.LineNumber, e.MainLineNumber)));
    }

    [Fact]
    public void ErrorsInAnIncludedFile_SayWhereTheyAre()
    {
        _files[@"C:\game\a.asm"] = "\n .include \"b.asm\"";
        _files[@"C:\game\b.asm"] = "\n\n lda nowhere";

        string source = "* = $1000\n nop\n .include \"a.asm\"";
        var result = new Asm6502Assembler().Assemble(source, sourcePath: _mainPath, readFile: ReadFile);

        Assert.Equal("b.asm, line 3: Undefined label \"nowhere\".", Assert.Single(result.Errors).Describe());

        // In the editor it's marked on the main file's ".include" line.
        var diagnostic = Assert.Single(AsmDiagnostics.Analyze(source, result));
        Assert.Equal(source.IndexOf(" .include", StringComparison.Ordinal), diagnostic.Offset);
        Assert.Equal((@"C:\game\b.asm", 3), (diagnostic.SourceFile, diagnostic.SourceLine));
    }

    [Fact]
    public void ErrorsInTheMainFile_AfterAnInclude_KeepTheirLineNumbers()
    {
        _files[@"C:\game\a.asm"] = "\n\n\n\n nop";

        var error = Assert.Single(Assemble(" .include \"a.asm\"\n lda nowhere").Errors);

        Assert.Equal("Line 3: Undefined label \"nowhere\".", error.Describe());
    }

    // ── Editor ───────────────────────────────────────────────────────────────────

    [Fact]
    public void SymbolsAndListing_SayWhichFileTheyAreIn()
    {
        _files[@"C:\game\a.asm"] = "SIZE = 4\nhelper rts";

        var result = Assemble(" jsr helper\n .include \"a.asm\"");

        Assert.Contains(new AsmSymbolOccurrence("helper", 2, AsmSymbolKind.LabelDefinition, @"C:\game\a.asm"), AsmSymbolIndex.Analyze(result.ParsedLines));
        Assert.Contains(new AsmSymbolOccurrence("helper", 2, AsmSymbolKind.Reference), AsmSymbolIndex.Analyze(result.ParsedLines));
        Assert.Equal([(2, null), (2, @"C:\game\a.asm")], result.ListingEntries.Select(e => (e.LineNumber, e.SourceFile)));
        Assert.Equal(0x1003, result.Labels["helper"]);
        Assert.Equal(4, result.Constants["SIZE"]);
    }

    [Fact]
    public void Warnings_InAnIncludedFile_AreNotShownInTheMainFile()
    {
        _files[@"C:\game\a.asm"] = "TMP\n rts";

        var result = Assemble(" .include \"a.asm\"");

        Assert.True(result.Success);
        Assert.Empty(AsmDiagnostics.Analyze("* = $1000\n .include \"a.asm\"", result));
    }

    // ── Editing an included file ─────────────────────────────────────────────────

    [Fact]
    public void ViewFrom_AnIncludedFile_UsesTheProgramsLabels_AndShowsOnlyItsOwnProblems()
    {
        const string lib = @"C:\game\lib.asm";
        _files[lib] = "play lda song\n sta nowhere\n rts";
        _files[@"C:\game\song.asm"] = "song .byte 1\n .word missing";

        var result = Assemble(" jsr play\n lda absent\n .include \"lib.asm\"\n .include \"song.asm\"");
        var view = result.ViewFrom(lib, _mainPath);

        Assert.True(result.Includes(@"c:\GAME\lib.asm"));
        Assert.False(result.Includes(_mainPath));
        Assert.Equal(3, result.Errors.Count);
        Assert.Equal("Line 2: Undefined label \"nowhere\".", Assert.Single(view.Errors).Describe());

        // "play" is defined here and used in the main file; "song" is the other way around.
        var symbols = AsmSymbolIndex.Analyze(view.ParsedLines);
        Assert.Contains(new AsmSymbolOccurrence("play", 1, AsmSymbolKind.LabelDefinition), symbols);
        Assert.Contains(new AsmSymbolOccurrence("play", 2, AsmSymbolKind.Reference, _mainPath), symbols);
        Assert.Contains(new AsmSymbolOccurrence("song", 1, AsmSymbolKind.Reference), symbols);
        Assert.Contains(new AsmSymbolOccurrence("song", 1, AsmSymbolKind.LabelDefinition, @"C:\game\song.asm"), symbols);
    }

    [Fact]
    public void ViewFrom_AFileIncludedTwice_ShowsEachLineAndProblemOnce()
    {
        const string lib = @"C:\game\lib.asm";
        _files[lib] = " lda nowhere\n rts";

        var view = Assemble(" .include \"lib.asm\"\n .include \"LIB.asm\"").ViewFrom(lib, _mainPath);

        Assert.Single(view.Errors);
        Assert.Equal([1, 2], view.ParsedLines.Where(l => l.SourceFile == null).Select(l => l.LineNumber));
    }

    [Fact]
    public void FindViewFrom_PicksTheProgramThatIncludesTheFile_WithTheFewestProblems()
    {
        const string lib = @"C:\game\lib.asm";
        _files[lib] = " lda song";
        var unrelated = Assemble(" rts");
        var partial = Assemble(" .include \"lib.asm\"");
        var whole = Assemble(" .include \"lib.asm\"\nsong .byte 1");

        Assert.Null(AssemblyResult.FindViewFrom(lib, []));
        Assert.Null(AssemblyResult.FindViewFrom(lib, [(_mainPath, unrelated)]));
        Assert.Single(AssemblyResult.FindViewFrom(lib, [(_mainPath, unrelated), (_mainPath, partial)])!.Errors);
        Assert.Empty(AssemblyResult.FindViewFrom(lib, [(_mainPath, partial), (_mainPath, whole)])!.Errors);
    }

    #endregion

    #region Private Methods

    private AssemblyResult Assemble(string source) =>
        new Asm6502Assembler().Assemble("* = $1000\n" + source, sourcePath: _mainPath, readFile: ReadFile);

    private void AssertAssembles(string source, string expected)
    {
        var result = Assemble(source);
        Assert.True(result.Success, string.Join("; ", result.Errors.Select(e => e.Describe())));
        Assert.Equal(expected, string.Join(" ", result.PrgBytes![2..].Select(b => b.ToString("X2"))));
    }

    private string? ReadFile(string fullPath)
    {
        if (!_files.TryGetValue(fullPath, out string? text)) return null;
        return text == "throw" ? throw new IOException("locked") : text;
    }

    #endregion
}
