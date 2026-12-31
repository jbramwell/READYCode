// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace ReadyCode.Assembler;

/// <summary>
/// Turns a whole source file into parsed lines, handling everything that depends on more than one
/// line: it brings in ".include" files, leaves out code that an ".if" block excludes, tells apart "_name" labels
/// that several routines each have, marks ".weak" definitions that are overridden elsewhere, and
/// connects anonymous "+" and "-" references to their labels. Any
/// problem found is reported as the <see cref="ParsedAsmLine.Error"/> of the line it is on.
/// </summary>
public static class AsmSourceReader
{
    #region Private Fields

    // Each pass can uncover constants that decide another ".if", so this only limits how long a
    // chain of ".if" blocks can be when each one depends on a constant set inside a later one.
    private const int _maxPasses = 32;

    // Includes can multiply: ten files that each include the next one ten times are ten billion.
    private const int _maxIncludes = 1000;

    #endregion

    #region Public Methods

    /// <summary>
    /// Parses a source file. The result has one entry for every line, in order; an excluded line
    /// is returned as if it were blank. The lines of an included file follow the ".include" line,
    /// with their <see cref="ParsedAsmLine.SourceFile"/> set.
    /// </summary>
    /// <param name="source">The assembly source text.</param>
    /// <param name="sourcePath">The source's full path, which included files are found from, or null if it was never saved.</param>
    /// <param name="readFile">Reads an included file, or null to read from disk.</param>
    /// <param name="readBinary">Reads a ".binary" file, or null to read from disk.</param>
    public static List<ParsedAsmLine> Read(string source, string? sourcePath = null, AsmFileReader? readFile = null, AsmBinaryReader? readBinary = null)
    {
        string[] rawLines = SplitLines(source);
        var files = new AsmIncludeFiles(readFile, readBinary);

        // An ".if" can use a constant defined further down, and which constants exist can itself
        // depend on an ".if". So start from the constants outside every ".if", and repeat until
        // the choice of blocks stops changing.
        var pass = ReadPass(rawLines, sourcePath, files, null);
        if (pass.HasConditions)
        {
            bool settled = false;
            for (int i = 0; i < _maxPasses && !settled; i++)
            {
                var next = ReadPass(rawLines, sourcePath, files, AsmConstants.FindFixed(pass.Lines));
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
        ReadBinaries(pass.Lines, sourcePath, files);
        return pass.Lines;
    }

    /// <summary>
    /// Whether a symbol name stands for an anonymous "+" or "-" label rather than one the source names.
    /// </summary>
    /// <param name="name">A label or symbol name from a <see cref="ParsedAsmLine"/>.</param>
    public static bool IsAnonymousName(string name) => name.StartsWith('+') || name.StartsWith('-');

    /// <summary>
    /// Splits text into lines, whichever line endings it uses.
    /// </summary>
    /// <param name="text">The text.</param>
    internal static string[] SplitLines(string text) => text.Split(["\r\n", "\r", "\n"], StringSplitOptions.None);

    #endregion

    #region Private Methods

    // Parses every line once, choosing ".if" blocks using the given constants. With no constants
    // yet (null), every ".if" block is left out.
    private static Pass ReadPass(string[] rawLines, string? sourcePath, AsmIncludeFiles files, IReadOnlyDictionary<string, int>? constants)
    {
        var pass = new Pass(files, constants);
        ReadFile(pass, rawLines, sourcePath, null, isWeak: false);
        SeparateLocalLabels(pass.Lines);
        MarkOverridden(pass.Lines, pass.WeakLines);
        return pass;
    }

    // Parses one file into the pass, and any it includes. A block has to end in the file it
    // starts in, so each file has its own. includedBy is null for the main file.
    private static void ReadFile(Pass pass, string[] rawLines, string? path, IncludedBy? includedBy, bool isWeak)
    {
        var ifBlocks = new Stack<IfBlock>();
        var weakBlocks = new Stack<int>();

        for (int i = 0; i < rawLines.Length; i++)
        {
            bool active = ifBlocks.Count == 0 || ifBlocks.Peek().IsActive;
            var block = AsmLineParser.FindBlockDirective(rawLines[i]);
            bool isIfPart = block is AsmBlockDirective.If or AsmBlockDirective.ElseIf or AsmBlockDirective.Else or AsmBlockDirective.EndIf;

            // Excluded code is never parsed, so it can hold anything, and an ".encoding" in it
            // has no effect. Its ".if" directives still count, to find where the block ends.
            var line = active && (!isIfPart || block == AsmBlockDirective.If) ? Parse() : BlankLine();
            string? error = null;

            switch (isIfPart || active ? block : AsmBlockDirective.None)
            {
                case AsmBlockDirective.If:
                    pass.HasConditions = true;
                    var opened = new IfBlock(pass.Lines.Count, active);
                    ifBlocks.Push(opened);
                    if (active) error = Choose(pass, opened, line);
                    break;

                case AsmBlockDirective.ElseIf:
                case AsmBlockDirective.Else:
                    string directive = block == AsmBlockDirective.Else ? ".else" : ".elsif";
                    if (!ifBlocks.TryPeek(out var current))
                    {
                        error = $"'{directive}' has no matching '.if'.";
                        break;
                    }

                    current.IsActive = false;
                    if (current.ElseSeen)
                    {
                        error = $"'{directive}' can't follow '.else'; '.endif' was expected.";
                        break;
                    }

                    current.ElseSeen = block == AsmBlockDirective.Else;
                    if (current.CanChoose)
                    {
                        line = Parse();
                        error = Choose(pass, current, line);
                    }
                    break;

                case AsmBlockDirective.EndIf:
                    if (!ifBlocks.TryPop(out _)) error = "'.endif' has no matching '.if'.";
                    // The block is over, so a label here belongs to the code after it.
                    if (ifBlocks.Count == 0 || ifBlocks.Peek().IsActive) line = Parse();
                    break;

                case AsmBlockDirective.Weak:
                    weakBlocks.Push(pass.Lines.Count);
                    break;

                case AsmBlockDirective.EndWeak:
                    if (!weakBlocks.TryPop(out _)) error = "'.endweak' has no matching '.weak'.";
                    break;
            }

            if (IsScopeLabel(line.Label)) pass.Scope = line.Label!;

            bool lineIsWeak = isWeak || weakBlocks.Count > 0;
            int index = pass.Lines.Count;
            pass.Lines.Add(line);
            pass.IncludedLines.Add(active && !isIfPart);
            pass.WeakLines.Add(lineIsWeak);

            if (line.IncludeName != null)
                error = Include(pass, line.IncludeName, path, new IncludedBy(path, includedBy, includedBy?.MainLineNumber ?? i + 1), lineIsWeak);
            if (error != null) SetError(pass.Lines, index, error);

            ParsedAsmLine Parse() => InFile(pass.Parser.ParseLine(rawLines[i], i + 1));

            ParsedAsmLine BlankLine() => InFile(new ParsedAsmLine(i + 1, null, null, OperandForm.None, null, null, null));

            ParsedAsmLine InFile(ParsedAsmLine parsed) =>
                includedBy == null ? parsed : parsed with { SourceFile = path, MainLineNumber = includedBy.MainLineNumber };
        }

        foreach (var open in ifBlocks)
            SetError(pass.Lines, open.LineIndex, "'.if' has no matching '.endif'.");
        foreach (int open in weakBlocks)
            SetError(pass.Lines, open, "'.weak' has no matching '.endweak'.");
    }

    // Adds an included file's lines to the pass, or returns why it can't be included.
    private static string? Include(Pass pass, string name, string? includingFile, IncludedBy includedBy, bool isWeak)
    {
        bool found = pass.Files.TryRead(name, includingFile, out string fullPath, out string[] lines, out string? error);

        for (var file = includedBy; file != null; file = file.Parent)
            if (string.Equals(file.Path, fullPath, StringComparison.OrdinalIgnoreCase))
                return $"\"{name}\" can't be included here, because it is already being included: a file can't include itself, even through another file.";

        if (!found) return error;

        if (++pass.IncludeCount > _maxIncludes)
            return $"\"{name}\" can't be included, because the program already includes {_maxIncludes} files.";

        ReadFile(pass, lines, fullPath, includedBy, isWeak);
        return null;
    }

    // Decides whether the part of an ".if" block that starts at this line is assembled, returning
    // an error if its condition can't be worked out.
    private static string? Choose(Pass pass, IfBlock block, ParsedAsmLine line)
    {
        if (pass.Constants == null || line.Error != null) return null;

        long value = 1;
        string? error = null;
        if (line.Condition != null && !line.Condition.TryEvaluate(ResolveConstant, out value, out error)) return error;

        block.IsActive = value != 0;
        if (block.IsActive) block.CanChoose = false;
        return null;

        bool ResolveConstant(string name, out int constant, out string? resolveError)
        {
            resolveError = null;
            string scope = IsScopeLabel(line.Label) ? line.Label! : pass.Scope;
            if (IsLocalName(name) && pass.Constants.TryGetValue(QualifiedName(scope, name), out constant)) return true;
            if (pass.Constants.TryGetValue(name, out constant)) return true;

            resolveError = $"\"{name}\" can't be used in a condition, because it isn't a constant with a known number value.";
            return false;
        }
    }

    // Gives each ".binary" line the bytes it asks for.
    private static void ReadBinaries(List<ParsedAsmLine> lines, string? sourcePath, AsmIncludeFiles files)
    {
        if (!lines.Exists(l => l.Binary != null)) return;

        var constants = AsmConstants.FindFixed(lines);
        for (int i = 0; i < lines.Count; i++)
        {
            if (lines[i].Binary is not { } binary) continue;

            long offset = 0, length = long.MaxValue;
            if (!files.TryReadBinary(binary.FileName, lines[i].SourceFile ?? sourcePath, out byte[] contents, out string? error)
                || binary.Offset?.TryEvaluate(Resolve, out offset, out error) == false
                || binary.Length?.TryEvaluate(Resolve, out length, out error) == false)
            {
                SetError(lines, i, error!);
                continue;
            }
            if (length < 0)
            {
                SetError(lines, i, $"'.binary' length {binary.Length!.Text} is {length}, but it can't be negative.");
                continue;
            }

            // As in 64tass, asking for more than the file has gives what there is.
            int start = (int)Math.Clamp(offset < 0 ? contents.Length + offset : offset, 0, contents.Length);
            int count = (int)Math.Min(length, contents.Length - start);
            lines[i] = lines[i] with { ByteData = new ArraySegment<byte>(contents, start, count) };
        }

        bool Resolve(string name, out int constant, out string? resolveError)
        {
            resolveError = null;
            if (constants.TryGetValue(name, out constant)) return true;

            resolveError = $"\"{name}\" can't be used in '.binary', because it isn't a constant with a known number value.";
            return false;
        }
    }

    // Whether a name is local to the ordinary label above it, as in 64tass: "_loop".
    private static bool IsLocalName(string name) => name.StartsWith('_');

    // Whether a label starts a new group of local names. Constants and "+"/"-" labels don't.
    private static bool IsScopeLabel(string? label) => label != null && !IsLocalName(label) && !IsAnonymousName(label);

    // The name given to a local label that's defined under more than one label. "." can't be in a
    // name in the source, so it can't clash with one. Before the first label, a local name is just itself.
    private static string QualifiedName(string scope, string name) => scope.Length > 0 ? $"{scope}.{name}" : name;

    // Tells apart local names ("_loop") that are defined under more than one label, by putting the
    // label in front of each: "clear._loop". A name defined under only one label keeps its own
    // name, and can be used from anywhere. 64tass wouldn't allow that last part, but READYCode did
    // before it had local names, so existing programs may do it.
    private static void SeparateLocalLabels(List<ParsedAsmLine> lines)
    {
        var scopesByName = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        string scope = string.Empty;
        foreach (var line in lines)
        {
            if (IsScopeLabel(line.Label)) scope = line.Label!;
            foreach (string? name in new[] { line.Label, line.ConstantName })
            {
                if (name == null || !IsLocalName(name)) continue;
                if (!scopesByName.TryGetValue(name, out var scopes)) scopesByName[name] = scopes = new HashSet<string>(StringComparer.Ordinal);
                scopes.Add(scope);
            }
        }

        if (!scopesByName.Values.Any(s => s.Count > 1)) return;

        scope = string.Empty;
        for (int i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (IsScopeLabel(line.Label)) scope = line.Label!;

            string? error = null;
            line = RenameSymbols(line, Connect) with
            {
                Label = line.Label != null ? Connect(line.Label) : null,
                ConstantName = line.ConstantName != null ? Connect(line.ConstantName) : null,
            };
            lines[i] = error != null && line.Error == null ? line with { Error = error } : line;

            string Connect(string name)
            {
                if (!IsLocalName(name) || !scopesByName.TryGetValue(name, out var scopes) || scopes.Count == 1) return name;
                if (scopes.Contains(scope)) return QualifiedName(scope, name);

                // One from before the first label is still called just by its name.
                if (!scopes.Contains(string.Empty))
                    error ??= scope.Length > 0
                        ? $"\"{name}\" isn't defined under \"{scope}\". A name starting with \"_\" belongs to the label above it, and \"{name}\" is defined under {scopes.Count} others."
                        : $"\"{name}\" isn't defined before the first label. A name starting with \"_\" belongs to the label above it, and \"{name}\" is defined under {scopes.Count} of them.";
                return name;
            }
        }
    }

    // Renames every symbol a line refers to, but not the label or constant it defines.
    private static ParsedAsmLine RenameSymbols(ParsedAsmLine line, Func<string, string> rename)
    {
        if (line.SymbolName != null || line.OffsetSymbolName != null)
            line = line with { SymbolName = RenameAny(line.SymbolName), OffsetSymbolName = RenameAny(line.OffsetSymbolName) };
        if (line.WordData?.Any(e => e.Expression != null || e.SymbolName != null) == true)
            line = line with { WordData = [.. line.WordData.Select(e => e with { SymbolName = RenameAny(e.SymbolName), Expression = e.Expression?.RenameSymbols(rename) })] };
        if (line.ByteSymbols != null)
            line = line with { ByteSymbols = [.. line.ByteSymbols.Select(e => e with { SymbolName = RenameAny(e.SymbolName), Expression = e.Expression?.RenameSymbols(rename) })] };
        if (line.FormattedTexts != null)
            line = line with { FormattedTexts = [.. line.FormattedTexts.Select(t => t.RenameSymbols(rename))] };
        if (line.Origin != null)
            line = line with { Origin = line.Origin.RenameSymbols(rename) };
        if (line.Expression != null)
            line = line with { Expression = line.Expression.RenameSymbols(rename) };
        if (line.Condition != null)
            line = line with { Condition = line.Condition.RenameSymbols(rename) };
        if (line.Fill != null)
            line = line with { Fill = new AsmFill(line.Fill.Count.RenameSymbols(rename), line.Fill.Value?.RenameSymbols(rename)) };
        if (line.Binary != null)
            line = line with { Binary = line.Binary with { Offset = line.Binary.Offset?.RenameSymbols(rename), Length = line.Binary.Length?.RenameSymbols(rename) } };
        return line;

        string? RenameAny(string? name) => name != null ? rename(name) : null;
    }

    // Reports a problem on a line, unless it already has one.
    private static void SetError(List<ParsedAsmLine> lines, int index, string error)
    {
        if (lines[index].Error == null) lines[index] = lines[index] with { Error = error };
    }

    // A normal definition anywhere in the file replaces a ".weak" one of the same name.
    private static void MarkOverridden(List<ParsedAsmLine> lines, List<bool> weak)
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

            line = RenameSymbols(line, Connect);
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

    // Everything built up by one pass over the source. The three lists have an entry per line.
    private sealed class Pass(AsmIncludeFiles files, IReadOnlyDictionary<string, int>? constants)
    {
        public AsmIncludeFiles Files { get; } = files;
        public IReadOnlyDictionary<string, int>? Constants { get; } = constants;
        public AsmLineParser Parser { get; } = new();
        public List<ParsedAsmLine> Lines { get; } = [];
        public List<bool> IncludedLines { get; } = [];
        public List<bool> WeakLines { get; } = [];
        public bool HasConditions { get; set; }
        public int IncludeCount { get; set; }

        // The ordinary label that local names currently belong to, or empty before the first one.
        public string Scope { get; set; } = string.Empty;
    }

    // The chain of files that led to an included one, and the main file's line that started it.
    private sealed record IncludedBy(string? Path, IncludedBy? Parent, int MainLineNumber);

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
