// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace ReadyCode.Assembler;

/// <summary>
/// Works out the values of "NAME = value" constants.
/// </summary>
internal static class AsmConstants
{
    #region Public Methods

    /// <summary>
    /// Finds every constant whose value doesn't depend on where the code is: a number, or anything
    /// calculated from such constants, whichever order they're declared in. The rest, which use a
    /// label or "*", are left out. If a name is declared twice, the first declaration counts.
    /// </summary>
    /// <param name="lines">The parsed lines of the whole program.</param>
    public static Dictionary<string, int> FindFixed(IEnumerable<ParsedAsmLine> lines)
    {
        var values = new Dictionary<string, int>(StringComparer.Ordinal);
        var waiting = Declarations(lines).DistinctBy(l => l.ConstantName).ToList();

        // Each round works out those whose own constants were found by the round before.
        int before;
        do
        {
            before = waiting.Count;
            waiting.RemoveAll(line =>
            {
                if (line.Error != null || !TryEvaluate(line, Resolve, out int value, out _)) return false;
                values[line.ConstantName!] = value;
                return true;
            });
        }
        while (waiting.Count > 0 && waiting.Count < before);
        return values;

        bool Resolve(string name, out int value, out string? error)
        {
            error = null;
            return values.TryGetValue(name, out value);
        }
    }

    /// <summary>
    /// The lines that declare a constant, not counting ".weak" ones that are overridden.
    /// </summary>
    /// <param name="lines">The parsed lines of the whole program.</param>
    public static IEnumerable<ParsedAsmLine> Declarations(IEnumerable<ParsedAsmLine> lines) =>
        lines.Where(l => l.ConstantName != null && !l.IsOverridden);

    /// <summary>
    /// Works out the value on a constant's declaration line.
    /// </summary>
    /// <param name="line">The declaration line.</param>
    /// <param name="resolver">Supplies the value of each symbol, including "*".</param>
    /// <param name="value">The constant's value.</param>
    /// <param name="error">Why it has no value, when this returns false.</param>
    /// <returns>Whether the constant has a value.</returns>
    public static bool TryEvaluate(ParsedAsmLine line, AsmSymbolResolver resolver, out int value, out string? error)
    {
        if (line.Expression != null) return line.Expression.TryEvaluate(resolver, out value, out error);

        error = null;
        value = line.NumericValue ?? 0;
        string? baseName = line.ConstantIsCurrentAddress ? "*" : line.SymbolName;
        if (baseName != null && !resolver(baseName, out value, out error)) return false;

        value += line.SymbolOffset;
        if (line.OffsetSymbolName == null) return true;

        if (!resolver(line.OffsetSymbolName, out int offset, out error)) return false;
        value += line.OffsetIsNegative ? -offset : offset;
        return true;
    }

    /// <summary>
    /// The names of the symbols a constant's value uses, including "*".
    /// </summary>
    /// <param name="line">The declaration line.</param>
    public static IEnumerable<string> SymbolNames(ParsedAsmLine line) =>
        new[] { line.SymbolName, line.OffsetSymbolName }.OfType<string>().Concat(line.Expression?.SymbolNames ?? []);

    #endregion
}
