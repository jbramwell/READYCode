// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Globalization;
using System.Text;

namespace ReadyCode.Assembler;

/// <summary>
/// A <c>format("%d", start)</c> entry in a ".byte", ".text" or ".null" list: text with numbers
/// written into it. Its length depends on the numbers, so it has no bytes in
/// <see cref="ParsedAsmLine.ByteData"/> until <see cref="Expand"/> puts them there.
/// </summary>
public sealed class AsmFormattedText
{
    #region Private Fields

    // The longest number width allowed, so that a typing mistake can't ask for a huge text.
    private const int _maxWidth = 255;

    private readonly List<Piece> _pieces;
    private readonly AsmTextEncoding _encoding;

    #endregion

    #region Constructors

    private AsmFormattedText(int index, List<Piece> pieces, IReadOnlyList<AsmExpression> arguments, AsmTextEncoding encoding)
    {
        Index = index;
        _pieces = pieces;
        Arguments = arguments;
        _encoding = encoding;
    }

    #endregion

    #region Public Properties

    /// <summary>
    /// Gets where the text goes: its position in the line's bytes, not counting any other formatted text.
    /// </summary>
    public int Index { get; }

    /// <summary>
    /// Gets the values to write into the text, in order.
    /// </summary>
    public IReadOnlyList<AsmExpression> Arguments { get; }

    #endregion

    #region Public Methods

    /// <summary>
    /// Whether an entry in a data list is a call to format().
    /// </summary>
    /// <param name="entry">The entry's text.</param>
    public static bool IsCall(string entry) =>
        entry.StartsWith("format", StringComparison.Ordinal) && entry[6..].TrimStart().StartsWith('(');

    /// <summary>
    /// Parses a call to format().
    /// </summary>
    /// <param name="entry">The entry's text, for which <see cref="IsCall"/> is true.</param>
    /// <param name="index">The value for <see cref="Index"/>.</param>
    /// <param name="encoding">How the text's characters are converted to bytes.</param>
    /// <param name="text">The parsed text, or null if it is malformed.</param>
    /// <param name="error">What is wrong with it, when this returns false.</param>
    /// <returns>Whether the entry is valid.</returns>
    public static bool TryParse(string entry, int index, AsmTextEncoding encoding, out AsmFormattedText? text, out string? error)
    {
        text = null;

        string inside = entry[(entry.IndexOf('(') + 1)..].Trim();
        int quoteEnd = inside.StartsWith('"') ? inside.IndexOf('"', 1) : -1;
        if (!inside.EndsWith(')') || quoteEnd < 0)
        {
            error = $"\"{entry}\" isn't valid. Write it like format(\"%d\", value).";
            return false;
        }

        if (!TryParsePieces(inside[1..quoteEnd], encoding, out List<Piece> pieces, out error)) return false;

        string rest = inside[(quoteEnd + 1)..^1].Trim();
        var arguments = new List<AsmExpression>();
        if (rest.Length > 0)
        {
            if (rest[0] != ',')
            {
                error = $"Expected ',' after the text in \"{entry}\".";
                return false;
            }
            foreach (string argument in AsmLineParser.SplitList(rest[1..]))
            {
                if (!AsmExpression.TryParse(argument, out AsmExpression? value, out error)) return false;
                arguments.Add(value!);
            }
        }

        int needed = pieces.Count(p => p.Conversion != null);
        if (arguments.Count != needed)
        {
            error = $"\"{entry}\" has {needed} place(s) for a number, but {arguments.Count} value(s).";
            return false;
        }

        text = new AsmFormattedText(index, pieces, arguments, encoding);
        return true;
    }

    /// <summary>
    /// Works out the text's bytes.
    /// </summary>
    /// <param name="resolver">Supplies the value of each symbol.</param>
    /// <param name="bytes">The bytes.</param>
    /// <param name="error">Why there are none, when this returns false.</param>
    /// <returns>Whether every value is known.</returns>
    public bool TryFormat(AsmSymbolResolver resolver, out byte[] bytes, out string? error)
    {
        bytes = [];
        error = null;

        var result = new StringBuilder();
        int next = 0;
        foreach (var piece in _pieces)
        {
            if (piece.Conversion == null)
            {
                result.Append(piece.Text);
                continue;
            }
            if (!Arguments[next++].TryEvaluate(resolver, out long value, out error)) return false;
            result.Append(Format(piece, value));
        }

        bytes = [.. result.ToString().Select(c => AsmTextEncoder.Encode(c, _encoding))];
        return true;
    }

    /// <summary>
    /// Returns a copy of the text with the symbols in its values renamed.
    /// </summary>
    /// <param name="rename">Returns the new name for each symbol name.</param>
    public AsmFormattedText RenameSymbols(Func<string, string> rename) =>
        new(Index, _pieces, [.. Arguments.Select(a => a.RenameSymbols(rename))], _encoding);

    /// <summary>
    /// Returns a line with its formatted texts put into its <see cref="ParsedAsmLine.ByteData"/>.
    /// </summary>
    /// <param name="line">The line, as parsed.</param>
    /// <param name="texts">The bytes of each formatted text. One that's missing counts as empty.</param>
    public static ParsedAsmLine Expand(ParsedAsmLine line, IReadOnlyDictionary<AsmFormattedText, byte[]> texts)
    {
        if (line.FormattedTexts == null) return line;

        List<byte> bytes = [.. line.ByteData!];
        List<AsmByteSymbol> symbols = [.. line.ByteSymbols ?? []];

        // From the last to the first, so the earlier ones' positions stay right.
        foreach (var text in line.FormattedTexts.Reverse())
        {
            byte[] inserted = texts.GetValueOrDefault(text, []);
            bytes.InsertRange(text.Index, inserted);
            for (int i = 0; i < symbols.Count; i++)
                if (symbols[i].Index >= text.Index) symbols[i] = symbols[i] with { Index = symbols[i].Index + inserted.Length };
        }
        return line with { ByteData = bytes, ByteSymbols = symbols };
    }

    #endregion

    #region Private Methods

    // Splits text such as "SYS %d" into plain text and places for a number. A place is "%", then
    // optionally "-" (align left) or "0" (fill with zeros) and a width, then d, x, X or b.
    private static bool TryParsePieces(string format, AsmTextEncoding encoding, out List<Piece> pieces, out string? error)
    {
        pieces = [];
        error = null;

        for (int i = 0; i < format.Length; i++)
        {
            if (format[i] != '%')
            {
                if (!AsmTextEncoder.TryEncode(format[i], encoding, out _))
                {
                    error = $"The character '{format[i]}' (U+{(int)format[i]:X4}) has no PETSCII equivalent.";
                    return false;
                }
                pieces.Add(new Piece(format[i].ToString()));
                continue;
            }

            int start = i++;
            bool isLeft = i < format.Length && format[i] == '-';
            bool isZero = i < format.Length && format[i] == '0';
            if (isLeft || isZero) i++;

            int widthStart = i;
            while (i < format.Length && char.IsAsciiDigit(format[i])) i++;
            string digits = format[widthStart..i];
            int width = 0;
            if (digits.Length > 0 && (!int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out width) || width > _maxWidth))
            {
                error = $"The width {digits} is too large; the most is {_maxWidth}.";
                return false;
            }

            char conversion = i < format.Length ? format[i] : '\0';
            if (conversion == '%' && i == start + 1)
            {
                pieces.Add(new Piece("%"));
            }
            else if (conversion is 'd' or 'x' or 'X' or 'b')
            {
                pieces.Add(new Piece(string.Empty, conversion, width, isLeft, isZero));
            }
            else
            {
                error = $"\"{format[start..Math.Min(i + 1, format.Length)]}\" isn't supported. Use %d (decimal), %x or %X (hex), %b (binary), or %% for a percent sign.";
                return false;
            }
        }
        return true;
    }

    private static string Format(Piece piece, long value)
    {
        string sign = value < 0 ? "-" : string.Empty;
        ulong size = value < 0 ? (ulong)-value : (ulong)value;
        string digits = size.ToString(piece.Conversion switch { 'x' => "x", 'X' => "X", 'b' => "B", _ => "D" }, CultureInfo.InvariantCulture);

        if (piece.IsZeroFilled) return sign + digits.PadLeft(piece.Width - sign.Length, '0');
        return piece.IsLeftAligned ? (sign + digits).PadRight(piece.Width) : (sign + digits).PadLeft(piece.Width);
    }

    #endregion

    #region Private Types

    // Plain text, or a place for a number if Conversion is set.
    private sealed record Piece(string Text, char? Conversion = null, int Width = 0, bool IsLeftAligned = false, bool IsZeroFilled = false);

    #endregion
}
