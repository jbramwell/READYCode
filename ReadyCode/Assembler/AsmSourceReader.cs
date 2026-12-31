// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace ReadyCode.Assembler;

/// <summary>
/// Turns a whole source file into parsed lines, handling everything that depends on more than one
/// line: it leaves out code that an ".if" block excludes, marks ".weak" definitions that are
/// overridden elsewhere, and connects anonymous "+" and "-" references to their labels. Any
/// problem found is reported as the <see cref="ParsedAsmLine.Error"/> of the line it is on.
/// </summary>
public static class AsmSourceReader
{
    #region Private Fields

    // Each pass can uncover constants that decide another ".if", so this only limits how long a
    // chain of ".if" blocks can be when each one depends on a constant set inside a later one.
    private const int _maxPasses = 32;

    #endregion

    #region Public Methods

    /// <summary>
    /// Parses a source file. The result has one entry for every line, in order; an excluded line
    /// is returned as if it were blank.
    /// </summary>
    /// <param name="source">The assembly source text.</param>
    public static List<ParsedAsmLine> Read(string source)
    {
        string[] rawLines = source.Split(["\r\n", "\r", "\n"], StringSplitOptions.None);

        // An ".if" can use a constant defined further down, and which constants exist can itself
        // depend on an ".if". So start from the constants outside every ".if", and repeat until
        // the choice of blocks stops changing.
        var pass = ReadPass(rawLines, null);
        if (pass.HasConditions)
        {
            bool settled = false;
            for (int i = 0; i < _maxPasses && !settled; i++)
            {
                var next = ReadPass(rawLines, FindConstants(pass.Lines));
                settled = i > 0 && next.IncludedLines.SequenceEqual(pass.IncludedLines);
                pass = next;
            }

            if (!settled)
            {
                int first = pass.Lines.FindIndex(l => l.Block == AsmBlockDirective.If);
                pass.Lines[first] = pass.Lines[first] with
                {
                    Error = "The '.if' blocks in this file can't be resolved, because they change the constants they depend on.",
                };
            }
        }

        ConnectAnonymousLabels(pass.Lines);
        return pass.Lines;
    }

    /// <summary>
    /// Whether a symbol name stands for an anonymous "+" or "-" label rather than one the source names.
    /// </summary>
    /// <param name="name">A label or symbol name from a <see cref="ParsedAsmLine"/>.</param>
    public static bool IsAnonymousName(string name) => name.StartsWith('+') || name.StartsWith('-');

    #endregion

    #region Private Methods

    // Parses every line once, choosing ".if" blocks using the given constants. With no constants
    // yet (null), every ".if" block is left out.
    private static Pass ReadPass(string[] rawLines, IReadOnlyDictionary<string, int>? constants)
    {
        var parser = new AsmLineParser();
        var lines = new List<ParsedAsmLine>(rawLines.Length);
        var included = new bool[rawLines.Length];
        var weak = new bool[rawLines.Length];
        var ifBlocks = new Stack<IfBlock>();
        var weakBlocks = new Stack<int>();
        bool hasConditions = false;

        for (int i = 0; i < rawLines.Length; i++)
        {
            bool active = ifBlocks.Count == 0 || ifBlocks.Peek().IsActive;
            var block = AsmLineParser.FindBlockDirective(rawLines[i]);
            bool isIfPart = block is AsmBlockDirective.If or AsmBlockDirective.ElseIf or AsmBlockDirective.Else or AsmBlockDirective.EndIf;

            // Excluded code is never parsed, so it can hold anything, and an ".encoding" in it
            // has no effect. Its ".if" directives still count, to find where the block ends.
            if (!active && !isIfPart)
            {
                lines.Add(BlankLine(i + 1));
                continue;
            }

            // A label in front of ".if" belongs to the code around the block.
            bool lineIsIncluded = block is AsmBlockDirective.If or AsmBlockDirective.None ? active : !isIfPart;
            var line = isIfPart && !lineIsIncluded ? BlankLine(i + 1) with { Block = block } : parser.ParseLine(rawLines[i], i + 1);
            included[i] = lineIsIncluded;
            string? error = null;

            switch (block)
            {
                case AsmBlockDirective.If:
                    hasConditions = true;
                    var opened = new IfBlock(i, active);
                    ifBlocks.Push(opened);
                    if (active) error = Choose(opened, line);
                    break;

                case AsmBlockDirective.ElseIf:
                case AsmBlockDirective.Else:
                    string directive = block == AsmBlockDirective.Else ? ".else" : ".elsif";
                    if (ifBlocks.Count == 0)
                    {
                        error = $"'{directive}' has no matching '.if'.";
                    }
                    else if (ifBlocks.Peek().ElseSeen)
                    {
                        error = $"'{directive}' can't follow '.else'; '.endif' was expected.";
                        ifBlocks.Peek().IsActive = false;
                    }
                    else
                    {
                        var current = ifBlocks.Peek();
                        current.IsActive = false;
                        current.ElseSeen = block == AsmBlockDirective.Else;
                        if (current.CanChoose)
                        {
                            line = parser.ParseLine(rawLines[i], i + 1);
                            error = Choose(current, line);
                        }
                    }
                    break;

                case AsmBlockDirective.EndIf:
                    if (!ifBlocks.TryPop(out _)) error = "'.endif' has no matching '.if'.";
                    // The block is over, so a label here belongs to the code after it.
                    if (ifBlocks.Count == 0 || ifBlocks.Peek().IsActive) line = parser.ParseLine(rawLines[i], i + 1);
                    break;

                case AsmBlockDirective.Weak:
                    weakBlocks.Push(i);
                    break;

                case AsmBlockDirective.EndWeak:
                    if (!weakBlocks.TryPop(out _)) error = "'.endweak' has no matching '.weak'.";
                    break;
            }

            weak[i] = weakBlocks.Count > 0;
            lines.Add(error != null && line.Error == null ? line with { Error = error } : line);
        }

        foreach (var open in ifBlocks)
            lines[open.LineIndex] = lines[open.LineIndex] with { Error = "'.if' has no matching '.endif'." };
        foreach (int open in weakBlocks)
            lines[open] = lines[open] with { Error = "'.weak' has no matching '.endweak'." };

        MarkOverridden(lines, weak);
        return new Pass(lines, included, hasConditions);

        // Decides whether the part of an ".if" block that starts at this line is assembled.
        string? Choose(IfBlock target, ParsedAsmLine line)
        {
            if (constants == null || line.Error != null) return null;

            long value = 1;
            string? error = null;
            if (line.Condition != null && !line.Condition.TryEvaluate(ResolveConstant, out value, out error)) return error;

            target.IsActive = value != 0;
            if (target.IsActive) target.CanChoose = false;
            return null;
        }

        bool ResolveConstant(string name, out int value, out string? error)
        {
            error = null;
            if (constants!.TryGetValue(name, out value)) return true;

            error = $"\"{name}\" can't be used in a condition, because it isn't a constant with a known number value.";
            return false;
        }
    }

    private static ParsedAsmLine BlankLine(int lineNumber) => new(lineNumber, null, null, OperandForm.None, null, null, null);

    // A normal definition anywhere in the file replaces a ".weak" one of the same name.
    private static void MarkOverridden(List<ParsedAsmLine> lines, bool[] weak)
    {
        if (!weak.Contains(true)) return;

        var normalNames = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < lines.Count; i++)
        {
            if (weak[i]) continue;
            if (lines[i].Label is { } label) normalNames.Add(label);
            if (lines[i].ConstantName is { } constant) normalNames.Add(constant);
        }

        for (int i = 0; i < lines.Count; i++)
        {
            string? name = lines[i].ConstantName ?? lines[i].Label;
            if (weak[i] && name != null && !IsAnonymousName(name) && normalNames.Contains(name))
                lines[i] = lines[i] with { IsOverridden = true };
        }
    }

    // Every constant whose value is known without assembling anything: plain numbers, then those
    // built from an earlier constant. One that depends on an address isn't included.
    private static Dictionary<string, int> FindConstants(List<ParsedAsmLine> lines)
    {
        var declarations = lines.Where(l => l.ConstantName != null && l.Error == null && !l.IsOverridden && !l.ConstantIsCurrentAddress).ToList();
        var constants = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var line in declarations)
            if (line.SymbolName == null && line.OffsetSymbolName == null)
                constants.TryAdd(line.ConstantName!, line.NumericValue!.Value);

        foreach (var line in declarations)
        {
            if (line.SymbolName == null && line.OffsetSymbolName == null) continue;

            int value = line.NumericValue ?? 0;
            int offset = line.SymbolOffset;
            if (line.SymbolName != null && !constants.TryGetValue(line.SymbolName, out value)) continue;
            if (line.OffsetSymbolName != null)
            {
                if (!constants.TryGetValue(line.OffsetSymbolName, out offset)) continue;
                if (line.OffsetIsNegative) offset = -offset;
            }
            constants.TryAdd(line.ConstantName!, value + offset);
        }
        return constants;
    }

    // Gives each anonymous label a unique internal name ("+@12" for one on line 12), and changes
    // each reference to the name of the label it means. "+" is the next "+" label after the line,
    // "++" the one after that; "-" is the nearest "-" label going back, starting with the line itself.
    private static void ConnectAnonymousLabels(List<ParsedAsmLine> lines)
    {
        var forward = new List<int>();
        var backward = new List<int>();
        for (int i = 0; i < lines.Count; i++)
        {
            if (lines[i].Label is not ("+" or "-")) continue;
            (lines[i].Label == "+" ? forward : backward).Add(i);
            lines[i] = lines[i] with { Label = NameAt(lines[i].Label![0], i) };
        }

        for (int i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            string? error = null;

            if (line.SymbolName != null)
                line = line with { SymbolName = Connect(line.SymbolName) };
            if (line.WordData?.Any(e => e.SymbolName != null && IsAnonymousName(e.SymbolName)) == true)
                line = line with { WordData = [.. line.WordData.Select(e => e.SymbolName != null ? e with { SymbolName = Connect(e.SymbolName) } : e)] };
            if (line.ByteSymbols?.Any(e => IsAnonymousName(e.SymbolName)) == true)
                line = line with { ByteSymbols = [.. line.ByteSymbols.Select(e => e with { SymbolName = Connect(e.SymbolName) })] };
            if (line.Fill != null)
                line = line with { Fill = new AsmFill(line.Fill.Count.RenameSymbols(Connect), line.Fill.Value?.RenameSymbols(Connect)) };

            lines[i] = error != null && line.Error == null ? line with { Error = error } : line;

            string Connect(string name)
            {
                if (!IsAnonymousName(name)) return name;

                bool isForward = name[0] == '+';
                var labels = isForward ? forward : backward;

                // Where the first label after this line would be: the "+" to count forward from,
                // and one past the "-" to count back from.
                int next = labels.BinarySearch(i);
                next = next >= 0 ? next + 1 : ~next;
                int target = isForward ? next + name.Length - 1 : next - name.Length;
                if (target >= 0 && target < labels.Count) return NameAt(name[0], labels[target]);

                string where = isForward ? "after" : "before";
                error ??= name.Length == 1
                    ? $"There is no \"{name}\" label {where} this line."
                    : $"There aren't {name.Length} \"{name[0]}\" labels {where} this line, which \"{name}\" needs.";
                return name;
            }
        }

        static string NameAt(char sign, int index) => $"{sign}@{index + 1}";
    }

    #endregion

    #region Private Types

    private sealed record Pass(List<ParsedAsmLine> Lines, bool[] IncludedLines, bool HasConditions);

    // An ".if" that hasn't been closed yet. CanChoose is false once one of its parts has been
    // chosen, or from the start when the whole block is inside excluded code.
    private sealed class IfBlock(int lineIndex, bool canChoose)
    {
        public int LineIndex { get; } = lineIndex;
        public bool CanChoose { get; set; } = canChoose;
        public bool IsActive { get; set; }
        public bool ElseSeen { get; set; }
    }

    #endregion
}
