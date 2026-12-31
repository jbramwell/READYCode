// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.RegularExpressions;

namespace ReadyCode.Assembler;

/// <summary>
/// The syntactic shape of an instruction's operand, as written in source. Combined with the
/// mnemonic's legal <see cref="AddressingMode"/> set, this determines the actual addressing mode -
/// e.g. <see cref="Address"/> resolves to zero-page or absolute depending on the operand's value
/// and what the mnemonic supports.
/// </summary>
public enum OperandForm
{
    /// <summary>No operand text (implied addressing).</summary>
    None,

    /// <summary>The literal accumulator operand "A".</summary>
    Accumulator,

    /// <summary>An immediate operand ("#...").</summary>
    Immediate,

    /// <summary>An immediate operand taking the low byte of a 16-bit value ("#&lt;...").</summary>
    ImmediateLowByte,

    /// <summary>An immediate operand taking the high byte of a 16-bit value ("#&gt;...").</summary>
    ImmediateHighByte,

    /// <summary>A zero-page indirect operand indexed by X before dereferencing ("(...,X)").</summary>
    IndirectX,

    /// <summary>A zero-page indirect operand indexed by Y after dereferencing ("(...),Y").</summary>
    IndirectY,

    /// <summary>An indirect absolute operand ("(...)"), legal only for JMP.</summary>
    IndirectAbsolute,

    /// <summary>A bare address/value operand with no index.</summary>
    Address,

    /// <summary>An address/value operand indexed by X ("...,X").</summary>
    AddressX,

    /// <summary>An address/value operand indexed by Y ("...,Y").</summary>
    AddressY,
}

/// <summary>
/// An explicit operand size written just before an instruction's operand, overriding the
/// assembler's own choice between zero-page and absolute addressing.
/// </summary>
public enum AddressSizeOverride
{
    /// <summary>No override: the assembler chooses (see Asm6502Assembler.TryResolveMode).</summary>
    None,

    /// <summary>Force the absolute (16-bit) form: 64tass "@w", ca65 "a:".</summary>
    Absolute,

    /// <summary>Force the zero-page (8-bit) form: 64tass "@b", ca65 "z:".</summary>
    ZeroPage,

    /// <summary>A 24-bit operand: 64tass "@l". The 6502 has none, so it's always an error.</summary>
    Long,
}

/// <summary>
/// A single resolved-or-symbolic entry in a ".word" directive's data list.
/// </summary>
/// <param name="NumericValue">The entry's numeric value, or null if it references a symbol.</param>
/// <param name="SymbolName">The entry's referenced symbol name, or null if it is a numeric literal.</param>
/// <param name="SymbolOffset">A constant integer added to <paramref name="SymbolName"/>'s resolved value (e.g. the "+1" in "msgptr+1"), 0 if none.</param>
/// <param name="Text">The entry as written (e.g. "LABEL+1"), for error messages; null if unknown.</param>
/// <param name="Part">For a symbol, whether "&lt;" or "&gt;" takes its low or high byte. A number's part is already applied to <paramref name="NumericValue"/>.</param>
/// <param name="Expression">The entry's value if it needs more than a symbol and an offset (e.g. "LABEL+WIDTH*2"), in place of the above; null otherwise.</param>
public sealed record AsmWordEntry(int? NumericValue, string? SymbolName, int SymbolOffset = 0, string? Text = null, AsmBytePart Part = AsmBytePart.Whole, AsmExpression? Expression = null);

/// <summary>Which part of a value an operand or a ".byte" / ".word" entry takes.</summary>
public enum AsmBytePart
{
    /// <summary>The whole value, which must fit in a byte.</summary>
    Whole,

    /// <summary>The low byte ("&lt;symbol").</summary>
    Low,

    /// <summary>The high byte ("&gt;symbol").</summary>
    High,
}

/// <summary>
/// A ".byte" entry that names a symbol (e.g. "MSGPTR+1" or "&lt;IRQ"), filled in once the symbol's
/// value is known. Its byte in <see cref="ParsedAsmLine.ByteData"/> is a placeholder 0 until then.
/// </summary>
/// <param name="Index">The entry's position in <see cref="ParsedAsmLine.ByteData"/>.</param>
/// <param name="SymbolName">The symbol (a constant or label, or "*"), or null if there's an <paramref name="Expression"/>.</param>
/// <param name="SymbolOffset">A constant added to the symbol's value (e.g. the "+1" in "MSGPTR+1"), 0 if none.</param>
/// <param name="Part">Which byte of the value to emit.</param>
/// <param name="Text">The entry as written, for error messages.</param>
/// <param name="Directive">The directive the entry is on (".byte", ".text" or ".null"), for error messages.</param>
/// <param name="Expression">The entry's value if it needs more than a symbol and an offset (e.g. "WIDTH*2"); null otherwise.</param>
public sealed record AsmByteSymbol(
    int Index, string? SymbolName, int SymbolOffset, AsmBytePart Part, string Text, string Directive = ".byte", AsmExpression? Expression = null);

/// <summary>A directive that opens, divides or closes a block of lines.</summary>
public enum AsmBlockDirective
{
    /// <summary>The line isn't a block directive.</summary>
    None,

    /// <summary>".if condition".</summary>
    If,

    /// <summary>".elsif condition".</summary>
    ElseIf,

    /// <summary>".else".</summary>
    Else,

    /// <summary>".endif", or its 64tass alias ".fi".</summary>
    EndIf,

    /// <summary>".weak".</summary>
    Weak,

    /// <summary>".endweak".</summary>
    EndWeak,
}

/// <summary>
/// A ".fill count[, value]" directive.
/// </summary>
/// <param name="Count">How many bytes to emit.</param>
/// <param name="Value">The byte to repeat, or null for 0.</param>
public sealed record AsmFill(AsmExpression Count, AsmExpression? Value);

/// <summary>
/// A <c>.binary "file"[, offset[, length]]</c> directive.
/// </summary>
/// <param name="FileName">The file's path, as written.</param>
/// <param name="Offset">How many bytes to skip, or null for none. A negative one counts back from the end.</param>
/// <param name="Length">The most bytes to take, or null for all of them.</param>
public sealed record AsmBinary(string FileName, AsmExpression? Offset, AsmExpression? Length);

/// <summary>
/// The result of parsing a single line of 6502 assembly source.
/// </summary>
/// <param name="LineNumber">1-based source line number.</param>
/// <param name="Label">The label defined on this line (before the colon), or null if none.</param>
/// <param name="Mnemonic">The instruction mnemonic, or null for a blank/label-only/comment-only line.</param>
/// <param name="Form">The operand's syntactic shape. Meaningless when <paramref name="Mnemonic"/> is null.</param>
/// <param name="NumericValue">
/// For an instruction line, the operand's resolved numeric value (null if it was a symbol
/// reference or there is no operand). For a "NAME = value"/".label" constant declaration line
/// (<paramref name="ConstantName"/> non-null) whose value is a plain numeric literal, that value -
/// null if the constant's value is a symbol reference or <paramref name="ConstantIsCurrentAddress"/>.
/// </param>
/// <param name="SymbolName">
/// For an instruction line, the operand's referenced symbol name (null if numeric or no operand).
/// For a constant declaration whose value references another symbol (e.g. the KickAssembler-style
/// ".label datsaucxlo = data+1"), that symbol's name - null for a plain literal or "*".
/// </param>
/// <param name="Error">A description of why this line could not be parsed, or null if parsing succeeded.</param>
/// <param name="SymbolOffset">
/// A constant integer added to the resolved value of <paramref name="SymbolName"/> (or, for a
/// constant whose value is "*"/"*+N", to the current address) - e.g. the "+1" in "msgptr+1". 0 if
/// none.
/// </param>
/// <param name="ConstantName">The name being defined, for a "NAME = value"/".label" constant declaration line, or null otherwise.</param>
/// <param name="ByteData">The literal bytes to emit, for a ".byte" or ".text" directive line, or null otherwise.</param>
/// <param name="Origin">The requested origin address, for an ".org" or "* =" line, or null otherwise. The first in a file can only use constants.</param>
/// <param name="WordData">The literal-or-symbolic 16-bit entries to emit, for a ".word" directive line, or null otherwise.</param>
/// <param name="ConstantIsCurrentAddress">
/// True when a constant declaration's value (or its base term, if an <paramref name="OffsetSymbolName"/>
/// or <paramref name="SymbolOffset"/> follows) is "*" - KickAssembler's "current program counter"
/// pseudo-symbol, e.g. ".label data = *". Always false outside a constant declaration.
/// </param>
/// <param name="OffsetSymbolName">
/// For a constant declaration whose value has the form "A - B"/"A + B" where B is itself a
/// symbol or "*" (e.g. "size = * - start"), B's name (or "*") - null when there is no offset
/// term, or when it's a plain integer already folded into <paramref name="SymbolOffset"/>.
/// Always null outside a constant declaration; an instruction/".word" operand's offset is
/// always a plain integer.
/// </param>
/// <param name="OffsetIsNegative">
/// True when <paramref name="OffsetSymbolName"/>'s resolved value is subtracted from the base
/// rather than added (e.g. the "-" in "* - start"). Meaningless when <paramref name="OffsetSymbolName"/> is null.
/// </param>
/// <param name="OperandIsWideHexLiteral">
/// True when an instruction's <see cref="OperandForm.Address"/>/<see cref="OperandForm.AddressX"/>/
/// <see cref="OperandForm.AddressY"/> operand was written as a "$" hex literal with more than 2
/// digits (e.g. "$00F0"), the standard
/// convention - also used by Asm6502Disassembler's own output - for explicitly requesting a
/// 2-byte/absolute operand even when the value itself would otherwise fit a single byte. Used by
/// Asm6502Assembler.TryResolveMode to avoid silently narrowing such an operand to zero-page, which
/// would shrink the instruction by a byte and desynchronize every address after it. Always false
/// for a symbol reference, a non-hex literal, or outside an instruction operand.
/// </param>
/// <param name="SizeOverride">
/// An explicit operand size written before an instruction's operand (e.g. the "@w" in
/// "sta @w msgptr", or the "z:" in "lda z:$10"), or <see cref="AddressSizeOverride.None"/>.
/// Only ever set on an <see cref="OperandForm.Address"/>/<see cref="OperandForm.AddressX"/>/
/// <see cref="OperandForm.AddressY"/> line; the parser reports any other use as an error.
/// </param>
/// <param name="SizeOverrideText">The override as written (e.g. "@w", "a:"), for error messages; null without one.</param>
/// <param name="LabelHasNoColon">
/// True when <paramref name="Label"/> was written in column 1 without a colon ("LOOP lda #1"),
/// the form a mistyped mnemonic also takes - so the assembler warns when such a label is never used.
/// </param>
/// <param name="OperandPart">
/// For a non-immediate operand that names a symbol ("lda &lt;PTR"), whether "&lt;" or "&gt;" takes
/// its low or high byte, applied once the symbol is resolved. A number's part is already applied
/// to <paramref name="NumericValue"/>, and an immediate's is in <paramref name="Form"/>.
/// </param>
/// <param name="ByteSymbols">
/// For a ".byte"/".text" line, the entries that name a symbol, to be filled into
/// <paramref name="ByteData"/> once every symbol's value is known; null if there are none.
/// </param>
/// <param name="Fill">The size and value of a ".fill" directive line, or null otherwise.</param>
/// <param name="Block">The block directive on this line (".if", ".weak" and so on), if any.</param>
/// <param name="Condition">The condition of an ".if" or ".elsif" line, or null otherwise.</param>
/// <param name="IsOverridden">
/// True for a label or constant defined in a ".weak" block when the file also has a normal
/// definition of the same name, which is the one that counts. Set by <see cref="AsmSourceReader"/>.
/// </param>
/// <param name="IncludeName">The file named by an ".include" line, as written, or null otherwise.</param>
/// <param name="SourceFile">
/// The full path of the included file this line is in, or null for the main file.
/// <paramref name="LineNumber"/> counts from the start of that file. Set by <see cref="AsmSourceReader"/>.
/// </param>
/// <param name="MainLineNumber">
/// For a line in an included file, the line of the main file whose ".include" brought it in,
/// directly or through another file. 0 for a line of the main file itself.
/// </param>
/// <param name="Expression">
/// The value of an instruction's operand or of a constant, when it needs more than a symbol and an
/// offset (e.g. "SCREEN+40*2"). <paramref name="NumericValue"/> and <paramref name="SymbolName"/>
/// are then null. An expression of plain numbers is worked out while parsing, so it has a
/// <paramref name="NumericValue"/> instead.
/// </param>
/// <param name="FormattedTexts">For a ".byte"/".text" line, its format() entries in order, or null if there are none.</param>
/// <param name="Binary">
/// The file named by a ".binary" line, or null otherwise. <see cref="AsmSourceReader"/> puts its
/// contents in <paramref name="ByteData"/>.
/// </param>
public sealed record ParsedAsmLine(
    int LineNumber,
    string? Label,
    string? Mnemonic,
    OperandForm Form,
    int? NumericValue,
    string? SymbolName,
    string? Error,
    string? ConstantName = null,
    IReadOnlyList<byte>? ByteData = null,
    int SymbolOffset = 0,
    AsmExpression? Origin = null,
    IReadOnlyList<AsmWordEntry>? WordData = null,
    bool ConstantIsCurrentAddress = false,
    string? OffsetSymbolName = null,
    bool OffsetIsNegative = false,
    bool OperandIsWideHexLiteral = false,
    AddressSizeOverride SizeOverride = AddressSizeOverride.None,
    string? SizeOverrideText = null,
    IReadOnlyList<AsmByteSymbol>? ByteSymbols = null,
    bool LabelHasNoColon = false,
    AsmBytePart OperandPart = AsmBytePart.Whole,
    AsmFill? Fill = null,
    AsmBlockDirective Block = AsmBlockDirective.None,
    AsmExpression? Condition = null,
    bool IsOverridden = false,
    string? IncludeName = null,
    string? SourceFile = null,
    int MainLineNumber = 0,
    AsmExpression? Expression = null,
    IReadOnlyList<AsmFormattedText>? FormattedTexts = null,
    AsmBinary? Binary = null);

/// <summary>
/// Parses a single line of 6502 assembly source into its label, mnemonic, and operand shape.
/// Has no knowledge of legal addressing modes per mnemonic or label addresses - resolving the
/// operand shape into a final <see cref="AddressingMode"/> is <see cref="Asm6502Assembler"/>'s job.
/// The one exception to this line-at-a-time independence is ".encoding" (see the private
/// <c>_encoding</c> field), which must be driven as a single instance across a whole file in
/// source order, as <see cref="AsmSourceReader"/> does. That class also handles whatever spans
/// several lines, such as ".if" blocks and anonymous labels.
/// </summary>
public class AsmLineParser
{
    #region Private Fields

    private static readonly char[] _whitespaceChars = [' ', '\t'];

    private static readonly Regex _labelPattern = new(@"^\s*([A-Za-z_][A-Za-z0-9_]*):", RegexOptions.Compiled);

    // A name in column 1 followed by whitespace or the end of the line - a label without a colon,
    // unless TryMatchLabel finds it's a mnemonic or a constant declaration.
    private static readonly Regex _bareLabelPattern = new(@"^([A-Za-z_][A-Za-z0-9_]*)(?=\s|$)", RegexOptions.Compiled);
    private static readonly Regex _constantPattern = new(@"^([A-Za-z_][A-Za-z0-9_]*)\s*=\s*(.+)$", RegexOptions.Compiled);
    private static readonly Regex _symbolPattern = new(@"^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.Compiled);
    private static readonly Regex _indirectYPattern = new(@"^\((.+)\)\s*,\s*[Yy]$", RegexOptions.Compiled);
    private static readonly Regex _indirectXPattern = new(@"^\((.+),\s*[Xx]\)$", RegexOptions.Compiled);
    private static readonly Regex _indirectAbsPattern = new(@"^\((.+)\)$", RegexOptions.Compiled);
    private static readonly Regex _indexedPattern = new(@"^(.+?)\s*,\s*([XxYy])$", RegexOptions.Compiled);

    // A "+" or "-" at the start of a line, on its own or before a statement: an anonymous label.
    private static readonly Regex _anonymousLabelPattern = new(@"^\s*([+-])(?=\s|$)", RegexOptions.Compiled);

    // A reference to an anonymous label: "+", "++", "-" and so on, optionally in parentheses, which
    // are needed when an offset follows ("(+)+1").
    private static readonly Regex _anonymousReferencePattern = new(@"^(?:\(\s*)?(?<run>\++|-+)(?:\s*\))?$", RegexOptions.Compiled);

    // An operand size override at the start of an operand: 64tass "@w"/"@b"/"@l" (followed by
    // whitespace, or by something that can't continue an identifier, so "@bits" stays a
    // malformed operand rather than "@b its"), or ca65 "a:"/"z:".
    private static readonly Regex _sizeOverridePattern = new(
        @"^(?:@(?<tass>[wbl])(?=[\s$%*(#<>0-9]|$)|(?<ca65>[az]):)\s*", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    // Set by an ".encoding" directive and applied to every ".byte"/".text" string literal from
    // that point in the source onward, until the next ".encoding" - the one piece of state this
    // parser carries across lines (see the class doc comment), relying on AsmSourceReader always
    // driving a single instance through the whole file in source order.
    private AsmTextEncoding _encoding = AsmTextEncoding.Ascii;

    #endregion

    #region Public Methods

    /// <summary>
    /// Finds where a line's ";" comment starts, skipping any ";" inside a double-quoted string
    /// (as in <c>.text "A;B"</c>), or -1 if the line has no comment.
    /// </summary>
    /// <param name="line">The source line.</param>
    public static int FindCommentStart(string line)
    {
        bool inString = false;
        for (int i = 0; i < line.Length; i++)
        {
            if (line[i] == '"') inString = !inString;
            else if (line[i] == ';' && !inString) return i;
        }
        return -1;
    }

    /// <summary>
    /// Finds which block directive a line has, if any, without parsing the rest of it.
    /// </summary>
    /// <param name="line">The source line.</param>
    public static AsmBlockDirective FindBlockDirective(string line)
    {
        // Nearly every line stops here, which matters because this runs on every line of the file.
        if (!line.Contains('.')) return AsmBlockDirective.None;

        int commentIdx = FindCommentStart(line);
        string code = commentIdx >= 0 ? line[..commentIdx] : line;
        if (TryMatchLabel(code, out int start, out int length, out bool hasColon))
            code = code[(start + length + (hasColon ? 1 : 0))..];

        return MatchBlockDirective(code.Trim(), out _, out _);
    }

    /// <summary>
    /// Parses a single source line (with no line-ending characters).
    /// </summary>
    /// <param name="rawLine">The raw source line text.</param>
    /// <param name="lineNumber">The 1-based source line number, used for error reporting.</param>
    public ParsedAsmLine ParseLine(string rawLine, int lineNumber)
    {
        int commentIdx = FindCommentStart(rawLine);
        string code = commentIdx >= 0 ? rawLine[..commentIdx] : rawLine;

        if (!TryMatchLabel(code, out int labelStart, out int labelLength, out bool hasColon))
            return ParseStatement(code.Trim(), null, lineNumber);

        string label = code.Substring(labelStart, labelLength);
        string rest = code[(labelStart + labelLength + (hasColon ? 1 : 0))..].Trim();

        // "A", "X" and "Y" name the registers ("ASL A", "LDA $10,X"), so a label can't use them.
        if (label.Length == 1 && "AXYaxy".Contains(label[0]))
            return new ParsedAsmLine(lineNumber, null, null, OperandForm.None, null, null,
                $"\"{label}\" can't be used as a label, because A, X and Y are register names.");

        var parsed = ParseStatement(rest, label, lineNumber);
        return hasColon || label is "+" or "-" ? parsed : parsed with { LabelHasNoColon = true };
    }

    /// <summary>
    /// Finds the label at the start of a line, if it has one. A label is either a name followed
    /// by a colon ("LOOP:"), anywhere before the first other text on the line, or - the 64tass,
    /// ACME and DASM convention - a name starting in column 1 with no colon ("LOOP lda #1", or
    /// "DONE" on its own). A column-1 name isn't a label when it's a 6502 mnemonic ("RTS"), or
    /// when "=" follows it ("SCREEN = $0400" declares a constant). An indented name without a
    /// colon is never a label. A "+" or "-" followed by whitespace is an anonymous label, indented
    /// or not, and has the name "+" or "-".
    /// </summary>
    /// <param name="code">The line, with any comment already removed.</param>
    /// <param name="start">Where the label's name starts.</param>
    /// <param name="length">The length of the label's name, not counting a colon.</param>
    /// <param name="hasColon">Whether a colon follows the name.</param>
    /// <returns>Whether the line starts with a label.</returns>
    public static bool TryMatchLabel(string code, out int start, out int length, out bool hasColon)
    {
        var colonLabel = _labelPattern.Match(code);
        if (colonLabel.Success)
        {
            (start, length, hasColon) = (colonLabel.Groups[1].Index, colonLabel.Groups[1].Length, true);
            return true;
        }

        var anonymousLabel = _anonymousLabelPattern.Match(code);
        if (anonymousLabel.Success)
        {
            (start, length, hasColon) = (anonymousLabel.Groups[1].Index, 1, false);
            return true;
        }

        (start, length, hasColon) = (0, 0, false);
        var bareLabel = _bareLabelPattern.Match(code);
        if (!bareLabel.Success) return false;

        string name = bareLabel.Groups[1].Value;
        if (OpcodeTable.Modes.ContainsKey(name)) return false;
        if (code[bareLabel.Length..].TrimStart().StartsWith('=')) return false;

        length = name.Length;
        return true;
    }

    #endregion

    #region Private Methods

    // Everything on a line after its label (if any): a directive, a constant, an instruction or
    // nothing at all.
    private ParsedAsmLine ParseStatement(string code, string? label, int lineNumber)
    {
        if (code.Length == 0)
            return new ParsedAsmLine(lineNumber, label, null, OperandForm.None, null, null, null);

        // ".org" directive (e.g. .org $2000) - sets the assembly origin - or "* = value" (e.g.
        // "* = $c000"), an alternate spelling ported from assemblers (KickAssembler and 64tass
        // among them) that use "*" for the current program counter. Asm6502Assembler works out the
        // address. The first one in a file sets where the program starts, so it can use constants
        // but no labels; any later one moves the code after it. Checked before the
        // mnemonic/operand split below since it isn't a real mnemonic.
        string? originName = null;
        if (IsDirective(code, ".org", out string originArgs))
        {
            originName = ".org";
        }
        else if (code.StartsWith('*') && code[1..].TrimStart().StartsWith('='))
        {
            originName = "* =";
            originArgs = code[(code.IndexOf('=') + 1)..].Trim();
        }
        if (originName != null)
        {
            return AsmExpression.TryParse(originArgs, out AsmExpression? originValue, out string? originError)
                ? new ParsedAsmLine(lineNumber, label, null, OperandForm.None, null, null, null, Origin: originValue)
                : new ParsedAsmLine(lineNumber, label, null, OperandForm.None, null, null, $"'{originName}' value \"{originArgs}\" isn't an address. {originError}");
        }

        // ".encoding \"mode\"" (KickAssembler-style, e.g. .encoding "petscii_mixed") - changes how
        // every ".byte"/".text" string literal from here to the next ".encoding" (or end of file)
        // converts its characters to bytes. Recognized mode names: "ascii" (the default - a plain
        // character code, unchanged), "petscii_upper", "petscii_mixed", "screencode_upper",
        // "screencode_mixed" - see AsmTextEncoding for what each one means. Declares no bytes of
        // its own and doesn't advance the address counter, same as any other pure directive.
        if (IsDirective(code, ".encoding", out string encodingArgs))
        {
            if (!TryParseQuotedString(encodingArgs, out string modeText))
                return new ParsedAsmLine(lineNumber, label, null, OperandForm.None, null, null,
                    $"'.encoding' value \"{encodingArgs}\" must be a quoted string.");
            if (!TryParseEncodingMode(modeText, out AsmTextEncoding mode))
                return new ParsedAsmLine(lineNumber, label, null, OperandForm.None, null, null,
                    $"Unknown '.encoding' mode \"{modeText}\".");

            _encoding = mode;
            return new ParsedAsmLine(lineNumber, label, null, OperandForm.None, null, null, null);
        }

        // ".byte"/".text"/".null" directives (e.g. .text "HELLO", $0d, $00) - a comma-separated
        // list of quoted strings (each character becomes a byte per the active ".encoding" above -
        // by default the PETSCII conversion BASIC uses for string literals, unless ".encoding" has
        // set something else) and/or numeric literals and/or symbol references (constants or
        // labels, with an optional "+N" and "<"/">" for the low/high byte). ".text" is a pure
        // alias of ".byte" - both names exist only to let source express intent (data vs. text) -
        // and ".null" is the same list with a 0 byte appended, for zero-terminated strings.
        // Checked before the mnemonic/operand split below since these directives have their own
        // comma-delimited grammar rather than a single operand.
        string? dataDirective = IsDirective(code, ".byte", out string byteArgs) ? ".byte"
            : IsDirective(code, ".text", out byteArgs) ? ".text"
            : IsDirective(code, ".null", out byteArgs) ? ".null"
            : null;
        if (dataDirective != null)
        {
            if (!TryParseByteDirective(dataDirective, byteArgs, _encoding, out List<byte>? byteData, out List<AsmByteSymbol>? byteSymbols, out List<AsmFormattedText>? formattedTexts, out string? byteError))
                return new ParsedAsmLine(lineNumber, label, null, OperandForm.None, null, null, byteError);

            if (dataDirective == ".null")
                byteData!.Add(0);

            return new ParsedAsmLine(lineNumber, label, null, OperandForm.None, null, null, null, ByteData: byteData,
                ByteSymbols: byteSymbols!.Count > 0 ? byteSymbols : null, FormattedTexts: formattedTexts!.Count > 0 ? formattedTexts : null);
        }

        // ".word" directive (e.g. .word $1234, LABEL, LABEL+1) - a comma-separated list of
        // 16-bit numeric literals and/or symbol references (unlike ".byte", symbols are allowed,
        // since a jump/address table is ".word"'s main real-world use).
        if (IsDirective(code, ".word", out string wordArgs))
        {
            if (!TryParseWordDirective(wordArgs, out List<AsmWordEntry>? wordData, out string? wordError))
                return new ParsedAsmLine(lineNumber, label, null, OperandForm.None, null, null, wordError);

            return new ParsedAsmLine(lineNumber, label, null, OperandForm.None, null, null, null, WordData: wordData);
        }

        // ".fill count[, value]" - emits count bytes, each with the given value (0 without one).
        // Both are expressions; the assembler works them out, since they can use labels.
        if (IsDirective(code, ".fill", out string fillArgs))
        {
            return TryParseFillDirective(fillArgs, out AsmFill? fill, out string? fillError)
                ? new ParsedAsmLine(lineNumber, label, null, OperandForm.None, null, null, null, Fill: fill)
                : new ParsedAsmLine(lineNumber, label, null, OperandForm.None, null, null, fillError);
        }

        // ".include "file"" - AsmSourceReader reads the file and puts its lines after this one.
        if (IsDirective(code, ".include", out string includeArgs))
        {
            string? name = includeArgs.Length > 2 && includeArgs[0] is ('"' or '\'') && includeArgs.IndexOf(includeArgs[0], 1) == includeArgs.Length - 1
                ? includeArgs[1..^1]
                : null;
            return new ParsedAsmLine(lineNumber, label, null, OperandForm.None, null, null,
                name == null ? "'.include' needs a file name in quotes, such as .include \"music.asm\"." : null, IncludeName: name);
        }

        // ".binary "file"" - AsmSourceReader reads the file too, once it knows every constant.
        if (IsDirective(code, ".binary", out string binaryArgs))
        {
            return TryParseBinaryDirective(binaryArgs, out AsmBinary? binary, out string? binaryError)
                ? new ParsedAsmLine(lineNumber, label, null, OperandForm.None, null, null, null, ByteData: [], Binary: binary)
                : new ParsedAsmLine(lineNumber, label, null, OperandForm.None, null, null, binaryError);
        }

        // ".if", ".weak" and the rest only mark where a block starts, divides or ends here;
        // AsmSourceReader works out what that means for the lines inside.
        AsmBlockDirective block = MatchBlockDirective(code, out string blockName, out string blockArgs);
        if (block != AsmBlockDirective.None)
        {
            AsmExpression? condition = null;
            string? blockError = null;
            if (block is AsmBlockDirective.If or AsmBlockDirective.ElseIf)
            {
                if (!AsmExpression.TryParse(blockArgs, out condition, out string? conditionError))
                    blockError = $"'{blockName}' has an invalid condition: {conditionError}";
            }
            else if (blockArgs.Length > 0)
            {
                blockError = $"'{blockName}' must be on a line of its own, without \"{blockArgs}\".";
            }
            return new ParsedAsmLine(lineNumber, label, null, OperandForm.None, null, null, blockError, Block: block, Condition: condition);
        }

        // ".label NAME = value" (KickAssembler-style constant declaration) is accepted as a
        // synonym for the bare "NAME = value" form immediately below - stripping the keyword and
        // falling through to the exact same parsing, including "*"/symbol-reference values.
        if (IsDirective(code, ".label", out string labelDeclText))
            code = labelDeclText;

        // "NAME = value" constant declaration (e.g. "chrout = $ffd2") - checked before the
        // mnemonic/operand split below, since without this check the '=' would otherwise be
        // mis-parsed as a nonsensical operand on a bogus "chrout" mnemonic. The value can be any
        // expression, including "*" for the current program counter (e.g. "size = * - start");
        // AsmConstants works it out.
        var constMatch = _constantPattern.Match(code);
        if (constMatch.Success)
        {
            string constName = constMatch.Groups[1].Value;
            string valueText = constMatch.Groups[2].Value.Trim();

            var declaration = new ParsedAsmLine(lineNumber, label, null, OperandForm.None, null, null, null, ConstantName: constName);
            if (TryParseSimpleConstant(declaration, valueText, out ParsedAsmLine simple)) return simple;

            return TryParseExpression(valueText, out int? constValue, out AsmExpression? constExpression, out string? constError)
                ? declaration with { NumericValue = constValue, Expression = constExpression }
                : new ParsedAsmLine(lineNumber, label, null, OperandForm.None, null, null, $"Malformed constant value \"{valueText}\". {constError}");
        }

        int sp = code.IndexOfAny(_whitespaceChars);
        string mnemonic = sp < 0 ? code : code[..sp];
        string operand = sp < 0 ? string.Empty : code[(sp + 1)..].Trim();

        if (operand.Length == 0)
            return new ParsedAsmLine(lineNumber, label, mnemonic, OperandForm.None, null, null, null);

        if (!TryStripSizeOverride(ref operand, out var sizeOverride, out string? overrideText))
            return ParseOperand(lineNumber, label, mnemonic, operand);

        string? overrideError = null;
        ParsedAsmLine parsed = ParseOperand(lineNumber, label, mnemonic, operand);
        if (sizeOverride == AddressSizeOverride.Long)
            overrideError = "24-bit addressing is not supported on the 6502.";
        else if (operand.Length == 0)
            overrideError = $"\"{overrideText}\" must be followed by an address.";
        else if (parsed.Error != null)
            return parsed;
        else if (parsed.Form is not (OperandForm.Address or OperandForm.AddressX or OperandForm.AddressY))
            overrideError = $"\"{overrideText}\" can't be used with {DescribeForm(parsed.Form)} operand; it only applies to an address.";

        return overrideError != null
            ? new ParsedAsmLine(lineNumber, label, mnemonic, OperandForm.None, null, null, overrideError)
            : parsed with { SizeOverride = sizeOverride, SizeOverrideText = overrideText };
    }

    // Parses the common forms of a constant's value: a number, a symbol or "*", optionally plus or
    // minus another. Anything else is left for TryParseExpression.
    private static bool TryParseSimpleConstant(ParsedAsmLine declaration, string valueText, out ParsedAsmLine parsed)
    {
        parsed = declaration;
        if (!TrySplitExpressionTerms(valueText, out string baseText, out string? offsetText, out bool offsetIsNegative)) return false;

        bool baseIsCurrentAddress = baseText == "*";
        int? baseNumeric = null;
        string? baseSymbol = null;
        if (!baseIsCurrentAddress)
        {
            if (!TryParseValue(baseText, out int parsedBase, out baseSymbol, out _)) return false;
            baseNumeric = baseSymbol == null ? parsedBase : null;
        }

        int literalOffset = 0;
        string? offsetSymbol = null;
        if (offsetText != null)
        {
            if (offsetText == "*" || _symbolPattern.IsMatch(offsetText))
                offsetSymbol = offsetText;
            else if (int.TryParse(offsetIsNegative ? $"-{offsetText}" : offsetText, out int parsedOffset))
                literalOffset = parsedOffset;
            else
                return false;
        }

        parsed = !baseIsCurrentAddress && baseSymbol == null && offsetSymbol == null
            ? declaration with { NumericValue = baseNumeric!.Value + literalOffset }
            : declaration with
            {
                NumericValue = baseNumeric, SymbolName = baseSymbol, SymbolOffset = literalOffset,
                ConstantIsCurrentAddress = baseIsCurrentAddress, OffsetSymbolName = offsetSymbol,
                OffsetIsNegative = offsetSymbol != null && offsetIsNegative,
            };
        return true;
    }

    // Parses a value that isn't just a symbol and an offset. One made only of numbers is worked
    // out now, so it behaves exactly like a number written out; otherwise the expression is
    // returned, for the assembler to work out once its symbols are known.
    private static bool TryParseExpression(string text, out int? value, out AsmExpression? expression, out string? error)
    {
        value = null;
        if (!AsmExpression.TryParse(text, out expression, out error)) return false;
        if (expression!.SymbolNames.Any()) return true;

        bool known = expression.TryEvaluate(NoSymbols, out int number, out error);
        expression = null;
        value = number;
        return known;

        static bool NoSymbols(string name, out int symbolValue, out string? symbolError)
        {
            (symbolValue, symbolError) = (0, null);
            return false;
        }
    }

    // Everything after the mnemonic (and after any size override, which ParseLine has already
    // taken off): the operand's shape and value.
    private static ParsedAsmLine ParseOperand(int lineNumber, string? label, string mnemonic, string operand)
    {
        if (operand.Length == 0)
            return new ParsedAsmLine(lineNumber, label, mnemonic, OperandForm.None, null, null, null);

        if (operand.Equals("A", StringComparison.OrdinalIgnoreCase))
            return new ParsedAsmLine(lineNumber, label, mnemonic, OperandForm.Accumulator, null, null, null);

        if (operand.StartsWith('#'))
        {
            string immText = operand[1..];
            immText = StripByteOperator(immText, out AsmBytePart immPart);
            OperandForm immForm = immPart switch
            {
                AsmBytePart.Low => OperandForm.ImmediateLowByte,
                AsmBytePart.High => OperandForm.ImmediateHighByte,
                _ => OperandForm.Immediate,
            };

            // "#@w 5" - an override inside the immediate rather than before it.
            if (TryStripSizeOverride(ref immText, out _, out string? immOverride))
                return new ParsedAsmLine(lineNumber, label, mnemonic, OperandForm.None, null, null,
                    $"\"{immOverride}\" can't be used with an immediate (#) operand; it only applies to an address.");

            return ResolveInner(lineNumber, label, mnemonic, immForm, immText);
        }

        Match m;
        // Parentheses only mean indirect if they go around the whole address: "(A+1)*(B+1)" is
        // just a value.
        int closing = operand.StartsWith('(') ? FindClosingParen(operand) : -1;
        string afterClosing = closing >= 0 ? operand[(closing + 1)..].TrimStart() : string.Empty;
        bool isIndirect = closing >= 0 && (afterClosing.Length == 0 || afterClosing.StartsWith(','));
        if (isIndirect && (m = _indirectYPattern.Match(operand)).Success)
            return ResolveInner(lineNumber, label, mnemonic, OperandForm.IndirectY, m.Groups[1].Value);
        if (isIndirect && (m = _indirectXPattern.Match(operand)).Success)
            return ResolveInner(lineNumber, label, mnemonic, OperandForm.IndirectX, m.Groups[1].Value);
        if (isIndirect && (m = _indirectAbsPattern.Match(operand)).Success)
            return ResolveInner(lineNumber, label, mnemonic, OperandForm.IndirectAbsolute, m.Groups[1].Value);
        if ((m = _indexedPattern.Match(operand)).Success)
        {
            var form = m.Groups[2].Value.Equals("X", StringComparison.OrdinalIgnoreCase) ? OperandForm.AddressX : OperandForm.AddressY;
            return ResolveInner(lineNumber, label, mnemonic, form, m.Groups[1].Value);
        }

        return ResolveInner(lineNumber, label, mnemonic, OperandForm.Address, operand);
    }

    // Takes a leading size override ("@w", "@b", "@l", "a:", "z:") off an operand, reporting which
    // one it was and how it was written.
    private static bool TryStripSizeOverride(ref string operand, out AddressSizeOverride sizeOverride, out string? text)
    {
        sizeOverride = AddressSizeOverride.None;
        text = null;
        var match = _sizeOverridePattern.Match(operand);
        if (!match.Success) return false;

        char kind = char.ToLowerInvariant((match.Groups["tass"].Success ? match.Groups["tass"] : match.Groups["ca65"]).Value[0]);
        sizeOverride = kind switch
        {
            'w' or 'a' => AddressSizeOverride.Absolute,
            'b' or 'z' => AddressSizeOverride.ZeroPage,
            _ => AddressSizeOverride.Long,
        };
        text = match.Value.TrimEnd();
        operand = operand[match.Length..];
        return true;
    }

    private static string DescribeForm(OperandForm form) => form switch
    {
        OperandForm.Accumulator => "the accumulator (A)",
        OperandForm.Immediate or OperandForm.ImmediateLowByte or OperandForm.ImmediateHighByte => "an immediate (#)",
        OperandForm.IndirectX or OperandForm.IndirectY or OperandForm.IndirectAbsolute => "an indirect",
        _ => "this",
    };

    // Immediates arrive with any "<"/">" already taken off and recorded in their form; any other
    // operand ("lda <PTR", "lda (<PTR),y") has it taken off here. A number's low/high byte is
    // worked out now, and a symbol's in pass 2, using OperandPart. Either way the result is below
    // $100, so a number or constant can use zero page; a label stays absolute, as labels always do.
    private static ParsedAsmLine ResolveInner(int lineNumber, string? label, string mnemonic, OperandForm form, string innerText)
    {
        string written = innerText;
        var part = AsmBytePart.Whole;
        if (form is not (OperandForm.Immediate or OperandForm.ImmediateLowByte or OperandForm.ImmediateHighByte))
            innerText = StripByteOperator(innerText, out part);

        if (!TryParseSymbolAndOffset(innerText, out int value, out string? symbol, out int offset, out bool isWideHexLiteral))
        {
            if (!TryParseExpression(innerText, out int? number, out AsmExpression? expression, out string? error))
                return new ParsedAsmLine(lineNumber, label, mnemonic, OperandForm.None, null, null, $"Malformed operand \"{written}\". {error}");

            return expression != null
                ? new ParsedAsmLine(lineNumber, label, mnemonic, form, null, null, null, Expression: expression, OperandPart: part)
                : new ParsedAsmLine(lineNumber, label, mnemonic, form, ApplyBytePart(number!.Value, part), null, null);
        }

        // "$C095" is 4 digits, but "<$C095" is a byte, so the digit count no longer asks for absolute.
        if (part != AsmBytePart.Whole) isWideHexLiteral = false;

        return symbol != null
            ? new ParsedAsmLine(lineNumber, label, mnemonic, form, null, symbol, null, SymbolOffset: offset, OperandPart: part)
            : new ParsedAsmLine(lineNumber, label, mnemonic, form, ApplyBytePart(value + offset, part), null, null, OperandIsWideHexLiteral: isWideHexLiteral);
    }

    // Takes a leading "<" (low byte) or ">" (high byte) off an expression. The operator applies
    // to the whole expression after it, so ">START+3" is the high byte of START+3. Parentheses
    // around that expression are allowed and mean the same: ">(START+3)".
    private static string StripByteOperator(string text, out AsmBytePart part)
    {
        text = text.Trim();
        part = text.StartsWith('<') ? AsmBytePart.Low : text.StartsWith('>') ? AsmBytePart.High : AsmBytePart.Whole;
        if (part == AsmBytePart.Whole) return text;

        text = text[1..].Trim();
        if (text.StartsWith('(') && FindClosingParen(text) == text.Length - 1)
            text = text[1..^1].Trim();
        return text;
    }

    // The index of the ")" that closes the "(" at index 0, or -1 if there isn't one.
    private static int FindClosingParen(string text)
    {
        int depth = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '(') depth++;
            else if (text[i] == ')' && --depth == 0) return i;
        }
        return -1;
    }

    /// <summary>
    /// Applies a "&lt;" or "&gt;" operator to a value: the low byte (value AND $FF), the high
    /// byte ((value &gt;&gt; 8) AND $FF), or the value unchanged.
    /// </summary>
    /// <param name="value">The value of the expression the operator applies to.</param>
    /// <param name="part">Which part of the value to take.</param>
    /// <returns>The selected part of <paramref name="value"/>.</returns>
    internal static int ApplyBytePart(int value, AsmBytePart part) => part switch
    {
        AsmBytePart.Low => value & 0xFF,
        AsmBytePart.High => (value >> 8) & 0xFF,
        _ => value,
    };

    private static AsmBlockDirective MatchBlockDirective(string code, out string name, out string argsText)
    {
        (name, argsText) = (string.Empty, string.Empty);
        if (!code.StartsWith('.')) return AsmBlockDirective.None;

        int end = code.IndexOfAny([.. _whitespaceChars, '(']);
        name = (end < 0 ? code : code[..end]).ToLowerInvariant();
        argsText = end < 0 ? string.Empty : code[end..].Trim();
        return name switch
        {
            ".if" => AsmBlockDirective.If,
            ".elsif" => AsmBlockDirective.ElseIf,
            ".else" => AsmBlockDirective.Else,
            ".endif" or ".fi" => AsmBlockDirective.EndIf,
            ".weak" => AsmBlockDirective.Weak,
            ".endweak" => AsmBlockDirective.EndWeak,
            _ => AsmBlockDirective.None,
        };
    }

    // Parses ".binary"'s "file"[, offset[, length]].
    private static bool TryParseBinaryDirective(string argsText, out AsmBinary? binary, out string? error)
    {
        binary = null;
        List<string> args = SplitList(argsText);
        string name = args[0];
        if (name.Length < 3 || name[0] is not ('"' or '\'') || name.IndexOf(name[0], 1) != name.Length - 1)
        {
            error = "'.binary' needs a file name in quotes, such as .binary \"sprites.bin\".";
            return false;
        }
        if (args.Count > 3)
        {
            error = "'.binary' takes a file name, how many bytes to skip, and how many to use.";
            return false;
        }

        AsmExpression? offset = null, length = null;
        if ((args.Count > 1 && !AsmExpression.TryParse(args[1], out offset, out error))
            || (args.Count > 2 && !AsmExpression.TryParse(args[2], out length, out error)))
        {
            error = $"'.binary' is invalid: {error}";
            return false;
        }

        error = null;
        binary = new AsmBinary(name[1..^1], offset, length);
        return true;
    }

    /// <summary>
    /// Splits a comma-separated list, leaving commas inside quotes or parentheses alone.
    /// </summary>
    /// <param name="text">The list.</param>
    internal static List<string> SplitList(string text)
    {
        var items = new List<string>();
        for (int start = 0; start <= text.Length;)
        {
            int end = FindItemEnd(text, start);
            items.Add(text[start..end].Trim());
            start = end + 1;
        }
        return items;
    }

    // Finds the comma that ends the list item starting at a position, or the end of the text.
    private static int FindItemEnd(string text, int start)
    {
        int depth = 0;
        char quote = '\0';
        for (int i = start; i < text.Length; i++)
        {
            char c = text[i];
            if (quote != '\0')
            {
                if (c == quote) quote = '\0';
            }
            else if (c is '"' or '\'') quote = c;
            else if (c == '(') depth++;
            else if (c == ')') depth--;
            else if (c == ',' && depth <= 0) return i;
        }
        return text.Length;
    }

    // Parses ".fill"'s "count[, value]". A value of "?" is 64tass's way to say the bytes don't
    // matter, so it means the same as leaving it out.
    private static bool TryParseFillDirective(string argsText, out AsmFill? fill, out string? error)
    {
        fill = null;
        string[] args = argsText.Split(',');
        if (args.Length > 2)
        {
            error = "'.fill' takes a count and one value; it can't repeat a list.";
            return false;
        }

        AsmExpression? value = null;
        if (!AsmExpression.TryParse(args[0], out AsmExpression? count, out error)
            || (args.Length == 2 && args[1].Trim() != "?" && !AsmExpression.TryParse(args[1], out value, out error)))
        {
            error = $"'.fill' is invalid: {error}";
            return false;
        }

        fill = new AsmFill(count!, value);
        return true;
    }

    // Returns whether code begins with the given directive name, splitting off its trimmed
    // argument text. A directive name must be followed by whitespace or end-of-line so e.g.
    // ".org" doesn't spuriously match a hypothetical ".organ" directive.
    private static bool IsDirective(string code, string name, out string argsText)
    {
        argsText = string.Empty;
        if (!code.StartsWith(name, StringComparison.OrdinalIgnoreCase)) return false;
        if (code.Length > name.Length && !char.IsWhiteSpace(code[name.Length])) return false;

        argsText = code.Length > name.Length ? code[name.Length..].Trim() : string.Empty;
        return true;
    }

    // Parses a number or symbol with an optional "+N"/"-N". Anything else is an expression.
    private static bool TryParseSymbolAndOffset(string text, out int value, out string? symbol, out int offset, out bool isWideHexLiteral)
    {
        (value, symbol, isWideHexLiteral) = (0, null, false);
        return TrySplitOffset(text, out string baseText, out offset)
            && TryParseValue(baseText, out value, out symbol, out isWideHexLiteral);
    }

    // Splits a trailing "+N"/"-N" (e.g. the "+1" in "msgptr+1") off as a constant offset added
    // to whatever the base resolves to. Skips index 0 so a value's own $/% prefix, or - if
    // offsets are ever extended to numeric literals - a leading sign, is never mistaken for this
    // separator.
    private static bool TrySplitOffset(string text, out string baseText, out int offset)
    {
        baseText = text;
        offset = 0;
        if (text.Length == 0) return true; // nothing to split - TryParseValue rejects the empty base text

        // The signs in "+", "--" or "(+)" are a label's name; only one after them starts an offset.
        if (_anonymousReferencePattern.IsMatch(text.Trim())) return true;
        int searchFrom = text.StartsWith('(') ? text.IndexOf(')') + 1 : 1;

        int opIdx = text.IndexOfAny(['+', '-'], Math.Max(1, searchFrom));
        if (opIdx < 0) return true;

        baseText = text[..opIdx].Trim();

        // The offset is a number in any of the literal forms ("+1", "+$100", "-%10"); a symbol
        // isn't accepted here.
        if (!TryParseValue(text[(opIdx + 1)..], out int magnitude, out string? offsetSymbol, out _) || offsetSymbol != null)
            return false;
        offset = text[opIdx] == '-' ? -magnitude : magnitude;
        return true;
    }

    // Splits a constant's value expression "A" or "A + B" / "A - B" into its base and (optional)
    // offset term text, leaving both terms unparsed - unlike TrySplitOffset (used for
    // instruction/".word" operands), a constant's offset term isn't necessarily a plain integer,
    // e.g. the "start" in "size = * - start", so the caller decides how to parse each term. Skips
    // index 0, same reasoning as TrySplitOffset.
    private static bool TrySplitExpressionTerms(string text, out string baseText, out string? offsetText, out bool offsetIsNegative)
    {
        baseText = text;
        offsetText = null;
        offsetIsNegative = false;
        if (text.Length == 0) return false;

        int opIdx = text.IndexOfAny(['+', '-'], 1);
        if (opIdx < 0) return true;

        baseText = text[..opIdx].Trim();
        offsetIsNegative = text[opIdx] == '-';
        offsetText = text[(opIdx + 1)..].Trim();
        return baseText.Length > 0 && offsetText.Length > 0;
    }

    // Parses a $hex / %binary / decimal numeric literal, "*" for the current program counter, or
    // - failing that - accepts a bare identifier as a symbol reference to be resolved against
    // label addresses later. "*" is returned as symbol "*", a reserved name no real identifier
    // can ever collide with (see _symbolPattern) - callers that resolve symbols (Asm6502Assembler)
    // special-case it to mean the address of whatever line is being resolved right now, e.g. an
    // instruction operand like "JMP *" or a ".word *" entry. AsmSymbolIndex excludes it from the
    // Symbols panel since it isn't a real symbol.
    //
    // isWideHexLiteral reports whether a "$" literal was written with more than 2 hex digits (e.g.
    // "$00F0"), the standard convention (also used by Asm6502Disassembler's own output) for
    // explicitly requesting a 2-byte/absolute operand even when the value itself would otherwise
    // fit a single byte - see its use in Asm6502Assembler.TryResolveMode.
    private static bool TryParseValue(string text, out int value, out string? symbol, out bool isWideHexLiteral)
    {
        value = 0;
        symbol = null;
        isWideHexLiteral = false;
        text = text.Trim();
        if (text.Length == 0) return false;

        if (text == "*")
        {
            symbol = "*";
            return true;
        }

        if (text[0] == '$')
        {
            string digits = text[1..];
            isWideHexLiteral = digits.Length > 2;
            return TryParseRadix(digits, 16, out value);
        }
        if (text[0] == '%') return TryParseRadix(text[1..], 2, out value);
        if (char.IsDigit(text[0])) return TryParseRadix(text, 10, out value);

        if (_symbolPattern.IsMatch(text))
        {
            symbol = text;
            return true;
        }

        var anonymous = _anonymousReferencePattern.Match(text);
        if (anonymous.Success && text.StartsWith('(') == text.EndsWith(')'))
        {
            symbol = anonymous.Groups["run"].Value;
            return true;
        }

        return false;
    }

    // Parses ".encoding"'s single double-quoted string argument (e.g. the "petscii_mixed" in
    // .encoding "petscii_mixed"), rejecting anything else - no comma list, no numeric literals,
    // unlike ".byte"'s richer grammar.
    private static bool TryParseQuotedString(string argsText, out string value)
    {
        value = "";
        string trimmed = argsText.Trim();
        if (trimmed.Length < 2 || trimmed[0] != '"' || trimmed[^1] != '"') return false;

        value = trimmed[1..^1];
        return true;
    }

    private static bool TryParseEncodingMode(string modeText, out AsmTextEncoding mode)
    {
        switch (modeText.Trim().ToLowerInvariant())
        {
            case "ascii": mode = AsmTextEncoding.Ascii; return true;
            case "petscii_upper": mode = AsmTextEncoding.PetsciiUpper; return true;
            case "petscii_mixed": mode = AsmTextEncoding.PetsciiMixed; return true;
            case "screencode_upper": mode = AsmTextEncoding.ScreenCodeUpper; return true;
            case "screencode_mixed": mode = AsmTextEncoding.ScreenCodeMixed; return true;
            default: mode = AsmTextEncoding.Ascii; return false;
        }
    }

    // Parses a ".byte"/".text"/".null" directive's comma-separated argument list into raw bytes.
    // Each item is either a double-quoted string (each character encoded per the active
    // AsmTextEncoding - see AsmTextEncoder; a comma inside the quotes is part of the string, and
    // there's no escape syntax, so a quote character is written as its value, 34), a
    // $hex/%binary/decimal numeric literal in the 0-255 byte range, or a symbol reference (see
    // TryParseByteEntry), which takes a placeholder byte until the assembler fills it in - so the
    // line's length is known now either way. The exception is format() text, which the assembler
    // adds later (see AsmFormattedText). directive is the name used in error messages.
    private static bool TryParseByteDirective(string directive, string argsText, AsmTextEncoding encoding, out List<byte>? bytes, out List<AsmByteSymbol>? symbols, out List<AsmFormattedText>? formattedTexts, out string? error)
    {
        var result = new List<byte>();
        symbols = [];
        formattedTexts = [];
        error = null;
        bytes = null;
        int itemCount = 0;
        int i = 0;
        int n = argsText.Length;

        while (i < n)
        {
            while (i < n && char.IsWhiteSpace(argsText[i])) i++;
            if (i >= n) break;

            if (argsText[i] == '"')
            {
                i++;
                int start = i;
                while (i < n && argsText[i] != '"') i++;
                if (i >= n)
                {
                    error = $"Unterminated string literal in {directive}: \"{argsText[(start - 1)..]}\" has no closing quote.";
                    return false;
                }

                foreach (char c in argsText[start..i])
                {
                    if (!AsmTextEncoder.TryEncode(c, encoding, out byte encoded))
                    {
                        error = $"The character '{c}' (U+{(int)c:X4}) in {directive} has no PETSCII equivalent.";
                        return false;
                    }
                    result.Add(encoded);
                }
                i++; // consume closing quote
            }
            else
            {
                int start = i;
                i = FindItemEnd(argsText, start);
                string token = argsText[start..i].Trim();
                if (AsmFormattedText.IsCall(token))
                {
                    if (!AsmFormattedText.TryParse(token, result.Count, encoding, out AsmFormattedText? text, out error)) return false;
                    formattedTexts.Add(text!);
                }
                else
                {
                    if (!TryParseByteEntry(directive, token, result.Count, out byte value, out AsmByteSymbol? symbol, out error))
                        return false;

                    result.Add(value);
                    if (symbol != null) symbols.Add(symbol);
                }
            }
            itemCount++;

            while (i < n && char.IsWhiteSpace(argsText[i])) i++;
            if (i >= n) break;

            if (argsText[i] != ',')
            {
                error = $"Expected ',' in {directive} list near \"{argsText[i..]}\".";
                return false;
            }

            i++; // consume comma
        }

        if (itemCount == 0)
        {
            error = $"{directive} requires at least one value.";
            return false;
        }

        bytes = result;
        return true;
    }

    // Parses a ".word" directive's comma-separated argument list into 16-bit entries, each
    // either a numeric literal (resolved immediately) or a symbol reference with an optional
    // "+N"/"-N" offset (resolved later, once every label's address is known).
    private static bool TryParseWordDirective(string argsText, out List<AsmWordEntry>? entries, out string? error)
    {
        entries = null;
        error = null;

        if (argsText.Length == 0)
        {
            error = ".word requires at least one value.";
            return false;
        }

        var result = new List<AsmWordEntry>();
        foreach (string rawToken in argsText.Split(','))
        {
            string token = rawToken.Trim();
            if (token.Length == 0)
            {
                error = $"Expected a value in .word list near \"{argsText}\".";
                return false;
            }

            string exprText = StripByteOperator(token, out AsmBytePart part);
            if (!TryParseSymbolAndOffset(exprText, out int value, out string? symbol, out int offset, out _))
            {
                if (!TryParseExpression(exprText, out int? number, out AsmExpression? expression, out string? reason))
                {
                    error = $"Invalid .word value \"{token}\". {reason}";
                    return false;
                }
                if (expression != null)
                {
                    result.Add(new AsmWordEntry(null, null, 0, token, part, expression));
                    continue;
                }
                (value, offset) = (number!.Value, 0);
            }

            // A literal's range is checked now, with the rest of the line's parsing, so it's
            // reported even when another line's error stops the assembler before pass 2. A
            // symbol's value isn't known until pass 2, which checks it there.
            // The low or high byte of a negative number is fine: it's a byte of its two's complement.
            if (symbol == null && !FitsWord(value + offset, part))
            {
                error = $".word value {token} is out of range (0-65535).";
                return false;
            }

            result.Add(symbol != null
                ? new AsmWordEntry(null, symbol, offset, token, part)
                : new AsmWordEntry(ApplyBytePart(value + offset, part), null, Text: token));
        }

        entries = result;
        return true;
    }

    // One non-string ".byte" entry: a number, or a symbol (a constant or label, or "*"), either
    // with an optional "+N"/"-N", and optionally prefixed "<" or ">" for the low or high byte of
    // a 16-bit value. A number's byte is worked out now; a symbol's value isn't known until the
    // assembler's pass 2, so it gets a placeholder 0 here and is returned to be filled in then.
    private static bool TryParseByteEntry(string directive, string token, int index, out byte value, out AsmByteSymbol? symbol, out string? error)
    {
        value = 0;
        symbol = null;
        error = null;

        string text = StripByteOperator(token, out AsmBytePart part);

        if (!TryParseSymbolAndOffset(text, out int number, out string? name, out int offset, out _))
        {
            if (!TryParseExpression(text, out int? constant, out AsmExpression? expression, out string? reason))
            {
                error = $"Invalid {directive} value \"{token}\". {reason}";
                return false;
            }
            if (expression != null)
            {
                symbol = new AsmByteSymbol(index, null, 0, part, token, directive, expression);
                return true;
            }
            (number, offset) = (constant!.Value, 0);
        }

        if (name != null)
        {
            symbol = new AsmByteSymbol(index, name, offset, part, token, directive);
            return true;
        }

        int whole = number + offset;
        if (part == AsmBytePart.Whole && whole is < 0 or > 0xFF)
        {
            error = $"{directive} value {token} is out of range (0-255).";
            return false;
        }
        if (!FitsWord(whole, part))
        {
            error = $"{directive} value {token} is out of range (0-65535).";
            return false;
        }

        value = (byte)ApplyBytePart(whole, part);
        return true;
    }

    private static bool FitsWord(int value, AsmBytePart part) =>
        value <= 0xFFFF && value >= (part == AsmBytePart.Whole ? 0 : short.MinValue);

    private static bool TryParseRadix(string digits, int radix, out int value)
    {
        try
        {
            value = Convert.ToInt32(digits, radix);
            return true;
        }
        catch (Exception ex) when (ex is FormatException or OverflowException or ArgumentException)
        {
            value = 0;
            return false;
        }
    }

    #endregion
}
