// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using ReadyCode.Assembler;

namespace ReadyCode.Diagnostics;

/// <summary>
/// What role a symbol plays at a particular <see cref="AsmSymbolOccurrence"/>.
/// </summary>
public enum AsmSymbolKind
{
    /// <summary>The line where a label is defined (before the colon).</summary>
    LabelDefinition,

    /// <summary>The line where a "NAME = value" constant is declared.</summary>
    ConstantDefinition,

    /// <summary>A line that references the symbol as an operand or ".word" entry.</summary>
    Reference,
}

/// <summary>
/// A single occurrence of a label or constant name at a specific source line.
/// </summary>
/// <param name="Name">The symbol's name.</param>
/// <param name="LineNumber">The 1-based source line the occurrence is on.</param>
/// <param name="Kind">What role the symbol plays at this occurrence.</param>
/// <param name="SourceFile">The full path of the included file it is in, or null for the main file.</param>
public readonly record struct AsmSymbolOccurrence(string Name, int LineNumber, AsmSymbolKind Kind, string? SourceFile = null);

/// <summary>
/// Scans 6502 assembly source for every label/constant definition and reference, by line. Reuses
/// <see cref="AsmLineParser"/> directly (rather than re-matching its regexes independently) so
/// there is exactly one source of truth for what counts as a symbol.
/// </summary>
public static class AsmSymbolIndex
{
    #region Public Methods

    /// <summary>
    /// Analyzes the given assembly source and returns every label/constant definition and
    /// reference found, in source order.
    /// </summary>
    /// <param name="source">The full assembly source to analyze.</param>
    public static IReadOnlyList<AsmSymbolOccurrence> Analyze(string source) => Analyze(AsmSourceReader.Read(source));

    /// <summary>
    /// Analyzes already-parsed assembly source (e.g. <see cref="AssemblyResult.ParsedLines"/>,
    /// from a caller that has already run <see cref="Asm6502Assembler.Assemble"/> and would
    /// otherwise re-parse the exact same source a second time just to index it) and returns every
    /// label/constant definition and reference found, in source order.
    /// </summary>
    /// <param name="parsedLines">The already-parsed source lines, in source order.</param>
    public static IReadOnlyList<AsmSymbolOccurrence> Analyze(IReadOnlyList<ParsedAsmLine> parsedLines)
    {
        var occurrences = new List<AsmSymbolOccurrence>();

        foreach (var line in parsedLines)
        {
            // A ".weak" default that a normal definition replaces isn't where the symbol's value
            // comes from, so it's listed as another occurrence rather than a second definition.
            if (line.Label != null)
                occurrences.Add(new AsmSymbolOccurrence(line.Label, line.LineNumber, line.IsOverridden ? AsmSymbolKind.Reference : AsmSymbolKind.LabelDefinition, line.SourceFile));

            if (line.ConstantName != null)
                occurrences.Add(new AsmSymbolOccurrence(line.ConstantName, line.LineNumber, line.IsOverridden ? AsmSymbolKind.Reference : AsmSymbolKind.ConstantDefinition, line.SourceFile));

            // "*" (the current-address pseudo-symbol - see AsmLineParser.TryParseValue) isn't a
            // real symbol, so it's excluded here in every position it can appear: an operand/
            // ".word" entry's SymbolName, and a constant's OffsetSymbolName (e.g. the "start" in
            // "size = * - start", where "start" - unlike "*" - is a real reference worth indexing).
            if (line.SymbolName != null && line.SymbolName != "*")
                occurrences.Add(new AsmSymbolOccurrence(line.SymbolName, line.LineNumber, AsmSymbolKind.Reference, line.SourceFile));

            if (line.OffsetSymbolName != null && line.OffsetSymbolName != "*")
                occurrences.Add(new AsmSymbolOccurrence(line.OffsetSymbolName, line.LineNumber, AsmSymbolKind.Reference, line.SourceFile));

            if (line.WordData != null)
                foreach (var entry in line.WordData)
                    if (entry.SymbolName != null && entry.SymbolName != "*")
                        occurrences.Add(new AsmSymbolOccurrence(entry.SymbolName, line.LineNumber, AsmSymbolKind.Reference, line.SourceFile));

            if (line.ByteSymbols != null)
                foreach (var entry in line.ByteSymbols)
                    if (entry.SymbolName != null && entry.SymbolName != "*")
                        occurrences.Add(new AsmSymbolOccurrence(entry.SymbolName, line.LineNumber, AsmSymbolKind.Reference, line.SourceFile));

            foreach (string name in Asm6502Assembler.ExpressionSymbols(line))
                if (name != "*")
                    occurrences.Add(new AsmSymbolOccurrence(name, line.LineNumber, AsmSymbolKind.Reference, line.SourceFile));
        }

        // Anonymous "+" and "-" labels have no name to list.
        occurrences.RemoveAll(o => AsmSourceReader.IsAnonymousName(o.Name));
        return occurrences;
    }

    /// <summary>
    /// Returns the full name of a symbol as written on a line. It only differs for a "_name" that's
    /// defined under several labels: "_loop" may stand for "clear._loop".
    /// </summary>
    /// <param name="parsedLines">The parsed source lines.</param>
    /// <param name="lineNumber">The 1-based line of the main file that the name is on.</param>
    /// <param name="name">The name as written.</param>
    public static string FullNameAt(IReadOnlyList<ParsedAsmLine> parsedLines, int lineNumber, string name)
    {
        if (!name.StartsWith('_')) return name;

        var line = parsedLines.Where(l => l.LineNumber == lineNumber && l.SourceFile == null).Take(1).ToList();
        return Analyze(line).FirstOrDefault(o => o.Name.EndsWith("." + name, StringComparison.Ordinal)).Name ?? name;
    }

    #endregion
}
