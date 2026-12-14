// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using ReadyCode.Assembler;
using ReadyCode.Tokenizer;
using Xunit;
using Encoding = System.Text.Encoding;

namespace ReadyCode.Tests;

/// <summary>
/// Tests for <see cref="Asm6502Assembler"/> and its supporting types.
/// </summary>
public class Asm6502AssemblerTests
{
    #region Public Methods

    // Pins the exact byte layout the BASIC loader stub trick depends on: appending machine code
    // right after PrgConverter.ConvertToPrg("10 SYS 2062") must land the first code byte at
    // memory address $080E (decimal 2062), matching the SYS target. If PrgConverter's tokenized
    // output ever changes shape, this test - not a silently-wrong load address - must fail first.
    [Fact]
    public void StubLine_ProducesFifteenByteStubLandingCodeAt080E()
    {
        byte[] stub = new PrgConverter().ConvertToPrg("10 SYS 2062");

        Assert.Equal(15, stub.Length);
        Assert.Equal(new byte[]
        {
            0x01, 0x08,             // load address $0801
            0x0C, 0x08,             // next-line link -> $080C (end-of-program marker)
            0x0A, 0x00,             // line number 10
            0x9E,                   // SYS token
            0x20,                   // space
            0x32, 0x30, 0x36, 0x32, // "2062"
            0x00,                   // line terminator
            0x00, 0x00,             // end-of-program marker
        }, stub);
    }

    // ── Addressing-mode families ─────────────────────────────────────────────────

    [Fact]
    public void Assemble_ImmediateAddressing()
    {
        Assert.Equal(new byte[] { 0xA9, 0x41 }, AssembleCode("LDA #$41"));
    }

    [Fact]
    public void Assemble_ZeroPageAddressing()
    {
        Assert.Equal(new byte[] { 0xA5, 0x02 }, AssembleCode("LDA $02"));
    }

    [Fact]
    public void Assemble_AbsoluteAddressing()
    {
        Assert.Equal(new byte[] { 0xAD, 0x00, 0x02 }, AssembleCode("LDA $0200"));
    }

    [Fact]
    public void Assemble_ZeroPageIndexedXAddressing()
    {
        Assert.Equal(new byte[] { 0xB5, 0x10 }, AssembleCode("LDA $10,X"));
    }

    [Fact]
    public void Assemble_AbsoluteIndexedYAddressing()
    {
        Assert.Equal(new byte[] { 0xB9, 0x00, 0x02 }, AssembleCode("LDA $0200,Y"));
    }

    // A "$" literal written with more than 2 hex digits (e.g. "$00F0") explicitly requests an
    // absolute operand even when the value would fit zero-page - the same convention
    // Asm6502Disassembler's own output relies on, so a disassembly listing round-trips back to
    // byte-identical machine code instead of silently narrowing to zero-page (which would shrink
    // the instruction by a byte and desync every address after it).
    [Fact]
    public void Assemble_FourDigitHexLiteralBelow256_ForcesAbsoluteAddressing()
    {
        Assert.Equal(new byte[] { 0xAD, 0xF0, 0x00 }, AssembleCode("LDA $00F0"));
    }

    [Fact]
    public void Assemble_FourDigitHexLiteralBelow256_ForcesAbsoluteIndexedXAddressing()
    {
        Assert.Equal(new byte[] { 0x9D, 0xF0, 0x00 }, AssembleCode("STA $00F0,X"));
    }

    [Fact]
    public void Assemble_TwoDigitHexLiteral_StillAssemblesZeroPage()
    {
        // Unaffected by the wide-hex-literal rule above - a genuine 2-digit literal still prefers
        // zero-page exactly as before.
        Assert.Equal(new byte[] { 0xA5, 0xF0 }, AssembleCode("LDA $F0"));
    }

    [Fact]
    public void Disassemble_ThenReassemble_AbsoluteModeLowAddressOperand_RoundTripsToIdenticalBytes()
    {
        // Reproduces the real-world failure this rule fixes: STA absolute,X targeting a low
        // ($00F0) address, followed by a branch. Disassembling then reassembling must reproduce
        // the exact original bytes - a 1-byte narrowing here would shift the branch's target
        // address without shifting the branch instruction itself, corrupting its offset.
        byte[] original = [0x9D, 0xF0, 0x00, 0xE8, 0xD0, 0xFB]; // STA $00F0,X; INX; BNE -5
        var disassembly = new Asm6502Disassembler().Disassemble(original, 0x0801);

        var result = new Asm6502Assembler().Assemble(disassembly.Source);
        Assert.True(result.Success, string.Join("; ", result.Errors.Select(e => $"L{e.LineNumber}: {e.Message}")));

        // An explicit ".org" (which Disassemble always emits) produces a raw 2-byte load-address
        // header, not AssembleCode's usual 15-byte BASIC stub.
        Assert.Equal(original, result.PrgBytes![2..]);
    }

    [Fact]
    public void Assemble_IndirectXAddressing()
    {
        Assert.Equal(new byte[] { 0x81, 0x20 }, AssembleCode("STA ($20,X)"));
    }

    [Fact]
    public void Assemble_IndirectYAddressing()
    {
        Assert.Equal(new byte[] { 0xB1, 0xFB }, AssembleCode("LDA ($FB),Y"));
    }

    [Fact]
    public void Assemble_JmpIndirectAbsolute()
    {
        Assert.Equal(new byte[] { 0x6C, 0x34, 0x12 }, AssembleCode("JMP ($1234)"));
    }

    [Fact]
    public void Assemble_AccumulatorAddressing()
    {
        Assert.Equal(new byte[] { 0x0A }, AssembleCode("ASL A"));
    }

    // ASL/LSR/ROL/ROR have no Implied form - only some real-world sources (Merlin among them)
    // write them with no operand at all to mean the accumulator, same as writing "A" explicitly.
    [Theory]
    [InlineData("ASL", 0x0A)]
    [InlineData("LSR", 0x4A)]
    [InlineData("ROL", 0x2A)]
    [InlineData("ROR", 0x6A)]
    public void Assemble_ShiftRotateMnemonicWithNoOperand_DefaultsToAccumulator(string mnemonic, byte expectedOpcode)
    {
        Assert.Equal(new byte[] { expectedOpcode }, AssembleCode(mnemonic));
    }

    [Fact]
    public void Assemble_ImpliedAddressing()
    {
        Assert.Equal(new byte[] { 0xEA }, AssembleCode("NOP"));
    }

    [Fact]
    public void Assemble_InvalidAddressingModeFails()
    {
        var result = new Asm6502Assembler().Assemble("STX #$00");

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.LineNumber == 1 && e.Message.Contains("STX"));
    }

    // ── Label references ─────────────────────────────────────────────────────────

    [Fact]
    public void Assemble_BackwardBranchProducesNegativeOffset()
    {
        // LOOP: DEX (1 byte, at origin) ; BNE LOOP (2 bytes, at origin+1).
        // offset = target - (branchAddr + 2) = origin - (origin + 1 + 2) = -3.
        byte[] code = AssembleCode("LOOP: DEX\nBNE LOOP");

        Assert.Equal(new byte[] { 0xCA, 0xD0, unchecked((byte)-3) }, code);
    }

    [Fact]
    public void Assemble_ForwardJsrResolvesToLaterLabelAddress()
    {
        // JSR SUB (3 bytes, at origin $080E) ; RTS (1 byte, at $0811) ; SUB: RTS (1 byte, at $0812).
        byte[] code = AssembleCode("JSR SUB\nRTS\nSUB: RTS");

        Assert.Equal(new byte[] { 0x20, 0x12, 0x08, 0x60, 0x60 }, code);
    }

    [Fact]
    public void Assemble_LabelOnlyAndCommentOnlyLinesAddNoBytes()
    {
        // A standalone label line and a comment-only line must contribute zero bytes, so START
        // resolves to the very first real instruction's address (the origin).
        byte[] code = AssembleCode("; just a comment\nSTART:\nLDA #$01\n; trailing comment\nSTA START");

        Assert.Equal(new byte[] { 0xA9, 0x01, 0x8D, 0x0E, 0x08 }, code);
    }

    // ── Branch range ──────────────────────────────────────────────────────────────

    [Fact]
    public void Assemble_BranchWithinRangeSucceeds()
    {
        string nops = string.Concat(Enumerable.Repeat("NOP\n", 125));
        byte[] code = AssembleCode($"BNE TARGET\n{nops}TARGET: NOP");

        Assert.Equal(0xD0, code[0]);
        Assert.Equal(125, (sbyte)code[1]);
    }

    [Fact]
    public void Assemble_BranchOutOfRangeFails()
    {
        string nops = string.Concat(Enumerable.Repeat("NOP\n", 200));
        var result = new Asm6502Assembler().Assemble($"BNE TARGET\n{nops}TARGET: NOP");

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.Message.Contains("out of range"));
    }

    // ── Malformed input ───────────────────────────────────────────────────────────

    [Fact]
    public void Assemble_UnknownMnemonicFails()
    {
        var result = new Asm6502Assembler().Assemble("    FOO $00"); // indented, so FOO is an instruction rather than a label

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.LineNumber == 1 && e.Message.Contains("FOO"));
    }

    [Fact]
    public void Assemble_UndefinedLabelFails()
    {
        var result = new Asm6502Assembler().Assemble("JMP MISSING");

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.Message.Contains("MISSING"));
    }

    [Fact]
    public void Assemble_DuplicateLabelFails()
    {
        var result = new Asm6502Assembler().Assemble("LBL: NOP\nLBL: NOP");

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.Message.Contains("Duplicate"));
    }

    [Fact]
    public void Assemble_MalformedOperandFails()
    {
        var result = new Asm6502Assembler().Assemble("LDA $ZZ");

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.LineNumber == 1);
    }

    // ── Empty source ──────────────────────────────────────────────────────────────

    [Fact]
    public void Assemble_EmptySourceProducesStubOnlyPrg()
    {
        var result = new Asm6502Assembler().Assemble("");

        Assert.True(result.Success);
        Assert.Equal(15, result.PrgBytes!.Length);
    }

    [Fact]
    public void Assemble_WhitespaceOnlySourceProducesStubOnlyPrg()
    {
        var result = new Asm6502Assembler().Assemble("   \n\n  \t\n");

        Assert.True(result.Success);
        Assert.Equal(15, result.PrgBytes!.Length);
    }

    // ── Constants ─────────────────────────────────────────────────────────────────

    [Fact]
    public void Assemble_ZeroPageConstantAssemblesZeroPage()
    {
        // Unlike a label, a constant's value is known immediately, so it's zero-page-eligible
        // exactly like an equivalent bare literal would be.
        byte[] code = AssembleCode("PTR = $fb\nLDA PTR");

        Assert.Equal(new byte[] { 0xA5, 0xFB }, code);
    }

    [Fact]
    public void Assemble_AbsoluteConstantAssemblesAbsolute()
    {
        // The user's real-world KERNAL CHROUT scenario: a constant naming an address above the
        // zero-page range, used as a JSR target.
        byte[] code = AssembleCode("chrout = $ffd2\njsr chrout");

        Assert.Equal(new byte[] { 0x20, 0xD2, 0xFF }, code);
    }

    [Fact]
    public void Assemble_ConstantCanBeUsedBeforeItsDeclarationLine()
    {
        byte[] code = AssembleCode("LDA CHROUT\nCHROUT = $ffd2");

        Assert.Equal(new byte[] { 0xAD, 0xD2, 0xFF }, code);
    }

    [Fact]
    public void Assemble_DuplicateConstantFails()
    {
        var result = new Asm6502Assembler().Assemble("X = $01\nX = $02\nNOP");

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.Message.Contains("Duplicate constant"));
    }

    [Fact]
    public void Assemble_ConstantCollidingWithLabelFails()
    {
        var result = new Asm6502Assembler().Assemble("LBL = $01\nLBL: NOP");

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.Message.Contains("already defined as a constant"));
    }

    [Fact]
    public void Assemble_ConstantAndLabelDifferingOnlyByCaseAreDistinctSymbols()
    {
        // Symbol names are case-sensitive (unlike mnemonics) - a common real-world style uses an
        // uppercase constant for a tunable value alongside a same-spelled lowercase label, e.g.
        // "DELAY" (a constant) and "delay:" (a subroutine), which must not collide.
        byte[] code = AssembleCode("DELAY = $30\ndelay:\nldx #DELAY\nrts");

        Assert.Equal(new byte[] { 0xA2, 0x30, 0x60 }, code);
    }

    [Fact]
    public void Assemble_ConstantReferencingUndefinedSymbolFails()
    {
        // "SOMETHING" is never defined anywhere - this is not "X = SOMETHING must be a numeric
        // literal" (a symbol reference is valid constant-value syntax - see the ".label" tests
        // below), it's specifically that the referenced symbol doesn't exist.
        var result = new Asm6502Assembler().Assemble("X = SOMETHING\nNOP");

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.LineNumber == 1 && e.Message.Contains("Undefined"));
    }

    // ── ".label" / "*" / symbol-referencing constants ───────────────────────────────
    // KickAssembler-style syntax ported from real-world disassemblies (see astro.asm on GitHub -
    // MyDeveloperThoughts/astroPANICdissassembly).

    [Fact]
    public void Assemble_LabelDirective_PlainLiteral_SameAsBareConstant()
    {
        byte[] code = AssembleCode(".label ptr = $fb\nLDA ptr");

        Assert.Equal(new byte[] { 0xA5, 0xFB }, code);
    }

    [Fact]
    public void Assemble_LabelDirective_CurrentAddress_ResolvesToThatPoint()
    {
        var result = new Asm6502Assembler().Assemble(".org $0810\nNOP\n.label here = *\nLDA #<here");

        Assert.True(result.Success, string.Join("; ", result.Errors.Select(e => e.Message)));
        Assert.Equal(0x11, result.PrgBytes![^1]); // low byte of $0811 (NOP is 1 byte, so "here" = $0811)
    }

    [Fact]
    public void Assemble_LabelDirective_SymbolPlusOffset_ResolvesRelativeToEarlierLabel()
    {
        // Mirrors astro.asm's ".label data = *" followed by ".label datsaucxlo = data+1".
        var result = new Asm6502Assembler().Assemble(
            ".org $0810\ndata:\n.byte $01,$02,$03\n.label second = data+1\nLDA second");

        Assert.True(result.Success, string.Join("; ", result.Errors.Select(e => e.Message)));
        // "data" is at $0810 (right after .org), so "second" = $0811.
        Assert.Equal(new byte[] { 0xAD, 0x11, 0x08 }, result.PrgBytes![^3..]);
    }

    [Fact]
    public void Assemble_LabelDirective_ReferencingAnotherLabelDirective_ChainsCorrectly()
    {
        var result = new Asm6502Assembler().Assemble(
            ".org $0810\n.label a = *\n.byte $00\n.label b = a+1\nLDA b");

        Assert.True(result.Success, string.Join("; ", result.Errors.Select(e => e.Message)));
        Assert.Equal(new byte[] { 0xAD, 0x11, 0x08 }, result.PrgBytes![^3..]);
    }

    [Fact]
    public void Assemble_LabelDirective_ForwardReferenceToLaterLabel_Fails()
    {
        // Order-dependent by design: a "*"/symbol-referencing constant can only see a label
        // already defined earlier in the file - unlike referencing that same label from a regular
        // instruction operand (always fine, resolved in pass 2 once every label is known), or a
        // plain-literal constant referencing another plain-literal constant (both fully resolved
        // up front in pass 0, regardless of order).
        var result = new Asm6502Assembler().Assemble(".label early = loop\nloop:\nNOP");

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.LineNumber == 1 && e.Message.Contains("Undefined"));
    }

    [Fact]
    public void Assemble_LabelDirective_CollidingWithEarlierLabel_Fails()
    {
        // Must be a "*"/symbol-referencing value to exercise this specific check - a plain
        // literal like ".label loop = $10" is resolved in pass 0, before any label address is
        // known, so that collision is instead caught (with a different message) from the label
        // declaration's own side once pass 1 reaches "loop:" - see the test below.
        var result = new Asm6502Assembler().Assemble("loop:\nNOP\n.label loop = *\nNOP");

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.Message.Contains("already defined as a label"));
    }

    [Fact]
    public void Assemble_PlainLiteralLabelDirective_CollidingWithLabelAnywhereInFile_Fails()
    {
        // Unlike the symbol-referencing case above, a plain-literal ".label"/constant is resolved
        // in pass 0 before pass 1 runs, so this collision is caught from the label's own
        // declaration line regardless of whether the constant appears before or after it in the
        // file - the same pre-existing behavior a bare "NAME = value" constant already has.
        var result = new Asm6502Assembler().Assemble("loop:\nNOP\n.label loop = $10\nNOP");

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.Message.Contains("already defined as a constant"));
    }

    // ── "*" (current program counter) ───────────────────────────────────────────────

    [Fact]
    public void Assemble_StarEqualsOrigin_SameAsDotOrg()
    {
        var result = new Asm6502Assembler().Assemble("* = $c000\nNOP");

        Assert.True(result.Success, string.Join("; ", result.Errors.Select(e => e.Message)));
        Assert.True(result.HasExplicitOrigin);
        Assert.Equal(0xC000, result.Origin);
        Assert.Equal(new byte[] { 0x00, 0xC0, 0xEA }, result.PrgBytes);
    }

    [Fact]
    public void Assemble_StarEqualsOrigin_CombinedWithDotOrgFailsAsDuplicate()
    {
        // "* =" sets the exact same OrgAddress field ".org" does, so Asm6502Assembler's existing
        // duplicate-origin check catches this combination for free, regardless of which spelling
        // is used where.
        var result = new Asm6502Assembler().Assemble(".org $c000\n* = $d000\nNOP");

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.Message.Contains("Duplicate '.org' directive"));
    }

    [Fact]
    public void Assemble_StarEqualsOrigin_AfterCodeFails()
    {
        var result = new Asm6502Assembler().Assemble("NOP\n* = $c000");

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.Message.Contains("'.org' must appear before any code"));
    }

    [Fact]
    public void Assemble_StarEqualsOrigin_NonNumericValueFails()
    {
        var result = new Asm6502Assembler().Assemble("* = somewhere\nNOP");

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.LineNumber == 1 && e.Message.Contains("must be a numeric literal"));
    }

    [Fact]
    public void Assemble_JmpStar_UsesTheJmpInstructionsOwnAddress()
    {
        // "JMP *" is a common self-loop idiom (e.g. a crash trap) - "*" must resolve to the
        // address of the JMP instruction itself, not wherever the assembler happens to be by the
        // time the operand is emitted, and not the file's origin if other code precedes it.
        var result = new Asm6502Assembler().Assemble(".org $c000\nNOP\nJMP *");

        Assert.True(result.Success, string.Join("; ", result.Errors.Select(e => e.Message)));
        // NOP is 1 byte, so JMP starts at $c001 - that's what "*" must resolve to.
        Assert.Equal(new byte[] { 0x4C, 0x01, 0xC0 }, result.PrgBytes![3..]);
    }

    [Fact]
    public void Assemble_WordDirectiveWithStar_ResolvesToItsOwnAddress()
    {
        var result = new Asm6502Assembler().Assemble(".org $c000\n.word *");

        Assert.True(result.Success, string.Join("; ", result.Errors.Select(e => e.Message)));
        Assert.Equal(new byte[] { 0x00, 0xC0 }, result.PrgBytes![2..]);
    }

    [Fact]
    public void Assemble_ConstantCurrentAddressMinusEarlierLabel_ComputesByteCount()
    {
        // The motivating real-world use case: "size = * - start" computes a data block's byte
        // count once its end address is known, without hand-counting the ".byte" list.
        var result = new Asm6502Assembler().Assemble(
            ".org $c000\nstart:\n.byte $01,$02,$03,$04,$05\nsize = * - start\nLDX #size");

        Assert.True(result.Success, string.Join("; ", result.Errors.Select(e => $"L{e.LineNumber}: {e.Message}")));
        Assert.Equal(5, result.Constants["size"]);
        Assert.Equal(new byte[] { 0xA2, 0x05 }, result.PrgBytes![^2..]); // LDX #$05
    }

    [Fact]
    public void Assemble_ConstantSymbolMinusEarlierSymbol_ComputesDifference()
    {
        // Generalizes beyond the "*" case: a constant's offset term can be any earlier symbol,
        // not just the current address.
        var result = new Asm6502Assembler().Assemble(
            ".org $c000\nstart:\n.byte $01,$02,$03\nend:\ndiff = end - start\nLDX #diff");

        Assert.True(result.Success, string.Join("; ", result.Errors.Select(e => $"L{e.LineNumber}: {e.Message}")));
        Assert.Equal(3, result.Constants["diff"]);
    }

    [Fact]
    public void Assemble_ConstantCurrentAddressMinusUndefinedSymbolFails()
    {
        var result = new Asm6502Assembler().Assemble(".org $c000\nsize = * - missing\nNOP");

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.LineNumber == 2 && e.Message.Contains("Undefined label \"missing\""));
    }

    // ── .byte directive ───────────────────────────────────────────────────────────

    [Fact]
    public void Assemble_ByteDirectiveNumericList()
    {
        Assert.Equal(new byte[] { 0x01, 0x02, 0x03 }, AssembleCode(".byte $01, $02, $03"));
    }

    [Fact]
    public void Assemble_ByteDirectiveStringLiteral()
    {
        // Each character becomes its plain character code - no PETSCII remapping.
        Assert.Equal(new byte[] { 0x41, 0x42, 0x00 }, AssembleCode(".byte \"AB\", $00"));
    }

    [Fact]
    public void Assemble_ByteDirectiveStringWithInternalCommaIsNotSplit()
    {
        byte[] expected = [.. Encoding.ASCII.GetBytes("HELLO, WORLD!"), 0x0D, 0x00];

        Assert.Equal(expected, AssembleCode(".byte \"HELLO, WORLD!\", $0d, $00"));
    }

    [Fact]
    public void Assemble_IndexedAddressingOverLabelledByteData()
    {
        // message: (address $0812, 0 bytes) -> .byte "AB",$00 (3 bytes) - LDA message,X must
        // resolve to $0812 even though it labels data, not code.
        byte[] code = AssembleCode("lda message,x\nrts\nmessage:\n.byte \"AB\", $00");

        Assert.Equal(new byte[] { 0xBD, 0x12, 0x08, 0x60, 0x41, 0x42, 0x00 }, code);
    }

    [Fact]
    public void Assemble_UnterminatedByteStringFails()
    {
        var result = new Asm6502Assembler().Assemble(".byte \"AB");

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.Message.Contains("Unterminated"));
    }

    [Fact]
    public void Assemble_InvalidByteValueFails()
    {
        var tooBig = new Asm6502Assembler().Assemble(".byte $100");
        var notANumber = new Asm6502Assembler().Assemble(".byte $XY");

        Assert.False(tooBig.Success);
        Assert.Contains(tooBig.Errors, e => e.Message.Contains("out of range"));
        Assert.False(notANumber.Success);
        Assert.Contains(notANumber.Errors, e => e.Message.Contains("Invalid .byte value"));
    }

    [Fact]
    public void Assemble_UserKernalChroutIndexedProgramAssembles()
    {
        // The user's real reported program: a KERNAL CHROUT constant, an indexed-addressing
        // print loop over a null-terminated .byte string, verified byte-for-byte end to end.
        string source = """
            ; Hello World using KERNAL chrout

            chrout = $ffd2

                    jsr dispmsg
                    rts

            dispmsg:
                    ldx #0

            loop:
                    lda message,x   ; load next character (indexed addressing)
                    beq done        ; null terminator = we're done
                    jsr chrout      ; print it
                    inx             ; advance index
                    bne loop        ; loop (bne safe here; string won't be 256 chars)

            done:
                    rts

            message:
                    .byte "HELLO, WORLD!", $0d, $00
            """;

        byte[] code = AssembleCode(source);

        byte[] expected =
        [
            0x20, 0x12, 0x08, // jsr dispmsg ($0812)
            0x60,             // rts
            0xA2, 0x00,       // ldx #0
            0xBD, 0x20, 0x08, // lda message,x ($0820)
            0xF0, 0x06,       // beq done (+6)
            0x20, 0xD2, 0xFF, // jsr chrout ($ffd2)
            0xE8,             // inx
            0xD0, 0xF5,       // bne loop (-11)
            0x60,             // rts
            .. Encoding.ASCII.GetBytes("HELLO, WORLD!"),
            0x0D, 0x00,
        ];

        Assert.Equal(expected, code);
    }

    // ── .encoding directive ─────────────────────────────────────────────────────────
    // KickAssembler-style syntax ported from real-world disassemblies (see astro.asm on GitHub -
    // MyDeveloperThoughts/astroPANICdissassembly), which uses ".encoding "petscii_mixed"" ahead
    // of its screen-text ".text" lines.

    [Fact]
    public void Assemble_NoEncodingDirective_ByteStringIsPlainAsciiAsBefore()
    {
        Assert.Equal(new byte[] { 0x53, 0x63, 0x6F, 0x72, 0x65 }, AssembleCode(".text \"Score\""));
    }

    [Fact]
    public void Assemble_EncodingPetsciiMixed_InvertsCaseIntoPetsciisShiftedRange()
    {
        // The user's real scenario: ".encoding "petscii_mixed"" then ".text "Score:"".
        byte[] code = AssembleCode(".encoding \"petscii_mixed\"\n.text \"Score:\"");

        Assert.Equal(new byte[] { 0xD3, 0x43, 0x4F, 0x52, 0x45, 0x3A }, code); // S,c,o,r,e,:
    }

    [Fact]
    public void Assemble_EncodingPetsciiUpper_FoldsToUppercaseRegardlessOfSourceCase()
    {
        byte[] code = AssembleCode(".encoding \"petscii_upper\"\n.text \"Score\"");

        Assert.Equal(new byte[] { 0x53, 0x43, 0x4F, 0x52, 0x45 }, code);
    }

    [Fact]
    public void Assemble_EncodingScreencodeMixed_ConvertsThroughToScreenCodes()
    {
        byte[] code = AssembleCode(".encoding \"screencode_mixed\"\n.text \"Aa\"");

        Assert.Equal(new byte[] { 0x41, 0x01 }, code);
    }

    [Fact]
    public void Assemble_EncodingAppliesOnlyFromItsPointOnward()
    {
        // The first .text (before ".encoding") stays plain ASCII; only the second one, after
        // ".encoding", gets remapped.
        byte[] code = AssembleCode(".text \"A\"\n.encoding \"petscii_mixed\"\n.text \"A\"");

        Assert.Equal(new byte[] { 0x41, 0xC1 }, code);
    }

    [Fact]
    public void Assemble_EncodingBackToAscii_RestoresPlainCharacterCodes()
    {
        byte[] code = AssembleCode(".encoding \"petscii_mixed\"\n.text \"A\"\n.encoding \"ascii\"\n.text \"A\"");

        Assert.Equal(new byte[] { 0xC1, 0x41 }, code);
    }

    [Fact]
    public void Assemble_EncodingDoesNotAffectNumericByteValues()
    {
        byte[] code = AssembleCode(".encoding \"petscii_mixed\"\n.byte $00, \"a\", $00");

        Assert.Equal(new byte[] { 0x00, 0x41, 0x00 }, code);
    }

    [Fact]
    public void Assemble_UnknownEncodingModeFails()
    {
        var result = new Asm6502Assembler().Assemble(".encoding \"bogus_mode\"\nNOP");

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.Message.Contains("Unknown '.encoding' mode"));
    }

    [Fact]
    public void Assemble_UnquotedEncodingValueFails()
    {
        var result = new Asm6502Assembler().Assemble(".encoding petscii_mixed\nNOP");

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.Message.Contains("must be a quoted string"));
    }

    [Fact]
    public void Assemble_AstroPanicStyleSnippet_CombinesLabelOffsetsShiftMnemonicsAndEncoding()
    {
        // A representative excerpt in the shape of the user's real Merlin/KickAssembler port
        // (astro.asm on GitHub - MyDeveloperThoughts/astroPANICdissassembly): a ".label"
        // current-address table, an implicit-accumulator shift, and ".encoding"-driven text,
        // all assembling together without errors.
        string source = """
            .org $c000

                    lda #$00
                    asl
                    rol
                    lsr

                    jmp start

            start:
            .label data      = *
            .label datplyrx8 = data
            .label datsaucy  = data+15

                    .byte $00,$01,$02,$03,$04,$05,$06,$07,$08,$09,$0a,$0b,$0c,$0d,$0e

                    lda datplyrx8
                    ldy datsaucy,x

                    .encoding "petscii_mixed"
            shstxt: .text "Score:"
            """;

        var result = new Asm6502Assembler().Assemble(source);

        Assert.True(result.Success, string.Join("; ", result.Errors.Select(e => $"L{e.LineNumber}: {e.Message}")));

        // start: (a real label) sits after "lda #$00" (2 bytes) + "asl"/"rol"/"lsr" (1 byte each,
        // implicit accumulator) + "jmp start" (3 bytes) = $c000 + 8 = $c008. "data" (a ".label",
        // i.e. a constant) is declared right there via "*", so it matches; "datsaucy" is 15 past it.
        Assert.Equal(0xC008, result.Labels["start"]);
        Assert.Equal(0xC008, result.Constants["data"]);
        Assert.Equal(0xC008, result.Constants["datplyrx8"]);
        Assert.Equal(0xC017, result.Constants["datsaucy"]); // data ($c008) + 15
    }

    // ── Low/high byte immediates and symbol offsets ──────────────────────────────

    [Fact]
    public void Assemble_ImmediateLowAndHighByteOfLabel()
    {
        // TARGET resolves to $0812 (after the two 2-byte immediate loads before it).
        byte[] code = AssembleCode("lda #<TARGET\nlda #>TARGET\nTARGET:\nrts");

        Assert.Equal(new byte[] { 0xA9, 0x12, 0xA9, 0x08, 0x60 }, code);
    }

    [Fact]
    public void Assemble_ImmediateLowAndHighByteOfConstant()
    {
        byte[] code = AssembleCode("FOO = $1234\nlda #<FOO\nlda #>FOO");

        Assert.Equal(new byte[] { 0xA9, 0x34, 0xA9, 0x12 }, code);
    }

    [Fact]
    public void Assemble_ConstantPlusOffsetAssemblesZeroPage()
    {
        // msgptr+1 = $fc, still zero-page - a known constant's offset value is available
        // immediately, unlike a label's.
        byte[] code = AssembleCode("msgptr = $fb\nsta msgptr+1");

        Assert.Equal(new byte[] { 0x85, 0xFC }, code);
    }

    [Fact]
    public void Assemble_LabelPlusOffsetStillAssemblesAbsolute()
    {
        // LABEL resolves to $0812; LABEL+1 = $0813, but a label reference (deferred, unlike a
        // constant) always assembles absolute regardless of the offset - same rule as a bare
        // label reference.
        byte[] code = AssembleCode("sta LABEL+1\nrts\nLABEL:\nrts");

        Assert.Equal(new byte[] { 0x8D, 0x13, 0x08, 0x60, 0x60 }, code);
    }

    [Fact]
    public void Assemble_UserZeroPagePointerProgramAssembles()
    {
        // The user's real reported program: VIC-20-style color pokes, a zero-page pointer
        // (msgptr/msgptr+1) built from #<label/#>label, and two messages printed through it via
        // indirect-indexed addressing - verified byte-for-byte end to end.
        string source = """
            ; Hello World using KERNAL chrout
            chrout  = $ffd2
            msgptr  = $fb          ; zero page pointer (uses $fb and $fc)

                    ; Set VIC-20 style colors
                    lda #3
                    sta $d020
                    lda #1
                    sta $d021
                    lda #6
                    sta $0286

                    ; Print message 1
                    lda #<message1  ; low byte of address
                    sta msgptr
                    lda #>message1  ; high byte of address
                    sta msgptr+1
                    jsr printmsg

                    ; Print message 2
                    lda #<message2
                    sta msgptr
                    lda #>message2
                    sta msgptr+1
                    jsr printmsg

                    rts

            ; printmsg: prints null-terminated string pointed to by msgptr/msgptr+1
            printmsg:
                    ldy #0

            loop:
                    lda (msgptr),y  ; load byte from [msgptr + Y]
                    beq done        ; null terminator = done
                    jsr chrout
                    iny
                    bne loop        ; safe for strings < 256 chars
            done:
                    rts

            message1:
                    .byte $93, "HELLO, WORLD!", $0d, $0d, $00

            message2:
                    .byte "READYCODE ASSEMBLY SUPPORT COMING SOON!", $0d, $00
            """;

        byte[] code = AssembleCode(source);

        byte[] expected =
        [
            0xA9, 0x03,       // lda #3
            0x8D, 0x20, 0xD0, // sta $d020
            0xA9, 0x01,       // lda #1
            0x8D, 0x21, 0xD0, // sta $d021
            0xA9, 0x06,       // lda #6
            0x8D, 0x86, 0x02, // sta $0286

            0xA9, 0x41,       // lda #<message1 ($0841)
            0x85, 0xFB,       // sta msgptr
            0xA9, 0x08,       // lda #>message1
            0x85, 0xFC,       // sta msgptr+1
            0x20, 0x34, 0x08, // jsr printmsg ($0834)

            0xA9, 0x52,       // lda #<message2 ($0852)
            0x85, 0xFB,       // sta msgptr
            0xA9, 0x08,       // lda #>message2
            0x85, 0xFC,       // sta msgptr+1
            0x20, 0x34, 0x08, // jsr printmsg

            0x60,             // rts

            0xA0, 0x00,       // ldy #0 (printmsg:)

            0xB1, 0xFB,       // lda (msgptr),y (loop:)
            0xF0, 0x06,       // beq done (+6)
            0x20, 0xD2, 0xFF, // jsr chrout
            0xC8,             // iny
            0xD0, 0xF6,       // bne loop (-10)

            0x60,             // rts (done:)

            0x93,             // message1:
            .. Encoding.ASCII.GetBytes("HELLO, WORLD!"),
            0x0D, 0x0D, 0x00,

            .. Encoding.ASCII.GetBytes("READYCODE ASSEMBLY SUPPORT COMING SOON!"),
            0x0D, 0x00,
        ];

        Assert.Equal(expected, code);
    }

    // ── .text directive ───────────────────────────────────────────────────────────

    [Fact]
    public void Assemble_TextDirectiveMatchesByteDirectiveGrammar()
    {
        // ".text" is a pure alias of ".byte" - same grammar, same output.
        Assert.Equal(AssembleCode(".byte \"HI\""), AssembleCode(".text \"HI\""));
    }

    [Fact]
    public void Assemble_TextDirectiveMixedStringAndNumeric()
    {
        Assert.Equal(new byte[] { 0x48, 0x49, 0x00 }, AssembleCode(".text \"HI\", 0"));
    }

    // ── .org directive ────────────────────────────────────────────────────────────

    [Fact]
    public void Assemble_NoOrgDirectiveDefaultsToFixedOriginWithStub()
    {
        // Regression guard: a program with no ".org" must produce byte-identical output to
        // before ".org" support existed - the 15-byte BASIC stub followed by code at $080E.
        var result = new Asm6502Assembler().Assemble("LDA #$01");

        Assert.True(result.Success);
        Assert.Equal(0x080E, result.Origin);
        Assert.Equal(17, result.PrgBytes!.Length);
        Assert.Equal(new byte[] { 0xA9, 0x01 }, result.PrgBytes[15..]);
    }

    [Fact]
    public void Assemble_OrgDirectiveSetsOriginAndOmitsStub()
    {
        var result = new Asm6502Assembler().Assemble(".org $2000\nLDA #$01");

        Assert.True(result.Success);
        Assert.Equal(0x2000, result.Origin);
        Assert.Equal(new byte[] { 0x00, 0x20, 0xA9, 0x01 }, result.PrgBytes);
    }

    [Fact]
    public void Assemble_OrgDirectiveRetargetsLabelAddresses()
    {
        var result = new Asm6502Assembler().Assemble(".org $2000\nSTART:\nLDA #$01\nJMP START");

        Assert.True(result.Success);
        Assert.Equal(new byte[] { 0x00, 0x20, 0xA9, 0x01, 0x4C, 0x00, 0x20 }, result.PrgBytes);
    }

    [Fact]
    public void Assemble_OrgDirectiveAfterCodeFails()
    {
        var result = new Asm6502Assembler().Assemble("NOP\n.org $2000");

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.Message.Contains("must appear before any code"));
    }

    [Fact]
    public void Assemble_DuplicateOrgDirectiveFails()
    {
        var result = new Asm6502Assembler().Assemble(".org $2000\n.org $3000\nNOP");

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.Message.Contains("Duplicate '.org'"));
    }

    [Fact]
    public void Assemble_OrgDirectiveWithSymbolValueFails()
    {
        var result = new Asm6502Assembler().Assemble(".org LABEL\nLABEL: NOP");

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.Message.Contains("numeric literal"));
    }

    // ── .word directive ───────────────────────────────────────────────────────────

    [Fact]
    public void Assemble_WordDirectiveNumericLiteral()
    {
        Assert.Equal(new byte[] { 0x34, 0x12 }, AssembleCode(".word $1234"));
    }

    [Fact]
    public void Assemble_WordDirectiveJumpTableOfForwardLabels()
    {
        // TABLE: (origin) -> .word ENTRY1, ENTRY2 (4 bytes) -> ENTRY1: NOP ($0812) -> ENTRY2: NOP ($0813).
        byte[] code = AssembleCode("TABLE:\n.word ENTRY1, ENTRY2\nENTRY1: NOP\nENTRY2: NOP");

        Assert.Equal(new byte[] { 0x12, 0x08, 0x13, 0x08, 0xEA, 0xEA }, code);
    }

    [Fact]
    public void Assemble_WordDirectiveLabelPlusOffset()
    {
        byte[] code = AssembleCode(".word LABEL+1\nLABEL:\nNOP");

        Assert.Equal(new byte[] { 0x11, 0x08, 0xEA }, code);
    }

    [Fact]
    public void Assemble_WordDirectiveUndefinedLabelFails()
    {
        var result = new Asm6502Assembler().Assemble(".word MISSING");

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.Message.Contains("MISSING"));
    }

    [Fact]
    public void Assemble_WordDirectiveRequiresAtLeastOneValue()
    {
        var result = new Asm6502Assembler().Assemble(".word");

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.Message.Contains(".word requires at least one value"));
    }

    [Fact]
    public void Assemble_WordDirectiveInvalidValueFails()
    {
        var result = new Asm6502Assembler().Assemble(".word $ZZ");

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.Message.Contains("Invalid .word value"));
    }

    // ── Regression guard ──────────────────────────────────────────────────────────
    // OpcodeTable and AsmTokens are independent tables (encoding vs. reference metadata) that
    // must still describe the exact same 56 mnemonics - this catches either one drifting.

    [Fact]
    public void OpcodeTable_MnemonicSetMatchesAsmTokens()
    {
        var opcodeMnemonics = OpcodeTable.Modes.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var tokenMnemonics = AsmTokens.Mnemonics.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);

        Assert.Equal(tokenMnemonics, opcodeMnemonics);
    }

    // A bare "#" with nothing after it (the normal, momentary state of typing "LDA #5" one
    // keystroke at a time, since diagnostics/symbol-indexing re-parse on every keystroke) used to
    // throw ArgumentOutOfRangeException out of AsmLineParser.TrySplitOffset instead of reporting a
    // malformed-operand error - crashing the app on ordinary mid-typing input.
    [Theory]
    [InlineData("LDA #")]
    [InlineData("LDA #<")]
    [InlineData("LDA #>")]
    public void Assemble_EmptyImmediateOperand_ReportsErrorRatherThanThrowing(string line)
    {
        var result = new Asm6502Assembler().Assemble(".org $C000\n" + line);

        Assert.False(result.Success);
        Assert.Single(result.Errors);
    }

    // ── Standalone output mode ────────────────────────────────────────────────────

    [Fact]
    public void Assemble_StandaloneOutput_NoOrg_UsesDefaultOriginNoStub()
    {
        var result = new Asm6502Assembler().Assemble("NOP", standaloneOutput: true, defaultOriginAddress: 0xC000);

        Assert.True(result.Success);
        Assert.Equal(0xC000, result.Origin);
        Assert.Equal(new byte[] { 0x00, 0xC0, 0xEA }, result.PrgBytes); // header + NOP, no BASIC stub
    }

    [Fact]
    public void Assemble_StandaloneOutput_ExplicitOrg_OverridesDefaultOrigin()
    {
        var result = new Asm6502Assembler().Assemble(".org $D000\nNOP", standaloneOutput: true, defaultOriginAddress: 0xC000);

        Assert.True(result.Success);
        Assert.Equal(0xD000, result.Origin);
        Assert.Equal(new byte[] { 0x00, 0xD0, 0xEA }, result.PrgBytes);
    }

    [Fact]
    public void Assemble_NonStandaloneOutput_NoOrg_StillUsesBasicStub()
    {
        var result = new Asm6502Assembler().Assemble("NOP", standaloneOutput: false, defaultOriginAddress: 0xC000);

        Assert.True(result.Success);
        Assert.Equal(0x080E, result.Origin);
        Assert.Equal(15, result.PrgBytes!.Length - 1); // 15-byte stub + 1-byte NOP
    }

    // ── HasExplicitOrigin ──────────────────────────────────────────────────────────

    [Fact]
    public void Assemble_ExplicitOrg_HasExplicitOriginIsTrue()
    {
        var result = new Asm6502Assembler().Assemble(".org $C000\nNOP");

        Assert.True(result.HasExplicitOrigin);
    }

    [Fact]
    public void Assemble_NoOrg_HasExplicitOriginIsFalse()
    {
        var result = new Asm6502Assembler().Assemble("NOP");
        Assert.False(result.HasExplicitOrigin);

        var standaloneResult = new Asm6502Assembler().Assemble("NOP", standaloneOutput: true, defaultOriginAddress: 0xC000);
        Assert.False(standaloneResult.HasExplicitOrigin);
    }

    [Fact]
    public void Assemble_ExplicitOrg_ButOtherErrors_HasExplicitOriginStillTrue()
    {
        var result = new Asm6502Assembler().Assemble(".org $C000\n    BOGUS");

        Assert.False(result.Success);
        Assert.True(result.HasExplicitOrigin);
    }

    // ── Listing entries ───────────────────────────────────────────────────────────

    [Fact]
    public void Assemble_ListingEntries_OneEntryPerCodeLine_WithCorrectAddresses()
    {
        var result = new Asm6502Assembler().Assemble(".org $0810\nNOP\nLDA #$00", standaloneOutput: false);

        Assert.True(result.Success);
        Assert.Equal(2, result.ListingEntries.Count);
        Assert.Equal(2, result.ListingEntries[0].LineNumber);
        Assert.Equal(0x0810, result.ListingEntries[0].Address);
        Assert.Equal(new byte[] { 0xEA }, result.ListingEntries[0].Bytes);
        Assert.Equal(3, result.ListingEntries[1].LineNumber);
        Assert.Equal(0x0811, result.ListingEntries[1].Address);
        Assert.Equal(new byte[] { 0xA9, 0x00 }, result.ListingEntries[1].Bytes);
    }

    [Fact]
    public void Assemble_ListingEntries_SkipsLabelAndCommentLines()
    {
        var result = new Asm6502Assembler().Assemble(".org $0810\nloop:\n; a comment\nNOP", standaloneOutput: false);

        Assert.True(result.Success);
        Assert.Single(result.ListingEntries);
        Assert.Equal(4, result.ListingEntries[0].LineNumber);
    }

    [Fact]
    public void Assemble_ListingEntries_ByteDirective_RecordsAllBytesOnOneLine()
    {
        var result = new Asm6502Assembler().Assemble(".org $0810\n.byte $01,$02,$03", standaloneOutput: false);

        Assert.True(result.Success);
        Assert.Single(result.ListingEntries);
        Assert.Equal(new byte[] { 0x01, 0x02, 0x03 }, result.ListingEntries[0].Bytes);
    }

    // ── ParsedLines ────────────────────────────────────────────────────────────────

    [Fact]
    public void Assemble_ParsedLines_OneEntryPerSourceLine_OnSuccess()
    {
        var result = new Asm6502Assembler().Assemble("start:\nNOP\nJMP start");

        Assert.True(result.Success);
        Assert.Equal(3, result.ParsedLines.Count);
        Assert.Equal("start", result.ParsedLines[0].Label);
        Assert.Equal("NOP", result.ParsedLines[1].Mnemonic);
        Assert.Equal("JMP", result.ParsedLines[2].Mnemonic);
    }

    [Fact]
    public void Assemble_ParsedLines_StillPopulatedWhenAssemblyFails()
    {
        // A caller that also needs to index the source (see AsmSymbolIndex) shouldn't lose access
        // to it just because the file currently has an error - same reasoning as Labels/Constants.
        var result = new Asm6502Assembler().Assemble("start:\n    BOGUS\nJMP start");

        Assert.False(result.Success);
        Assert.Equal(3, result.ParsedLines.Count);
        Assert.Equal("start", result.ParsedLines[0].Label);
        Assert.Equal("JMP", result.ParsedLines[2].Mnemonic);
    }

    // ── Address size overrides (64tass @w/@b/@l, ca65 a:/z:) ──────────────────────

    [Theory]
    [InlineData("sta @w $FB",   new byte[] { 0x8D, 0xFB, 0x00 })]
    [InlineData("sta $FB",      new byte[] { 0x85, 0xFB })]
    [InlineData("stx @w $FC",   new byte[] { 0x8E, 0xFC, 0x00 })]
    [InlineData("sta a:$FB",    new byte[] { 0x8D, 0xFB, 0x00 })]
    [InlineData("lda @b $10",   new byte[] { 0xA5, 0x10 })]
    [InlineData("lda z:$10",    new byte[] { 0xA5, 0x10 })]
    [InlineData("lda @w $10,x", new byte[] { 0xBD, 0x10, 0x00 })]
    [InlineData("ldx @b $10,y", new byte[] { 0xB6, 0x10 })]
    [InlineData("STA @W $FB",   new byte[] { 0x8D, 0xFB, 0x00 })]
    [InlineData("STA A:$FB",    new byte[] { 0x8D, 0xFB, 0x00 })]
    [InlineData("sta @w$FB",    new byte[] { 0x8D, 0xFB, 0x00 })]
    [InlineData("lda a:$10,y",  new byte[] { 0xB9, 0x10, 0x00 })]
    [InlineData("lda @b $00F0", new byte[] { 0xA5, 0xF0 })]
    public void Assemble_AddressSizeOverride_ForcesTheOperandSize(string source, byte[] expected)
    {
        Assert.Equal(expected, AssembleCode(source));
    }

    [Fact]
    public void Assemble_AbsoluteOverride_OnAConstantThatFitsZeroPage()
    {
        Assert.Equal(new byte[] { 0x8D, 0xFB, 0x00 }, AssembleCode("MSGPTR = $FB\nsta @w MSGPTR"));
    }

    [Fact]
    public void Assemble_ZeroPageOverride_OnALabel_UsesItsAddressInPass2()
    {
        var result = new Asm6502Assembler().Assemble(".org $0010\nlda @b data\nrts\ndata: .byte 1");

        Assert.True(result.Success, string.Join("; ", result.Errors.Select(e => e.Message)));
        Assert.Equal(new byte[] { 0x10, 0x00, 0xA5, 0x13, 0x60, 0x01 }, result.PrgBytes);
    }

    [Theory]
    [InlineData("lda @b $1234", "doesn't fit zero page")]
    [InlineData("jmp @b $10",   "JMP has no zero page form")]
    [InlineData("jsr z:$10",    "JSR has no zero page form")]
    [InlineData("lda @b $10,y", "LDA has no zero page,Y form")]
    [InlineData("lda #@w 5",    "immediate")]
    [InlineData("lda @w #5",    "immediate")]
    [InlineData("lda @l $10",   "24-bit addressing is not supported on the 6502")]
    [InlineData("asl @w a",     "accumulator")]
    [InlineData("asl @w",       "must be followed by an address")]
    [InlineData("jmp @w ($1234)", "indirect")]
    [InlineData("lda @b ($10),y", "indirect")]
    [InlineData("loop: bne @w loop", "branch")]
    public void Assemble_AddressSizeOverride_ReportsMisuse(string source, string expectedMessage)
    {
        var result = new Asm6502Assembler().Assemble(source);

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.LineNumber == 1 && e.Message.Contains(expectedMessage, StringComparison.Ordinal));
    }

    [Fact]
    public void Assemble_ZeroPageOverride_OnALabelAbove255_ReportsTheValueInPass2()
    {
        var result = new Asm6502Assembler().Assemble("lda @b data\nrts\ndata: .byte 1");

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.LineNumber == 1 && e.Message.Contains("does not fit an 8-bit operand"));
    }

    // The override fixes the instruction's size in pass 1, so a label after it gets the address
    // the bytes actually land at - which pass 2 then uses for every reference to it.
    [Fact]
    public void Assemble_AddressSizeOverride_LabelsAfterItKeepTheSameAddressInBothPasses()
    {
        var result = new Asm6502Assembler().Assemble("sta @w $FB\nnext: nop\njmp next");

        Assert.True(result.Success, string.Join("; ", result.Errors.Select(e => e.Message)));
        Assert.Equal(0x080E + 3, result.Labels["next"]);
        byte[] code = result.PrgBytes![15..];
        Assert.Equal(new byte[] { 0x8D, 0xFB, 0x00, 0xEA, 0x4C, 0x11, 0x08 }, code);
        Assert.Equal(0xEA, code[result.Labels["next"] - 0x080E]);
    }

    // ── Labels on data lines (.byte / .word) ────────────────────────────────────

    [Fact]
    public void Assemble_LabelOnByteLine_IsTheDataAddress_NotItsValue()
    {
        var result = AssembleAt0360("WIDTH: .byte 40\ncpy WIDTH");

        Assert.Equal(0x0360, result.Labels["WIDTH"]);
        Assert.Equal(new byte[] { 0x28, 0xCC, 0x60, 0x03 }, CodeOf(result));
    }

    [Fact]
    public void Assemble_LabelOnWordLine_IsTheDataAddress_AndTheWordIsLowByteFirst()
    {
        var result = AssembleAt0360("OLDIRQ:  .word $EA31\njmp (OLDIRQ)");

        Assert.Equal(0x0360, result.Labels["OLDIRQ"]);
        Assert.Equal(new byte[] { 0x31, 0xEA, 0x6C, 0x60, 0x03 }, CodeOf(result));
    }

    [Fact]
    public void Assemble_ByteList_EmitsEachValue_AndAdvancesByItsCount()
    {
        var result = AssembleAt0360(".byte 1,2,3\nNEXT: nop");

        Assert.Equal(0x0363, result.Labels["NEXT"]);
        Assert.Equal(new byte[] { 0x01, 0x02, 0x03, 0xEA }, CodeOf(result));
    }

    [Fact]
    public void Assemble_WordList_EmitsEachValueLowByteFirst_AndAdvancesByTwoEach()
    {
        var result = AssembleAt0360(".word $1234,$5678\nNEXT: nop");

        Assert.Equal(0x0364, result.Labels["NEXT"]);
        Assert.Equal(new byte[] { 0x34, 0x12, 0x78, 0x56, 0xEA }, CodeOf(result));
    }

    [Fact]
    public void Assemble_LabelsOnConsecutiveDataLines_EachGetTheirOwnAddress()
    {
        var result = AssembleAt0360("WIDTH: .byte 40\nOLDIRQ: .word $EA31\nCOLORS: .byte 1, 2\nEND: rts");

        Assert.Equal(0x0360, result.Labels["WIDTH"]);
        Assert.Equal(0x0361, result.Labels["OLDIRQ"]);
        Assert.Equal(0x0363, result.Labels["COLORS"]);
        Assert.Equal(0x0365, result.Labels["END"]);
    }

    [Theory]
    [InlineData(".byte 256", ".byte value 256 is out of range (0-255)")]
    [InlineData(".byte 1, $100", ".byte value $100 is out of range (0-255)")]
    [InlineData(".word 65536", ".word value 65536 is out of range (0-65535)")]
    [InlineData(".word $1234, $10000", ".word value $10000 is out of range (0-65535)")]
    public void Assemble_DataValueOutOfRange_ReportsTheLineAndValue(string data, string expectedMessage)
    {
        var result = new Asm6502Assembler().Assemble("* = $0360\nnop\n" + data);

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.LineNumber == 3 && e.Message == expectedMessage + ".");
    }

    // Out-of-range literals are caught while parsing, so they're reported alongside other
    // errors instead of only once everything else assembles.
    [Fact]
    public void Assemble_WordValueOutOfRange_IsReportedEvenWhenAnotherLineHasAnError()
    {
        var result = new Asm6502Assembler().Assemble("* = $0360\n    foo\n.word 65536");

        Assert.Contains(result.Errors, e => e.LineNumber == 2);
        Assert.Contains(result.Errors, e => e.LineNumber == 3 && e.Message.Contains("65536"));
    }

    // ── Expressions in .byte / .word (MSGPTR = $FB, * = $C000) ───────────────────

    [Theory]
    [InlineData(".byte MSGPTR", new byte[] { 0xFB })]
    [InlineData(".byte $8D,MSGPTR+1,$00", new byte[] { 0x8D, 0xFC, 0x00 })]
    [InlineData(".byte MSGPTR-$FB", new byte[] { 0x00 })]
    [InlineData("START: .word START", new byte[] { 0x00, 0xC0 })]
    [InlineData(".word MSGPTR, MSGPTR+$100", new byte[] { 0xFB, 0x00, 0xFB, 0x01 })]
    [InlineData(".byte <$C034,>$C034", new byte[] { 0x34, 0xC0 })]
    [InlineData("IRQ: .byte <IRQ,>IRQ", new byte[] { 0x00, 0xC0 })]
    public void Assemble_DataExpressions_UseTheOperandEvaluator(string data, byte[] expected)
    {
        Assert.Equal(expected, CodeOf(AssembleWithMsgptrAtC000(data)));
    }

    // The "+N"/"-N" offset accepts every number format, in instruction operands as in data.
    [Theory]
    [InlineData("lda MSGPTR+$01", new byte[] { 0xA5, 0xFC })]
    [InlineData("lda MSGPTR+$10", new byte[] { 0xAD, 0x0B, 0x01 })]
    [InlineData("lda MSGPTR-%11", new byte[] { 0xA5, 0xF8 })]
    [InlineData("lda #MSGPTR-$F0", new byte[] { 0xA9, 0x0B })]
    public void Assemble_OperandOffset_AcceptsHexAndBinary(string source, byte[] expected)
    {
        Assert.Equal(expected, CodeOf(AssembleWithMsgptrAtC000(source)));
    }

    [Fact]
    public void Assemble_WordForwardReference_IsTheLaterLabelsAddress()
    {
        var result = AssembleWithMsgptrAtC000(".word LATER\nnop\nLATER: rts");

        Assert.Equal(0xC003, result.Labels["LATER"]);
        Assert.Equal(new byte[] { 0x03, 0xC0, 0xEA, 0x60 }, CodeOf(result));
    }

    [Theory]
    // Multiplication isn't part of the operand syntax, so it's rejected as invalid (rather than
    // assembled and found to be out of range).
    [InlineData(".byte MSGPTR*2", "Invalid .byte value \"MSGPTR*2\"")]
    [InlineData(".byte UNDEFINED", "Undefined label \"UNDEFINED\"")]
    [InlineData(".word UNDEFINED+1", "Undefined label \"UNDEFINED\"")]
    [InlineData(".byte MSGPTR+5", ".byte value MSGPTR+5 is 256 ($100), which doesn't fit a byte")]
    [InlineData("TOP = $FFFF\n.word TOP+1", ".word value TOP+1 is 65536 ($10000), which doesn't fit 16 bits")]
    public void Assemble_DataExpressions_ReportTheLineAndExpression(string data, string expectedMessage)
    {
        var result = new Asm6502Assembler().Assemble("* = $C000\nMSGPTR = $FB\n" + data);
        int dataLine = 3 + data.Count(c => c == '\n');

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.LineNumber == dataLine && e.Message.Contains(expectedMessage, StringComparison.Ordinal));
    }

    // ── Labels without a colon (64tass / ACME / DASM) ─────────────────────────────

    [Fact]
    public void Assemble_LabelWithOrWithoutColon_DefinesTheSameLabel_AndTheSameBytes()
    {
        var bare = AssembleAt0360("LOOP lda #1\n    jmp LOOP");
        var colon = AssembleAt0360("LOOP: lda #1\n    jmp LOOP");

        Assert.Equal(0x0360, bare.Labels["LOOP"]);
        Assert.Equal(0x0360, colon.Labels["LOOP"]);
        Assert.Equal(new byte[] { 0xA9, 0x01, 0x4C, 0x60, 0x03 }, CodeOf(bare));
        Assert.Equal(CodeOf(colon), CodeOf(bare));
    }

    [Theory]
    [InlineData("RTS")]
    [InlineData("rts")]
    public void Assemble_MnemonicInColumn1_IsAnInstruction_NotALabel(string source)
    {
        var result = AssembleAt0360(source);

        Assert.Equal(new byte[] { 0x60 }, CodeOf(result));
        Assert.Empty(result.Labels);
    }

    [Theory]
    [InlineData("SCREEN = $0400")]
    [InlineData("SCREEN=$0400")]
    public void Assemble_AssignmentInColumn1_IsAConstant_AndEmitsNothing(string source)
    {
        var result = AssembleAt0360(source);

        Assert.Equal(0x0400, result.Constants["SCREEN"]);
        Assert.Empty(result.Labels);
        Assert.Empty(CodeOf(result));
    }

    [Fact]
    public void Assemble_LabelAloneInColumn1_IsTheCurrentAddress()
    {
        var result = AssembleAt0360("nop\nDONE\n    jmp DONE");

        Assert.Equal(0x0361, result.Labels["DONE"]);
        Assert.Equal(new byte[] { 0xEA, 0x4C, 0x61, 0x03 }, CodeOf(result));
    }

    [Fact]
    public void Assemble_LabelWithoutColon_CanPrecedeADataDirective()
    {
        var result = AssembleAt0360("    lda WIDTH\nWIDTH .byte 40");

        Assert.Equal(0x0363, result.Labels["WIDTH"]);
        Assert.Equal(new byte[] { 0xAD, 0x63, 0x03, 0x28 }, CodeOf(result));
    }

    // Only column 1 makes a colon-less label; an indented word is an instruction (here, an
    // unknown one). A label with a colon may still be indented, as before.
    [Fact]
    public void Assemble_IndentedWordWithoutColon_IsNotALabel_ButAnIndentedColonLabelIs()
    {
        var indented = new Asm6502Assembler().Assemble("    FOO");
        var indentedColon = AssembleAt0360("    BAR: nop\n    jmp BAR");

        Assert.Contains(indented.Errors, e => e.Message.Contains("Unknown mnemonic \"FOO\""));
        Assert.Equal(0x0360, indentedColon.Labels["BAR"]);
    }

    [Theory]
    [InlineData("A lda #1")]
    [InlineData("X: nop")]
    [InlineData("y")]
    [InlineData("    a: nop")]
    public void Assemble_RegisterNameAsLabel_IsAnError(string source)
    {
        var result = new Asm6502Assembler().Assemble(source);

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.LineNumber == 1 && e.Message.Contains("register names"));
    }

    [Fact]
    public void Assemble_UnusedLabelWithoutColon_IsAWarning_NotAnError()
    {
        var result = AssembleAt0360("    lda #1\nRST");

        Assert.Empty(result.Errors);
        var warning = Assert.Single(result.Warnings);
        Assert.Equal(3, warning.LineNumber);
        Assert.Contains("\"RST\" is never used", warning.Message);
        Assert.Contains("meant to be an instruction", warning.Message);
    }

    [Theory]
    [InlineData("START: nop")]                       // colon labels are often unused on purpose
    [InlineData("LOOP nop\n    jmp LOOP")]           // used by an instruction
    [InlineData("TABLE .byte 1\n    .word TABLE")]   // used by data
    [InlineData("MSG .byte 1\n    .byte <MSG")]      // used by a .byte symbol
    public void Assemble_UsedOrColonLabels_GetNoWarning(string source)
    {
        var result = AssembleAt0360(source);

        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void Assemble_UnusedLabelWithoutColon_IsWarnedEvenWhenTheProgramHasErrors()
    {
        var result = new Asm6502Assembler().Assemble("RST\n    lda #$100");

        Assert.False(result.Success);
        Assert.Contains(result.Warnings, w => w.LineNumber == 1);
    }

    [Theory]
    [InlineData("LOOP lda #1", true, 0, 4, false)]
    [InlineData("LOOP: lda #1", true, 0, 4, true)]
    [InlineData("   LOOP: lda #1", true, 3, 4, true)]
    [InlineData("DONE", true, 0, 4, false)]
    [InlineData("DONE   ", true, 0, 4, false)]
    [InlineData("RTS", false, 0, 0, false)]
    [InlineData("SCREEN = $0400", false, 0, 0, false)]
    [InlineData("SCREEN=$0400", false, 0, 0, false)]
    [InlineData("    lda #1", false, 0, 0, false)]
    [InlineData(".byte 1", false, 0, 0, false)]
    [InlineData("* = $c000", false, 0, 0, false)]
    [InlineData("    sta a:$FB", false, 0, 0, false)]
    public void TryMatchLabel_FollowsTheAssemblersRules(string code, bool isLabel, int start, int length, bool hasColon)
    {
        Assert.Equal(isLabel, AsmLineParser.TryMatchLabel(code, out int actualStart, out int actualLength, out bool actualHasColon));
        if (!isLabel) return;
        Assert.Equal((start, length, hasColon), (actualStart, actualLength, actualHasColon));
    }

    // ── Symbols in .byte ───────────────────────────────────────────────────────

    // The pattern from a real program: forcing absolute instructions by writing their bytes,
    // with the operand's low byte taken from a constant.
    [Fact]
    public void Assemble_ByteData_AcceptsConstants_WithAnOffset()
    {
        var result = AssembleAt0360(
            "MSGPTR = $FB\nINSTALL: .byte $8D,MSGPTR,$00   ; sta $00FB\n         .byte $8E,MSGPTR+1,$00 ; stx $00FC");

        Assert.Equal(0x0360, result.Labels["INSTALL"]);
        Assert.Equal(new byte[] { 0x8D, 0xFB, 0x00, 0x8E, 0xFC, 0x00 }, CodeOf(result));
    }

    [Fact]
    public void Assemble_ByteData_TakesTheLowOrHighByteOfALabel_DefinedLaterToo()
    {
        var result = AssembleAt0360(".byte <IRQ, >IRQ, <$1234, >$1234\nIRQ: rti");

        Assert.Equal(new byte[] { 0x64, 0x03, 0x34, 0x12, 0x40 }, CodeOf(result));
    }

    [Fact]
    public void Assemble_ByteData_CurrentAddressIsThatEntrysOwnAddress()
    {
        var result = new Asm6502Assembler().Assemble("* = $0010\n.byte 0, *, *+1");

        Assert.True(result.Success, string.Join("; ", result.Errors.Select(e => e.Message)));
        Assert.Equal(new byte[] { 0x00, 0x11, 0x13 }, CodeOf(result));
    }

    [Theory]
    [InlineData("IRQ: rti\n.byte IRQ", "doesn't fit a byte")]
    [InlineData(".byte MISSING", "MISSING")]
    [InlineData("BIG = $1234\n.byte BIG", "Use <BIG or >BIG")]
    public void Assemble_ByteData_ReportsSymbolsThatDontFit(string source, string expectedMessage)
    {
        var result = new Asm6502Assembler().Assemble("* = $0360\n" + source);

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.Message.Contains(expectedMessage, StringComparison.Ordinal));
    }

    // A label on a line with a bad value still exists, so code using it gets no extra
    // "Undefined" errors on top of the real one.
    [Fact]
    public void Assemble_LabelOnDataLineWithAnError_IsStillDefined()
    {
        var result = new Asm6502Assembler().Assemble("* = $0360\nWIDTH: .byte 256\ncpy WIDTH");

        Assert.Equal(0x0360, result.Labels["WIDTH"]);
        var error = Assert.Single(result.Errors);
        Assert.Equal(2, error.LineNumber);
    }

    #endregion

    #region .text / .null string directives

    [Fact]
    public void Assemble_TextWithTrailingZero_EmitsPetsciiThenZero()
    {
        var result = AssembleAt0360("DEFMSG: .text \"SAMPLE TEXT\",0");

        Assert.Equal(
            new byte[] { 0x53, 0x41, 0x4D, 0x50, 0x4C, 0x45, 0x20, 0x54, 0x45, 0x58, 0x54, 0x00 },
            CodeOf(result));
        Assert.Equal(0x0360, result.Labels["DEFMSG"]);
    }

    [Fact]
    public void Assemble_Null_AppendsZeroByte()
    {
        var result = AssembleAt0360("DEFMSG: .null \"HI\"");

        Assert.Equal(new byte[] { 0x48, 0x49, 0x00 }, CodeOf(result));
    }

    [Fact]
    public void Assemble_Text_CommaInsideQuotesIsPartOfString()
    {
        Assert.Equal(new byte[] { 0x41, 0x2C, 0x42 }, CodeOf(AssembleAt0360(".text \"A,B\"")));
    }

    [Fact]
    public void Assemble_Text_SemicolonInsideQuotesIsNotAComment()
    {
        var result = AssembleAt0360(".text \"A;B\" ; real comment");

        Assert.Equal(new byte[] { 0x41, 0x3B, 0x42 }, CodeOf(result));
    }

    [Fact]
    public void Assemble_Text_QuoteWrittenAs34()
    {
        Assert.Equal(new byte[] { 0x22, 0x58, 0x22 }, CodeOf(AssembleAt0360(".text 34,\"X\",34")));
    }

    [Fact]
    public void Assemble_Text_AdvancesPcByBytesEmitted()
    {
        var result = AssembleAt0360("MSG: .text \"AB\"\nNEXT: RTS");

        Assert.Equal(result.Labels["MSG"] + 2, result.Labels["NEXT"]);
        Assert.Equal(new byte[] { 0x41, 0x42, 0x60 }, CodeOf(result));
    }

    [Fact]
    public void Assemble_Null_AdvancesPcIncludingTerminator()
    {
        var result = AssembleAt0360("MSG: .null \"AB\"\nNEXT: RTS");

        Assert.Equal(result.Labels["MSG"] + 3, result.Labels["NEXT"]);
    }

    [Fact]
    public void Assemble_NullOfEmptyString_EmitsJustZero()
    {
        Assert.Equal(new byte[] { 0x00 }, CodeOf(AssembleAt0360(".null \"\"")));
    }

    [Fact]
    public void Assemble_Text_UnterminatedStringFails()
    {
        var result = new Asm6502Assembler().Assemble("* = $0360\n.text \"ABC");

        Assert.False(result.Success);
        var error = Assert.Single(result.Errors);
        Assert.Contains("Unterminated", error.Message);
        Assert.Contains(".text", error.Message);
    }

    [Fact]
    public void Assemble_Text_CharacterWithNoPetsciiByteFails()
    {
        var result = new Asm6502Assembler().Assemble("* = $0360\n.text \"5€\"");

        Assert.False(result.Success);
        var error = Assert.Single(result.Errors);
        Assert.Contains("'€'", error.Message);
        Assert.Contains("PETSCII", error.Message);
    }

    [Fact]
    public void Assemble_Text_LowercaseMatchesBasicStringLiteral()
    {
        const string text = "Hello, World";
        byte[] basic = new BasicTokenizer().TokenizeLine($"PRINT \"{text}\"").Tokens;
        int open = Array.IndexOf(basic, (byte)0x22);
        int close = Array.IndexOf(basic, (byte)0x22, open + 1);
        byte[] basicString = basic[(open + 1)..close];

        byte[] asm = CodeOf(AssembleAt0360($".text \"{text}\""));

        Assert.Equal(basicString, asm);
    }

    [Fact]
    public void Assemble_Text_AcceptsSymbolsLikeByte()
    {
        var result = AssembleWithMsgptrAtC000(".text \"A\",MSGPTR,MSGPTR+1");

        Assert.Equal(new byte[] { 0x41, 0xFB, 0xFC }, CodeOf(result));
    }

    #endregion

    #region < and > (low and high byte) operators

    [Fact]
    public void Assemble_ImmediateLowByteOfLiteral()
    {
        Assert.Equal(new byte[] { 0xA9, 0x95 }, CodeOf(AssembleAt0360("lda #<$C095")));
    }

    [Fact]
    public void Assemble_ImmediateHighByteOfLiteral()
    {
        Assert.Equal(new byte[] { 0xA2, 0xC0 }, CodeOf(AssembleAt0360("ldx #>$C095")));
    }

    [Fact]
    public void Assemble_ImmediateLowAndHighByteOfForwardLabel()
    {
        var result = new Asm6502Assembler().Assemble("* = $C091\nSTART: ldx #>DEFMSG\n lda #<DEFMSG\nDEFMSG: .null \"HI\"");
        Assert.True(result.Success, string.Join("; ", result.Errors.Select(e => e.Message)));

        Assert.Equal(new byte[] { 0xA2, 0xC0, 0xA9, 0x95 }, CodeOf(result)[..4]);
        // Pass 1 placed DEFMSG at $C095 and pass 2 emitted its bytes there: 2 + 2 bytes of
        // immediates after $C091, then the string.
        Assert.Equal(0xC095, result.Labels["DEFMSG"]);
        Assert.Equal(new byte[] { 0x48, 0x49, 0x00 }, CodeOf(result)[4..]);
    }

    [Fact]
    public void Assemble_HighByteAppliesToWholeExpression_WithOrWithoutParentheses()
    {
        var result = new Asm6502Assembler().Assemble("* = $0360\nSTART = $C0FE\n lda #>START+3\n lda #>(START+3)");
        Assert.True(result.Success, string.Join("; ", result.Errors.Select(e => e.Message)));

        Assert.Equal(new byte[] { 0xA9, 0xC1, 0xA9, 0xC1 }, CodeOf(result));
    }

    [Fact]
    public void Assemble_LowByteOfUndefinedSymbol_FailsNamingIt()
    {
        var result = new Asm6502Assembler().Assemble("* = $0360\n lda #<UNDEFINED");

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.Message.Contains("UNDEFINED"));
    }

    [Fact]
    public void Assemble_ByteLowAndHighOfLiteral()
    {
        Assert.Equal(new byte[] { 0x34, 0xC0 }, CodeOf(AssembleAt0360(".byte <$C034,>$C034")));
    }

    [Fact]
    public void Assemble_ByteHighOfParenthesizedExpression()
    {
        var result = new Asm6502Assembler().Assemble("* = $0360\nSTART = $C0FE\n.byte >(START+3),<(START+3)");
        Assert.True(result.Success, string.Join("; ", result.Errors.Select(e => e.Message)));

        Assert.Equal(new byte[] { 0xC1, 0x01 }, CodeOf(result));
    }

    [Fact]
    public void Assemble_WordLowAndHighByte()
    {
        var result = new Asm6502Assembler().Assemble("* = $0360\n.word >$C034,<TABLE\nTABLE: rts");
        Assert.True(result.Success, string.Join("; ", result.Errors.Select(e => e.Message)));

        // TABLE is at $0364, after the two words.
        Assert.Equal(new byte[] { 0xC0, 0x00, 0x64, 0x00, 0x60 }, CodeOf(result));
    }

    [Fact]
    public void Assemble_NonImmediateLowByteOfLiteral_IsZeroPage()
    {
        // The result is below $100, so the 4 hex digits no longer ask for absolute.
        Assert.Equal(new byte[] { 0xA5, 0x95 }, CodeOf(AssembleAt0360("lda <$C095")));
    }

    [Fact]
    public void Assemble_NonImmediateHighByteOfConstant_IsZeroPage()
    {
        var result = AssembleWithMsgptrAtC000("VEC = $C0FE\n lda >VEC\n sta (<VEC),y");

        Assert.Equal(new byte[] { 0xA5, 0xC0, 0x91, 0xFE }, CodeOf(result));
    }

    [Fact]
    public void Assemble_NonImmediateLowByteOfForwardLabel_StaysAbsolute()
    {
        // A label's value isn't known when sizes are fixed, so it's absolute, as for any label;
        // the operand still holds just the low byte.
        var result = AssembleAt0360("lda <LATER\n rts\nLATER: rts");

        Assert.Equal(new byte[] { 0xAD, 0x64, 0x00, 0x60, 0x60 }, CodeOf(result));
        Assert.Equal(0x0364, result.Labels["LATER"]);
    }

    #endregion

    #region Private Methods

    // Assembles at "* = $0360", failing with the errors if it doesn't assemble.
    private static AssemblyResult AssembleAt0360(string source)
    {
        var result = new Asm6502Assembler().Assemble("* = $0360\n" + source);
        Assert.True(result.Success, string.Join("; ", result.Errors.Select(e => $"L{e.LineNumber}: {e.Message}")));
        Assert.Equal(new byte[] { 0x60, 0x03 }, result.PrgBytes![..2]);
        return result;
    }

    // Assembles at "* = $C000" with the constant MSGPTR = $FB, failing with the errors if it
    // doesn't assemble.
    private static AssemblyResult AssembleWithMsgptrAtC000(string source)
    {
        var result = new Asm6502Assembler().Assemble("* = $C000\nMSGPTR = $FB\n" + source);
        Assert.True(result.Success, string.Join("; ", result.Errors.Select(e => $"L{e.LineNumber}: {e.Message}")));
        return result;
    }

    // The bytes after a "* =" program's 2-byte load address.
    private static byte[] CodeOf(AssemblyResult result) => result.PrgBytes![2..];

    // Assembles source expected to succeed and returns just the machine-code portion (the
    // 15-byte BASIC loader stub stripped off), so tests can assert on the assembled bytes alone.
    private static byte[] AssembleCode(string source)
    {
        var result = new Asm6502Assembler().Assemble(source);
        Assert.True(result.Success, string.Join("; ", result.Errors.Select(e => $"L{e.LineNumber}: {e.Message}")));
        return result.PrgBytes![15..];
    }

    #endregion
}
