// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using ReadyCode.Tokenizer;

namespace ReadyCode.Assembler;

/// <summary>
/// A two-pass assembler for standard 6502 mnemonics, labels, comments, and directives such as
/// ".org", ".byte", ".word", ".fill" and ".if" (no macros). By default, when no ".org" directive is present,
/// produces complete, ready-to-transfer .prg bytes: a tiny tokenized BASIC loader stub
/// ("10 SYS 2062") followed immediately by the assembled machine code, so the result is an
/// ordinary runnable C64 program - callers never need to know about the stub trick. When ".org"
/// is present, the stub is omitted and a raw 2-byte load-address header is emitted instead - see
/// the ".org" handling in <see cref="Assemble"/>. Passing <c>standaloneOutput: true</c> (see
/// <c>AppSettings.AsmOutputMode</c>) skips the stub the same way even without an explicit ".org",
/// using a caller-supplied default origin instead.
/// </summary>
public class Asm6502Assembler
{
    #region Private Fields

    // "10 SYS 2062" tokenizes (via PrgConverter/BasicTokenizer) to a 15-byte stub PRG whose last
    // byte lands at memory $080D, so appended code starts at $080E = decimal 2062 - the same
    // number the stub SYS's into. This pairing is self-consistent for this codebase's exact
    // tokenizer and is pinned by Asm6502AssemblerTests.StubLine_ProducesFifteenByteStubLandingCodeAt080E;
    // if PrgConverter's byte layout ever changes, that test must fail before this constant is
    // silently wrong.
    private const string _basicStubLine = "10 SYS 2062";
    private const ushort _codeOrigin = 0x080E;

    // How often to try again when a format() text's length changes the addresses written in it.
    // Two or three times is normal.
    private const int _maxTextAttempts = 10;

    #endregion

    #region Public Methods

    /// <summary>
    /// Assembles a complete 6502 source program.
    /// </summary>
    /// <param name="source">The assembly source text.</param>
    /// <param name="standaloneOutput">
    /// When true and the source has no ".org" directive of its own, output is a raw .prg (2-byte
    /// load-address header, no BASIC loader stub) starting at <paramref name="defaultOriginAddress"/>,
    /// instead of the default auto-generated-stub behavior. An explicit ".org" in the source
    /// always wins over this, regardless of its value.
    /// </param>
    /// <param name="defaultOriginAddress">
    /// The origin to use when <paramref name="standaloneOutput"/> is true and the source has no
    /// ".org" of its own. Ignored otherwise.
    /// </param>
    /// <param name="sourcePath">The source's full path, which ".include" files are found from, or null if it was never saved.</param>
    /// <param name="readFile">Reads an included file, or null to read from disk.</param>
    /// <param name="readBinary">Reads a ".binary" file, or null to read from disk.</param>
    public AssemblyResult Assemble(
        string source, bool standaloneOutput = false, ushort defaultOriginAddress = 0xC000,
        string? sourcePath = null, AsmFileReader? readFile = null, AsmBinaryReader? readBinary = null)
    {
        var parsedLines = AsmSourceReader.Read(source, sourcePath, readFile, readBinary);

        // A format() text can hold the address of a label that comes after it, so its own length
        // can move that label. Start with every text empty, and assemble again with the texts that
        // gives until they stop changing.
        var texts = new Dictionary<AsmFormattedText, byte[]>();
        for (int attempt = 1; ; attempt++)
        {
            List<ParsedAsmLine> lines = [.. parsedLines.Select(l => AsmFormattedText.Expand(l, texts))];
            if (AssembleLines(lines, standaloneOutput, defaultOriginAddress, texts, attempt == _maxTextAttempts) is { } result) return result;
        }
    }

    #endregion

    #region Private Methods

    // Assembles parsed lines, or returns null if any format() text turned out different from the
    // one in texts, after updating it there. On the last attempt that's an error instead.
    private static AssemblyResult? AssembleLines(
        List<ParsedAsmLine> parsedLines, bool standaloneOutput, ushort defaultOriginAddress,
        Dictionary<AsmFormattedText, byte[]> texts, bool isLastAttempt)
    {
        var errors = new List<AssemblyError>();
        var warnings = FindUnusedColonlessLabels(parsedLines);

        // Pass 0: work out every constant that doesn't depend on code layout, up front, so - like a
        // label - it can be referenced before or after its declaration line, and its
        // (already-known) value can be treated exactly like a numeric literal for
        // zero-page-eligibility purposes in pass 1 below. Case-sensitive (like labels below) -
        // unlike mnemonics, which are a small fixed vocabulary, symbol names are user-chosen, and
        // conventionally case-sensitive in real 6502 assemblers so e.g. a "DELAY" constant and a
        // "delay:" label can coexist as distinct symbols.
        //
        // A constant that uses "*" or a label (e.g. "size = * - start") is resolved during pass 1
        // below, when the address counter reaches it, or straight after pass 1 if it uses a label
        // from further down. Until then it's treated as a label is: used as an address, it's
        // absolute.
        var constants = AsmConstants.FindFixed(parsedLines);
        var declaredConstants = new HashSet<string>(StringComparer.Ordinal);
        var waitingConstants = new List<(ParsedAsmLine Line, ushort Address)>();

        // Pre-pass: locate the first ".org" directive, if any. It must be the first thing in the file -
        // before any label, mnemonic, ".byte", or ".word" line - since it retargets where code is
        // placed and (unlike every other directive) changes what gets emitted at the very start
        // of the .prg: a custom origin disables the auto-generated BASIC loader stub entirely,
        // emitting a raw 2-byte load-address header instead (see the end of this method).
        // Any ".org" after that one moves the code that follows it, in pass 1.
        ushort? customOrigin = null;
        ParsedAsmLine? firstOrigin = null;
        bool codeSeen = false;
        foreach (var line in parsedLines)
        {
            if (line.Origin != null)
            {
                firstOrigin = line;
                if (codeSeen)
                    errors.Add(ErrorAt(line, "The first '.org' must appear before any code in the file."));
                else
                    customOrigin = GetOrigin(line, constants, errors);
                break;
            }

            if (line.Label != null || line.Mnemonic != null || line.ByteData != null || line.WordData != null || line.Fill != null)
                codeSeen = true;
        }

        ushort origin = customOrigin ?? (standaloneOutput ? defaultOriginAddress : _codeOrigin);

        // Case-sensitive, same reasoning as constants above.
        var labelAddresses = new Dictionary<string, ushort>(StringComparer.Ordinal);
        // Mode is null for a ".byte"/".word"/".fill" data line - kept in the same ordered list as
        // instruction lines (rather than a separate list) so pass 2 emits data and code
        // interleaved in exactly the order they appear in source, not all instructions followed
        // by all data.
        var encoded = new List<(ParsedAsmLine Line, ushort Address, AddressingMode? Mode, int FillLength)>();

        // Pass 1: assign every label's address and validate mnemonics/addressing modes. Sizing
        // never depends on a label's resolved value (see TryResolveMode), so this single forward
        // pass is enough - no iterative relaxation is needed.
        ushort address = origin;
        bool isFull = false;
        foreach (var line in parsedLines)
        {
            // A label gets the current address - on an instruction, a ".byte"/".word" data line
            // or a line of its own alike. It's recorded even when the rest of the line has an
            // error, so references to it don't add misleading "Undefined" errors of their own.
            if (line.Label != null && !line.IsOverridden)
            {
                if (constants.ContainsKey(line.Label))
                    errors.Add(ErrorAt(line, $"\"{line.Label}\" is already defined as a constant."));
                else if (!labelAddresses.TryAdd(line.Label, address))
                    errors.Add(ErrorAt(line, $"Duplicate label \"{line.Label}\"."));
            }

            if (line.Error != null)
            {
                errors.Add(ErrorAt(line, line.Error));
                continue;
            }

            if (line.Origin != null)
            {
                if (ReferenceEquals(line, firstOrigin)) continue;

                if (TryGetNextOrigin(line.Origin, address, constants, labelAddresses, out ushort moved, out string? originError))
                    (address, isFull) = (moved, false);
                else
                    errors.Add(ErrorAt(line, originError!));
                continue;
            }

            // Declares no bytes and doesn't advance the address counter.
            if (line.ConstantName != null)
            {
                if (line.IsOverridden) continue;

                if (!declaredConstants.Add(line.ConstantName))
                    errors.Add(ErrorAt(line, $"Duplicate constant \"{line.ConstantName}\"."));
                else if (!constants.ContainsKey(line.ConstantName) && !TryAddConstant(line, address, out _))
                    waitingConstants.Add((line, address));
                continue;
            }

            if (line.ByteData != null)
            {
                encoded.Add((line, address, null, 0));
                Advance(line, line.ByteData.Count);
                continue;
            }

            if (line.WordData != null)
            {
                encoded.Add((line, address, null, 0));
                Advance(line, 2 * line.WordData.Count);
                continue;
            }

            if (line.Fill != null)
            {
                if (!TryGetFillLength(line.Fill, address, constants, labelAddresses, out int fillLength, out string? fillError))
                {
                    errors.Add(ErrorAt(line, fillError!));
                    continue;
                }

                encoded.Add((line, address, null, fillLength));
                Advance(line, fillLength);
                continue;
            }

            if (line.Mnemonic == null) continue;

            if (!TryResolveMode(line, constants, out AddressingMode mode, out string? modeError))
            {
                errors.Add(ErrorAt(line, modeError!));
                continue;
            }

            encoded.Add((line, address, mode, 0));
            Advance(line, mode.InstructionLength());
        }

        // The constants that use a label from further down, now that every label is known. One can
        // depend on another, so keep going for as long as that settles any more of them.
        while (waitingConstants.RemoveAll(c => TryAddConstant(c.Line, c.Address, out _)) > 0) { }
        var valueless = waitingConstants.Select(c => c.Line.ConstantName!).ToHashSet(StringComparer.Ordinal);
        foreach (var (line, constantAddress) in waitingConstants)
        {
            TryAddConstant(line, constantAddress, out string? constantError);
            errors.Add(ErrorAt(line, AsmConstants.SymbolNames(line).FirstOrDefault(valueless.Contains) is { } cause
                ? $"\"{line.ConstantName}\" has no value, because it depends on \"{cause}\", which has none."
                : constantError!));
        }

        // Every address is known now, so see whether the format() texts were right about them.
        bool textsChanged = false;
        foreach (var (line, lineAddress, _, _) in encoded)
        {
            int textOffset = 0;
            foreach (var text in line.FormattedTexts ?? [])
            {
                byte[] assumed = texts.GetValueOrDefault(text, []);
                if (!text.TryFormat(SymbolsAt((ushort)(lineAddress + text.Index + textOffset), constants, labelAddresses), out byte[] actual, out string? textError))
                {
                    errors.Add(ErrorAt(line, textError!));
                }
                else if (!actual.AsSpan().SequenceEqual(assumed))
                {
                    texts[text] = actual;
                    textsChanged = true;
                    if (isLastAttempt)
                        errors.Add(ErrorAt(line, "The text from format() can't be worked out, because its length keeps changing the value written in it."));
                }
                textOffset += assumed.Length;
            }
        }
        if (textsChanged && !isLastAttempt) return null;

        // The program starts at its first code, which isn't always where the first ".org" is.
        if (customOrigin != null)
        {
            int first = encoded.FindIndex(e => e.Mode != null || e.FillLength > 0 || e.Line.ByteData?.Count > 0 || e.Line.WordData?.Count > 0);
            if (first >= 0) origin = encoded[first].Address;
        }

        if (errors.Count > 0)
            return new AssemblyResult { Success = false, Errors = errors, Origin = origin, HasExplicitOrigin = customOrigin != null, Labels = NamedLabels(labelAddresses), Constants = constants, ParsedLines = parsedLines, Warnings = warnings };

        // Pass 2: emit real bytes, resolving label references now that every address is known.
        var codeBytes = new List<byte>();
        var listingEntries = new List<AsmListingEntry>();
        var emittedLines = new List<ParsedAsmLine>();
        foreach (var (line, lineAddress, mode, fillLength) in encoded)
        {
            int startIndex = codeBytes.Count;

            if (mode == null)
            {
                if (line.ByteData != null)
                {
                    int dataStart = codeBytes.Count;
                    codeBytes.AddRange(line.ByteData);

                    // Fill in the entries that name a symbol, now every label's address is known.
                    // "*" is the address of the entry itself, as it is in ".word".
                    foreach (var entry in line.ByteSymbols ?? [])
                    {
                        if (!TryResolveValue(entry.SymbolName, null, entry.SymbolOffset, entry.Expression, (ushort)(lineAddress + entry.Index), constants, labelAddresses, out int symbolValue, out string? symbolError))
                        {
                            errors.Add(ErrorAt(line, symbolError!));
                            continue;
                        }

                        if (entry.Part == AsmBytePart.Whole && symbolValue is < 0 or > 0xFF)
                        {
                            errors.Add(ErrorAt(line, $"{entry.Directive} value {entry.Text} is {symbolValue} (${symbolValue:X}), which doesn't fit a byte (0-255). Use <{entry.Text} or >{entry.Text} for its low or high byte."));
                            continue;
                        }
                        if (symbolValue is < short.MinValue or > 0xFFFF)
                        {
                            errors.Add(ErrorAt(line, $"{entry.Directive} value {entry.Text} is the low or high byte of {symbolValue}, which doesn't fit 16 bits (-32768 to 65535)."));
                            continue;
                        }

                        codeBytes[dataStart + entry.Index] = (byte)AsmLineParser.ApplyBytePart(symbolValue, entry.Part);
                    }
                }
                else if (line.Fill != null)
                {
                    if (!TryGetFillValue(line.Fill, lineAddress, constants, labelAddresses, out byte fillValue, out string? fillError))
                    {
                        errors.Add(ErrorAt(line, fillError!));
                        continue;
                    }
                    codeBytes.AddRange(Enumerable.Repeat(fillValue, fillLength));
                }
                else
                {
                    foreach (var entry in line.WordData!)
                    {
                        if (!TryResolveValue(entry.SymbolName, entry.NumericValue, entry.SymbolOffset, entry.Expression, lineAddress, constants, labelAddresses, out int wordValue, out string? wordError))
                        {
                            errors.Add(ErrorAt(line, wordError!));
                            continue;
                        }
                        wordValue = AsmLineParser.ApplyBytePart(wordValue, entry.Part);

                        if (wordValue is < 0 or > 0xFFFF)
                        {
                            errors.Add(ErrorAt(line, entry.Text != null
                                ? $".word value {entry.Text} is {wordValue} (${wordValue:X}), which doesn't fit 16 bits (0-65535)."
                                : $"Value {wordValue} does not fit a 16-bit operand (0-65535)."));
                            continue;
                        }

                        codeBytes.Add((byte)(wordValue & 0xFF));
                        codeBytes.Add((byte)((wordValue >> 8) & 0xFF));
                    }
                }
            }
            else
            {
                codeBytes.Add(OpcodeTable.Modes[line.Mnemonic!][mode.Value]);
                EmitOperand(line, lineAddress, mode.Value, constants, labelAddresses, codeBytes, errors);
            }

            if (codeBytes.Count > startIndex)
            {
                emittedLines.Add(line);
                listingEntries.Add(new AsmListingEntry(line.LineNumber, lineAddress, codeBytes.GetRange(startIndex, codeBytes.Count - startIndex), line.SourceFile));
            }
        }

        if (errors.Count > 0)
            return new AssemblyResult { Success = false, Errors = errors, Origin = origin, HasExplicitOrigin = customOrigin != null, Labels = NamedLabels(labelAddresses), Constants = constants, ParsedLines = parsedLines, Warnings = warnings };

        byte[] prgBytes;
        bool hasOverlap = false;
        if (customOrigin != null || standaloneOutput)
        {
            // A .prg is one block of memory, so it runs from the lowest address used to the
            // highest, with zeros in any gaps.
            int start = listingEntries.Count > 0 ? listingEntries.Min(e => e.Address) : origin;
            int end = listingEntries.Count > 0 ? listingEntries.Max(e => e.Address + e.Bytes.Count) : origin;
            prgBytes = new byte[2 + end - start];
            prgBytes[0] = (byte)(start & 0xFF);
            prgBytes[1] = (byte)(start >> 8);

            var used = new bool[end - start];
            foreach (var (entry, line) in listingEntries.Zip(emittedLines))
            {
                int position = entry.Address - start;
                if (used.AsSpan(position, entry.Bytes.Count).Contains(true))
                {
                    // One warning is enough: when two blocks overlap, most of their lines do.
                    if (!hasOverlap) warnings.Add(ErrorAt(line, $"This replaces code or data already at ${entry.Address:X4}, because two blocks overlap."));
                    hasOverlap = true;
                }
                for (int i = 0; i < entry.Bytes.Count; i++)
                {
                    prgBytes[2 + position + i] = entry.Bytes[i];
                    used[position + i] = true;
                }
            }
        }
        else
        {
            byte[] stub = new PrgConverter().ConvertToPrg(_basicStubLine);
            prgBytes = [.. stub, .. codeBytes];
        }

        return new AssemblyResult
        {
            Success = true, PrgBytes = prgBytes, Origin = origin, HasExplicitOrigin = customOrigin != null,
            Labels = NamedLabels(labelAddresses), Constants = constants, ListingEntries = listingEntries, ParsedLines = parsedLines,
            Warnings = warnings,
        };

        // Moves the address past a line's bytes. The last byte of memory can be used, but nothing after it.
        void Advance(ParsedAsmLine line, int length)
        {
            if (length == 0) return;
            if (isFull || address + length > 0x10000)
            {
                errors.Add(ErrorAt(line, "This goes past the end of memory ($FFFF)."));
                (address, isFull) = (0, false);
                return;
            }
            isFull = address + length == 0x10000;
            address = unchecked((ushort)(address + length));
        }

        // Works out a constant that depends on code layout, if everything it uses is known by now.
        bool TryAddConstant(ParsedAsmLine line, ushort constantAddress, out string? error)
        {
            if (labelAddresses.ContainsKey(line.ConstantName!))
            {
                error = $"\"{line.ConstantName}\" is already defined as a label.";
                return false;
            }

            if (!AsmConstants.TryEvaluate(line, SymbolsAt(constantAddress, constants, labelAddresses), out int value, out error)) return false;
            constants.Add(line.ConstantName!, value);
            return true;
        }
    }

    private static AssemblyError ErrorAt(ParsedAsmLine line, string message) =>
        new(line.LineNumber, message, line.SourceFile, line.MainLineNumber);

    // A three-letter label written without a colon looks exactly like a mistyped mnemonic in
    // column 1 ("RST" for "RTS" becomes a label, silently, and the instruction is lost) - so one
    // that nothing refers to gets a warning. A label with a colon is deliberate, and so is a
    // longer name; both are often unused on purpose, as in a library's entry points.
    private static List<AssemblyError> FindUnusedColonlessLabels(IReadOnlyList<ParsedAsmLine> lines)
    {
        var referenced = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in lines)
        {
            if (line.SymbolName != null) referenced.Add(line.SymbolName);
            if (line.OffsetSymbolName != null) referenced.Add(line.OffsetSymbolName);
            foreach (var entry in line.WordData ?? [])
                if (entry.SymbolName != null) referenced.Add(entry.SymbolName);
            foreach (var entry in line.ByteSymbols ?? [])
                if (entry.SymbolName != null) referenced.Add(entry.SymbolName);
            foreach (string name in ExpressionSymbols(line))
                referenced.Add(name);
        }

        var warnings = new List<AssemblyError>();
        foreach (var line in lines)
        {
            if (line.LabelHasNoColon && line.Label is { Length: 3 } && line.Label.All(char.IsAsciiLetter) && !referenced.Contains(line.Label))
            {
                string hint = line.Mnemonic == null && line.ByteData == null && line.WordData == null && line.Fill == null
                    ? $" If \"{line.Label}\" was meant to be an instruction, check its spelling."
                    : string.Empty;
                warnings.Add(ErrorAt(line, $"Label \"{line.Label}\" is never used.{hint}"));
            }
        }
        return warnings;
    }

    /// <summary>
    /// The names of the symbols used in any <see cref="AsmExpression"/> on a line.
    /// </summary>
    /// <param name="line">The parsed line.</param>
    internal static IEnumerable<string> ExpressionSymbols(ParsedAsmLine line) =>
        new[] { line.Expression, line.Origin, line.Fill?.Count, line.Fill?.Value, line.Condition, line.Binary?.Offset, line.Binary?.Length }
            .Concat((line.FormattedTexts ?? []).SelectMany(t => t.Arguments))
            .Concat((line.WordData ?? []).Select(e => e.Expression))
            .Concat((line.ByteSymbols ?? []).Select(e => e.Expression))
            .SelectMany(e => e?.SymbolNames ?? []);

    // Supplies the value of any symbol, with "*" as the given address.
    private static AsmSymbolResolver SymbolsAt(
        ushort address, IReadOnlyDictionary<string, int> constants, IReadOnlyDictionary<string, ushort> labelAddresses) =>
        (string name, out int value, out string? error) =>
            TryResolveValue(name, null, 0, null, address, constants, labelAddresses, out value, out error);

    // The address an ".org" or "* =" asks for, or 0 after reporting why it isn't one.
    private static ushort GetOrigin(ParsedAsmLine line, IReadOnlyDictionary<string, int> constants, List<AssemblyError> errors)
    {
        if (!line.Origin!.TryEvaluate(Resolve, out int value, out string? error))
        {
            errors.Add(ErrorAt(line, error!));
            return 0;
        }
        if (value is < 0 or > 0xFFFF)
        {
            errors.Add(ErrorAt(line, $"The start address {line.Origin.Text} is {value}, which does not fit a 16-bit address (0-65535)."));
            return 0;
        }
        return (ushort)value;

        bool Resolve(string name, out int constant, out string? resolveError)
        {
            resolveError = null;
            if (constants.TryGetValue(name, out constant)) return true;

            resolveError = $"The start address can only use numbers and constants, and \"{name}\" isn't a constant with a known number value.";
            return false;
        }
    }

    // The address that an ".org" after the first one moves to. The labels after it depend on it, so
    // like a ".fill" count it can only use what's already known at that point.
    private static bool TryGetNextOrigin(
        AsmExpression expression, ushort address, IReadOnlyDictionary<string, int> constants,
        IReadOnlyDictionary<string, ushort> labelAddresses, out ushort origin, out string? error)
    {
        origin = 0;
        if (!expression.TryEvaluate(Resolve, out long value, out error)) return false;
        if (value is < 0 or > 0xFFFF)
        {
            error = $"The address {expression.Text} is {value}, which does not fit a 16-bit address (0-65535).";
            return false;
        }

        origin = (ushort)value;
        return true;

        bool Resolve(string name, out int symbolValue, out string? resolveError)
        {
            if (TryResolveValue(name, null, 0, null, address, constants, labelAddresses, out symbolValue, out resolveError)) return true;

            string shown = AsmSourceReader.IsAnonymousName(name) ? name[..1] : name;
            resolveError = $"\"{shown}\" isn't defined before this line, so this address can't be worked out.";
            return false;
        }
    }

    // Works out how many bytes a ".fill" emits. Every address after it depends on this, so it can
    // only use what's already known in pass 1: constants, "*", and labels from earlier lines.
    private static bool TryGetFillLength(
        AsmFill fill, ushort address, IReadOnlyDictionary<string, int> constants,
        IReadOnlyDictionary<string, ushort> labelAddresses, out int length, out string? error)
    {
        length = 0;
        if (!fill.Count.TryEvaluate(Resolve, out long count, out error)) return false;

        if (count < 0)
        {
            error = $"'.fill' count {fill.Count.Text} is {count}, but it can't be negative.";
            return false;
        }
        if (address + count > 0x10000)
        {
            error = $"'.fill' count {fill.Count.Text} is {count}, which goes past the end of memory ($FFFF).";
            return false;
        }

        length = (int)count;
        return true;

        bool Resolve(string name, out int value, out string? resolveError)
        {
            if (TryResolveValue(name, null, 0, null, address, constants, labelAddresses, out value, out resolveError)) return true;

            string shown = AsmSourceReader.IsAnonymousName(name) ? name[..1] : name;
            resolveError = $"\"{shown}\" isn't defined before this line, so the size of '.fill' can't be worked out.";
            return false;
        }
    }

    // Works out the byte a ".fill" repeats. This runs in pass 2, so it can use any symbol.
    private static bool TryGetFillValue(
        AsmFill fill, ushort address, IReadOnlyDictionary<string, int> constants,
        IReadOnlyDictionary<string, ushort> labelAddresses, out byte value, out string? error)
    {
        value = 0;
        error = null;
        if (fill.Value == null) return true;

        if (!fill.Value.TryEvaluate(SymbolsAt(address, constants, labelAddresses), out long whole, out error)) return false;
        if (whole is < 0 or > 0xFF)
        {
            error = $"'.fill' value {fill.Value.Text} is {whole}, which doesn't fit a byte (0-255).";
            return false;
        }

        value = (byte)whole;
        return true;
    }

    // Anonymous "+" and "-" labels have only internal names, which mean nothing outside this class.
    private static Dictionary<string, ushort> NamedLabels(Dictionary<string, ushort> labels) =>
        labels.Where(l => !AsmSourceReader.IsAnonymousName(l.Key)).ToDictionary(StringComparer.Ordinal);

    // Resolves a parsed line's operand shape into a concrete addressing mode, validating it
    // against the mnemonic's legal modes. A bare literal - or a reference to a known constant,
    // whose value (unlike a label's) is already known at this point regardless of code layout -
    // that fits a zero-page byte prefers the zero-page mode (if the mnemonic supports it); a
    // label reference always assembles absolute, even when its resolved address would fit in
    // zero page - see AsmLineParser's OperandForm doc comment for why this is deliberate.
    //
    // An explicit size override ("@w"/"a:" absolute, "@b"/"z:" zero page) replaces that choice.
    // Like everything else here it fixes the instruction's size now, in pass 1, without needing
    // any label's address, so labels keep the same addresses in both passes. A zero-page
    // override on a label reference is range-checked in pass 2, once the label's address is known.
    private static bool TryResolveMode(ParsedAsmLine line, IReadOnlyDictionary<string, int> constants, out AddressingMode mode, out string? error)
    {
        mode = default;
        error = null;

        if (!OpcodeTable.Modes.TryGetValue(line.Mnemonic!, out var legalModes))
        {
            error = $"Unknown mnemonic \"{line.Mnemonic}\".";
            return false;
        }

        switch (line.Form)
        {
            case OperandForm.None:
                // ASL/LSR/ROL/ROR have no Implied form - only Accumulator and memory modes - but
                // many real-world sources (Merlin among them) write these with no operand at all
                // to mean the accumulator, same as writing "A" explicitly. Falling back to
                // Accumulator here when Implied isn't legal covers that convention; any other
                // mnemonic that genuinely needs a real operand still fails the legalModes check
                // below with today's same clear error.
                mode = legalModes.ContainsKey(AddressingMode.Implied) ? AddressingMode.Implied : AddressingMode.Accumulator;
                break;
            case OperandForm.Accumulator:
                mode = AddressingMode.Accumulator;
                break;
            case OperandForm.Immediate:
            case OperandForm.ImmediateLowByte:
            case OperandForm.ImmediateHighByte:
                mode = AddressingMode.Immediate;
                break;
            case OperandForm.IndirectX:
                mode = AddressingMode.IndirectX;
                break;
            case OperandForm.IndirectY:
                mode = AddressingMode.IndirectY;
                break;
            case OperandForm.IndirectAbsolute:
                mode = AddressingMode.Indirect;
                break;

            case OperandForm.Address:
            case OperandForm.AddressX:
            case OperandForm.AddressY:
                if (legalModes.ContainsKey(AddressingMode.Relative))
                {
                    if (line.SizeOverride != AddressSizeOverride.None)
                    {
                        error = $"\"{line.SizeOverrideText}\" can't be used with a branch; {line.Mnemonic!.ToUpperInvariant()} always takes a relative offset.";
                        return false;
                    }
                    if (line.Form != OperandForm.Address)
                    {
                        error = "Branch operand cannot be indexed.";
                        return false;
                    }
                    mode = AddressingMode.Relative;
                    break;
                }

                (AddressingMode zp, AddressingMode abs) = line.Form switch
                {
                    OperandForm.AddressX => (AddressingMode.ZeroPageX, AddressingMode.AbsoluteX),
                    OperandForm.AddressY => (AddressingMode.ZeroPageY, AddressingMode.AbsoluteY),
                    _ => (AddressingMode.ZeroPage, AddressingMode.Absolute),
                };

                // A known constant's value (plus any "+N" offset) is substituted here exactly
                // like a literal; only an unresolved label reference (not yet a known value) is
                // forced absolute.
                bool isDeferredLabel = line.Expression != null
                    ? !line.Expression.SymbolNames.All(constants.ContainsKey)
                    : line.SymbolName != null && !constants.ContainsKey(line.SymbolName);
                int? effectiveValue = line.SymbolName != null && constants.TryGetValue(line.SymbolName, out int constValue)
                    ? AsmLineParser.ApplyBytePart(constValue + line.SymbolOffset, line.OperandPart)
                    : line.NumericValue;
                if (line.Expression != null && !isDeferredLabel)
                {
                    if (!line.Expression.TryEvaluate((string name, out int v, out string? e) => { e = null; return constants.TryGetValue(name, out v); }, out int result, out error))
                        return false;
                    effectiveValue = AsmLineParser.ApplyBytePart(result, line.OperandPart);
                }

                if (line.SizeOverride == AddressSizeOverride.Absolute)
                {
                    if (!legalModes.ContainsKey(abs))
                    {
                        error = $"{line.Mnemonic!.ToUpperInvariant()} has no {DescribeMode(abs)} form, so \"{line.SizeOverrideText}\" can't be used here.";
                        return false;
                    }
                    mode = abs;
                    break;
                }

                if (line.SizeOverride == AddressSizeOverride.ZeroPage)
                {
                    if (!legalModes.ContainsKey(zp))
                    {
                        error = $"{line.Mnemonic!.ToUpperInvariant()} has no {DescribeMode(zp)} form, so \"{line.SizeOverrideText}\" can't be used here.";
                        return false;
                    }
                    if (!isDeferredLabel && effectiveValue is not (>= 0 and <= 0xFF))
                    {
                        error = $"Value ${effectiveValue:X} doesn't fit zero page ($00-$FF), which \"{line.SizeOverrideText}\" asks for.";
                        return false;
                    }
                    mode = zp;
                    break;
                }

                // A literal written with more than 2 hex digits (e.g. "$00F0") explicitly asks for
                // an absolute operand even though the value itself would fit zero-page - without
                // this, a disassembly listing's absolute-mode instructions targeting low memory
                // (a common, legitimate pattern - Asm6502Disassembler always emits 4-digit operands
                // for them) would silently narrow to zero-page on reassembly, shrinking that
                // instruction by a byte and shifting every address after it, eventually breaking
                // unrelated branches elsewhere in the file once enough drift accumulates.
                bool zeroPageEligible = !isDeferredLabel
                    && !line.OperandIsWideHexLiteral
                    && effectiveValue is >= 0 and <= 0xFF
                    && legalModes.ContainsKey(zp);
                mode = zeroPageEligible ? zp : abs;
                break;

            default:
                error = "Malformed operand.";
                return false;
        }

        if (!legalModes.ContainsKey(mode))
        {
            error = $"Addressing mode {mode} is not valid for {line.Mnemonic}.";
            return false;
        }

        return true;
    }

    // How an address mode reads in an error message, e.g. "zero page,Y".
    private static string DescribeMode(AddressingMode mode) => mode switch
    {
        AddressingMode.ZeroPage => "zero page",
        AddressingMode.ZeroPageX => "zero page,X",
        AddressingMode.ZeroPageY => "zero page,Y",
        AddressingMode.Absolute => "absolute",
        AddressingMode.AbsoluteX => "absolute,X",
        AddressingMode.AbsoluteY => "absolute,Y",
        _ => mode.ToString(),
    };

    // Emits the operand byte(s) for an already-resolved addressing mode, appending directly to
    // codeBytes and recording any resolution/range error onto errors rather than throwing -
    // Assemble() collects every problem across the whole program before failing.
    private static void EmitOperand(
        ParsedAsmLine line, ushort lineAddress, AddressingMode mode, IReadOnlyDictionary<string, int> constants,
        IReadOnlyDictionary<string, ushort> labelAddresses, List<byte> codeBytes, List<AssemblyError> errors)
    {
        switch (mode)
        {
            case AddressingMode.Implied:
            case AddressingMode.Accumulator:
                return;

            case AddressingMode.Relative:
                if (!TryResolveValue(line.SymbolName, line.NumericValue, line.SymbolOffset, line.Expression, lineAddress, constants, labelAddresses, out int target, out string? targetError))
                {
                    errors.Add(ErrorAt(line, targetError!));
                    return;
                }
                target = AsmLineParser.ApplyBytePart(target, line.OperandPart);

                int offset = target - (lineAddress + 2);
                if (offset is < -128 or > 127)
                {
                    errors.Add(ErrorAt(line, $"Branch target out of range (offset {offset}) - must be within -128..127 of the instruction following the branch."));
                    return;
                }

                codeBytes.Add(unchecked((byte)(sbyte)offset));
                return;

            case AddressingMode.Immediate:
                if (!TryResolveValue(line.SymbolName, line.NumericValue, line.SymbolOffset, line.Expression, lineAddress, constants, labelAddresses, out int immValue, out string? immError))
                {
                    errors.Add(ErrorAt(line, immError!));
                    return;
                }

                // "#<expr"/"#>expr" take the low/high byte of a (possibly 16-bit) resolved value -
                // masking always yields a valid byte, so the range check below only applies to a
                // plain "#expr" immediate, which must already fit in a byte on its own.
                int maskedValue = line.Form switch
                {
                    OperandForm.ImmediateLowByte => immValue & 0xFF,
                    OperandForm.ImmediateHighByte => (immValue >> 8) & 0xFF,
                    _ => immValue,
                };

                // As in 64tass, a small negative number is stored as its two's complement byte.
                if (line.Form == OperandForm.Immediate && maskedValue is < -128 or > 0xFF)
                {
                    errors.Add(ErrorAt(line, $"Value {maskedValue} does not fit an 8-bit operand (0-255)."));
                    return;
                }

                codeBytes.Add(unchecked((byte)maskedValue));
                return;

            case AddressingMode.ZeroPage:
            case AddressingMode.ZeroPageX:
            case AddressingMode.ZeroPageY:
            case AddressingMode.IndirectX:
            case AddressingMode.IndirectY:
                if (!TryResolveValue(line.SymbolName, line.NumericValue, line.SymbolOffset, line.Expression, lineAddress, constants, labelAddresses, out int byteValue, out string? byteError))
                {
                    errors.Add(ErrorAt(line, byteError!));
                    return;
                }
                byteValue = AsmLineParser.ApplyBytePart(byteValue, line.OperandPart);

                if (byteValue is < 0 or > 0xFF)
                {
                    errors.Add(ErrorAt(line, $"Value {byteValue} does not fit an 8-bit operand (0-255)."));
                    return;
                }

                codeBytes.Add((byte)byteValue);
                return;

            case AddressingMode.Absolute:
            case AddressingMode.AbsoluteX:
            case AddressingMode.AbsoluteY:
            case AddressingMode.Indirect:
                if (!TryResolveValue(line.SymbolName, line.NumericValue, line.SymbolOffset, line.Expression, lineAddress, constants, labelAddresses, out int wordValue, out string? wordError))
                {
                    errors.Add(ErrorAt(line, wordError!));
                    return;
                }
                wordValue = AsmLineParser.ApplyBytePart(wordValue, line.OperandPart);

                if (wordValue is < 0 or > 0xFFFF)
                {
                    errors.Add(ErrorAt(line, $"Value {wordValue} does not fit a 16-bit operand (0-65535)."));
                    return;
                }

                codeBytes.Add((byte)(wordValue & 0xFF));
                codeBytes.Add((byte)((wordValue >> 8) & 0xFF));
                return;
        }
    }

    // Resolves an operand (an instruction's, or a ".word" entry's) to its final numeric value -
    // the literal itself, a known constant's value, a label's address looked up now that every
    // label from pass 1 is known, or - for the reserved symbol "*" (see AsmLineParser.TryParseValue) -
    // currentAddress, the address of the instruction/".word" entry being resolved right now (e.g.
    // "JMP *", a common self-loop idiom). Any "+N"/"-N" offset (e.g. the "+1" in "msgptr+1") is
    // added on top of a symbol's resolved value here; for a plain numeric literal, an offset was
    // already folded into numericValue during parsing. Takes the operand's fields directly
    // (rather than a whole ParsedAsmLine) so both instruction operands and ".word" entries
    // (AsmWordEntry) can share this exact resolution logic.
    private static bool TryResolveValue(
        string? symbolName, int? numericValue, int symbolOffset, AsmExpression? expression, ushort currentAddress,
        IReadOnlyDictionary<string, int> constants, IReadOnlyDictionary<string, ushort> labelAddresses,
        out int value, out string? error)
    {
        if (expression != null)
            return expression.TryEvaluate(SymbolsAt(currentAddress, constants, labelAddresses), out value, out error);

        error = null;

        if (symbolName == "*")
        {
            value = currentAddress + symbolOffset;
            return true;
        }

        if (symbolName != null)
        {
            if (constants.TryGetValue(symbolName, out int constValue))
            {
                value = constValue + symbolOffset;
                return true;
            }

            if (!labelAddresses.TryGetValue(symbolName, out ushort labelAddress))
            {
                value = 0;
                error = $"Undefined label \"{symbolName}\".";
                return false;
            }

            value = labelAddress + symbolOffset;
            return true;
        }

        value = numericValue ?? 0;
        return true;
    }

    #endregion
}
