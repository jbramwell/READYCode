// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text;
using System.Text.RegularExpressions;
using ReadyCode.Diagnostics;
using ReadyCode.Minify;
using ReadyCode.Tokenizer;

namespace ReadyCode.Prettify;

/// <summary>
/// Applies readability-oriented transformations to C64 BASIC source code, such as keyword
/// spacing, standard numeric notation, explicit NEXT variables, and line renumbering.
/// </summary>
public static class CodePrettifier
{
    #region Private Fields

    // Function/array keywords: don't add a trailing space (the '(' follows immediately).
    // FN is deliberately excluded - unlike these, it's followed by a user-defined function name
    // (e.g. "FN F1(X)"), not directly by '(', so it needs the normal keyword-spacing rule below.
    private static readonly HashSet<string> _functionKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "SGN", "INT", "ABS", "USR", "FRE", "POS", "SQR", "RND", "LOG", "EXP",
        "COS", "SIN", "TAN", "ATN", "PEEK", "LEN", "STR$", "VAL", "ASC",
        "CHR$", "LEFT$", "RIGHT$", "MID$", "TAB", "SPC",
        // File-I/O: no space between keyword and file number
        "PRINT#", "INPUT#", "GET#",
    };

    #endregion

    #region Public Methods

    /// <summary>
    /// Applies the requested prettification passes in a fixed order.
    /// </summary>
    public static string Prettify(string source,
        bool addWhitespace,
        bool replacePeriodWithZero,
        bool useStandardNotation,
        bool addNextVariables,
        bool renumberLines,
        int lineNumberIncrement = 10,
        int lineNumberPadding   = 0)
    {
        // Structural passes first so later text passes see the updated code
        if (addNextVariables)      source = AddNextVariables(source);
        if (replacePeriodWithZero) source = ReplacePeriodWithZero(source);
        if (useStandardNotation)   source = UseStandardNotation(source);
        if (renumberLines)         source = RenumberLines(source, lineNumberIncrement, lineNumberIncrement, lineNumberPadding);
        // Whitespace pass last — all other passes already emit "linenum space code"
        if (addWhitespace)         source = AddWhitespace(source);
        return source;
    }

    /// <summary>
    /// Inserts spaces around BASIC keywords throughout the source, leaving string literals untouched.
    /// </summary>
    public static string AddWhitespace(string source)
    {
        var result = new List<string>();
        foreach (var line in SplitLines(source))
        {
            // Preserve the exact digits of the line number (including leading zeros from
            // RenumberLines padding). SplitBasicLine strips leading zeros, so we parse manually.
            int j = 0;
            while (j < line.Length && line[j] == ' ') j++;
            if (j >= line.Length || !char.IsDigit(line[j])) { result.Add(line); continue; }
            int numStart = j;
            while (j < line.Length && char.IsDigit(line[j])) j++;
            string rawLineNum = line[numStart..j];
            while (j < line.Length && line[j] == ' ') j++;
            string code = j < line.Length ? line[j..] : string.Empty;

            result.Add(rawLineNum + " " + SpaceKeywords(code));
        }
        return JoinLines(result);
    }

    /// <summary>
    /// Replaces a leading bare period (e.g. ".5") with an explicit leading zero ("0.5"), and a
    /// standalone period (CBM BASIC shorthand for the literal 0, e.g. "CT=.") with "0", outside
    /// string literals.
    /// </summary>
    public static string ReplacePeriodWithZero(string source)
    {
        var result = new List<string>();
        foreach (var line in SplitLines(source))
        {
            var (lineNum, code) = CodeMinifier.SplitBasicLine(line);
            if (lineNum == null) { result.Add(line); continue; }
            string transformed = TransformBeforeRem(code, c => TransformOutsideStrings(c,
                s => Regex.Replace(s, @"(?<![0-9])\.(\d)?",
                    m => m.Groups[1].Success ? "0." + m.Groups[1].Value : "0")));
            result.Add(lineNum + " " + transformed);
        }
        return JoinLines(result);
    }

    /// <summary>
    /// Expands scientific (E) notation integer literals back into their full decimal form
    /// outside string literals.
    /// </summary>
    public static string UseStandardNotation(string source)
    {
        var result = new List<string>();
        foreach (var line in SplitLines(source))
        {
            var (lineNum, code) = CodeMinifier.SplitBasicLine(line);
            if (lineNum == null) { result.Add(line); continue; }
            string transformed = TransformBeforeRem(code, c => TransformOutsideStrings(c, ExpandENotation));
            result.Add(lineNum + " " + transformed);
        }
        return JoinLines(result);
    }

    /// <summary>
    /// Adds the matching FOR loop variable to bare NEXT statements
    /// (e.g. "NEXT" inside a "FOR I" loop becomes "NEXT I").
    /// </summary>
    public static string AddNextVariables(string source)
    {
        var forStack = new Stack<string>();
        var result   = new List<string>();

        foreach (var line in SplitLines(source))
        {
            var (lineNum, code) = CodeMinifier.SplitBasicLine(line);
            if (lineNum == null) { result.Add(line); continue; }

            string updatedCode = TransformBeforeRem(code, c => ProcessStatements(c, forStack));
            result.Add(lineNum + " " + updatedCode);
        }
        return JoinLines(result);
    }

    /// <summary>
    /// Renumbers BASIC line numbers starting at <paramref name="start"/> in steps of
    /// <paramref name="increment"/>, optionally zero-padded to <paramref name="padding"/> digits,
    /// updating any line-number references throughout the whole document to match.
    /// </summary>
    /// <param name="source">The full BASIC source to renumber.</param>
    /// <param name="start">The line number the first renumbered line gets.</param>
    /// <param name="increment">The step between consecutive renumbered lines.</param>
    /// <param name="padding">Zero-pad renumbered line numbers to this many digits, or 0 for none.</param>
    /// <param name="onlyLineNumbers">
    /// When given a non-empty set, only lines whose current (old) line number is in this set are
    /// renumbered - every other line keeps its own number unchanged. Every line's GOTO/GOSUB/
    /// THEN/RESTORE/RUN references are still rewritten throughout the document wherever they
    /// point at a renumbered line, whether or not the referencing line itself was renumbered.
    /// Null or empty renumbers every line, same as before this parameter existed.
    /// </param>
    public static string RenumberLines(
        string source, int start, int increment, int padding, IReadOnlySet<int>? onlyLineNumbers = null)
    {
        var numbered = new List<(int oldNum, string code)>();
        foreach (var line in SplitLines(source))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var (lineNumStr, code) = CodeMinifier.SplitBasicLine(line);
            if (lineNumStr != null && int.TryParse(lineNumStr, out int n))
                numbered.Add((n, code));
        }

        bool renumberAll = onlyLineNumbers == null || onlyLineNumbers.Count == 0;

        // Only lines being renumbered get a mapping entry - UpdateLineReferences below leaves a
        // reference's digits untouched when the target number it's already pointing at has no
        // entry, so a line kept at its original number (and every reference to it, wherever that
        // reference lives) is naturally left alone.
        var mapping = new Dictionary<int, int>(numbered.Count);
        int nextNumber = start;
        foreach (var (oldNum, _) in numbered)
        {
            if (!renumberAll && !onlyLineNumbers!.Contains(oldNum)) continue;
            mapping[oldNum] = nextNumber;
            nextNumber += increment;
        }

        var result = new List<string>(numbered.Count);
        foreach (var (oldNum, code) in numbered)
        {
            int newNum     = mapping.TryGetValue(oldNum, out int mapped) ? mapped : oldNum;
            string numStr  = padding > 0 ? newNum.ToString().PadLeft(padding, '0') : newNum.ToString();
            string updated = TransformBeforeRem(code, c => UpdateLineReferences(c, mapping));
            result.Add($"{numStr} {updated}");
        }
        return JoinLines(result);
    }

    /// <summary>
    /// Splits a line's code into its ':'-separated statements, leaving string literals untouched
    /// (a ':' inside a string doesn't start a new statement).
    /// </summary>
    internal static List<string> SplitStatements(string code)
    {
        var statements = new List<string>();
        var current    = new StringBuilder();
        bool inString  = false;

        foreach (char c in code)
        {
            if (c == '"')  { inString = !inString; current.Append(c); }
            else if (!inString && c == ':') { statements.Add(current.ToString()); current.Clear(); }
            else           { current.Append(c); }
        }
        statements.Add(current.ToString());
        return statements;
    }

    #endregion

    #region Private Methods

    // Insert spaces around C64 BASIC keywords while leaving string literals untouched.
    private static string SpaceKeywords(string code)
    {
        var sb           = new StringBuilder(code.Length + 16);
        int i            = 0;
        bool prevIsSpace = true;  // treat line start as "preceded by space"
        // Tracks whether the last significant thing written is a value (identifier, number,
        // string, or ')') that a binary operator could apply to. A '-' seen while this is false
        // is a sign, not subtraction (e.g. "X=-5", "(-5)", "PRINT A,-B") - see the operator branch.
        bool lastWasOperand = false;

        while (i < code.Length)
        {
            char c = code[i];

            // ── String literal — copy verbatim ───────────────────────────────
            if (c == '"')
            {
                prevIsSpace = false;
                sb.Append(c); i++;
                while (i < code.Length && code[i] != '"') { sb.Append(code[i++]); }
                if (i < code.Length) { sb.Append(code[i++]); }
                lastWasOperand = true;
                continue;
            }

            // ── Statement separator ':' — resets to "start of statement" ─────
            if (c == ':')
            {
                sb.Append(c); i++;
                prevIsSpace = true;
                lastWasOperand = false;
                continue;
            }

            // ── PRINT shorthand '?' — treat it as the PRINT keyword ─────────────
            if (c == '?')
            {
                if (!prevIsSpace) sb.Append(' ');
                sb.Append("PRINT");
                i++;
                prevIsSpace = false;
                lastWasOperand = false;

                char nextCh = i < code.Length ? code[i] : '\0';
                bool needsSpace = nextCh != '\0' && nextCh != ':' && nextCh != ';' && nextCh != ',' && nextCh != '(' && nextCh != ' ';
                if (needsSpace) { sb.Append(' '); prevIsSpace = true; }
                continue;
            }

            // ── Operators: =, +, -, *, /, ^, <, >, <>, <=, >= ─────────────────
            // Always spaced on both sides, except a '-' that negates rather than subtracts,
            // which hugs the value it negates with no space after it.
            if (IsOperatorChar(c))
            {
                string op = MatchOperatorToken(code, i);
                bool isUnaryMinus = op == "-" && !lastWasOperand;

                if (isUnaryMinus)
                {
                    sb.Append(op);
                    i += op.Length;
                    prevIsSpace = false;
                    // lastWasOperand stays false - still expecting the negated operand.
                }
                else
                {
                    if (!prevIsSpace) sb.Append(' ');
                    sb.Append(op);
                    sb.Append(' ');
                    i += op.Length;
                    prevIsSpace = true;
                    lastWasOperand = false;
                }
                continue;
            }

            // ── Existing space — normalise to single space ───────────────────
            if (c == ' ')
            {
                if (!prevIsSpace) sb.Append(' ');
                prevIsSpace = true;
                i++;
                continue;
            }

            // ── Try to match a keyword or its C64 shift-abbreviation (longest first) ─
            string? kw = null;
            int matchedLength = 0;
            if (BasicKeywordAbbreviations.TryMatchKeywordOrAbbreviation(
                    code, i, BasicTokens.WordKeywordsLongestFirst, out string matchedKeyword, out int matched)
                )
            {
                kw = matchedKeyword;
                matchedLength = matched;
            }

            if (kw != null)
            {
                bool isAmbiguousGo = kw.Equals("GO", StringComparison.OrdinalIgnoreCase)
                    && i + matchedLength < code.Length
                    && char.IsLetter(code[i + matchedLength]);

                if (isAmbiguousGo)
                {
                    sb.Append(c);
                    prevIsSpace = false;
                    lastWasOperand = char.IsLetterOrDigit(c) || c == '$' || c == '%' || c == ')';
                    i++;
                    continue;
                }

                // Space before keyword (unless already at statement start)
                if (!prevIsSpace) sb.Append(' ');

                sb.Append(kw.ToUpperInvariant());
                i += matchedLength;
                prevIsSpace = false;
                lastWasOperand = false; // a keyword precedes an expression, never ends one

                // REM: copy rest of line verbatim (it's a comment)
                if (kw.Equals("REM", StringComparison.OrdinalIgnoreCase))
                {
                    if (i < code.Length && code[i] != ' ') sb.Append(' ');
                    while (i < code.Length) sb.Append(code[i++]);
                    break;
                }

                // DATA: normalize the single space after the keyword, then copy the rest of
                // the line verbatim. In C64 BASIC, DATA extends to end of the logical line,
                // and any spacing within it - around commas, or inside unquoted string data
                // (e.g. "DATA HELLO WORLD") - may be meaningful and must not be altered.
                if (kw.Equals("DATA", StringComparison.OrdinalIgnoreCase))
                {
                    while (i < code.Length && code[i] == ' ') i++; // collapse to one leading space
                    if (i < code.Length) sb.Append(' ');
                    while (i < code.Length) sb.Append(code[i++]);
                    break;
                }

                // Space after keyword — skip for function-like keywords and
                // when followed by a separator that needs no space
                bool isFunc  = _functionKeywords.Contains(kw);
                char nextCh  = i < code.Length ? code[i] : '\0';
                bool needsSpace = !isFunc
                    && nextCh != '\0'
                    && nextCh != ':'
                    && nextCh != ';'
                    && nextCh != ','
                    && nextCh != '('
                    && nextCh != ' ';

                if (needsSpace) { sb.Append(' '); prevIsSpace = true; }
            }
            else
            {
                sb.Append(c);
                prevIsSpace = false;
                lastWasOperand = char.IsLetterOrDigit(c) || c == '$' || c == '%' || c == ')';
                i++;
            }
        }

        return sb.ToString();
    }

    // True for the C64 BASIC operator characters: =, +, -, *, /, ^, <, >.
    private static bool IsOperatorChar(char c) => c is '=' or '+' or '-' or '*' or '/' or '^' or '<' or '>';

    // Matches the operator token at `pos`, preferring the two-character forms <>, <=, >= over
    // their single-character prefix so they're spaced (and moved past) as one unit.
    private static string MatchOperatorToken(string code, int pos)
    {
        char c = code[pos];
        char next = pos + 1 < code.Length ? code[pos + 1] : '\0';

        if (c == '<' && next == '>') return "<>";
        if (c == '<' && next == '=') return "<=";
        if (c == '>' && next == '=') return ">=";

        return c.ToString();
    }

    // Process FOR/NEXT tracking across the statements of a single source line.
    private static string ProcessStatements(string code, Stack<string> forStack)
    {
        var statements = SplitStatements(code);
        var result     = new List<string>(statements.Count);

        foreach (var stmt in statements)
        {
            string trimmed = stmt.TrimStart();
            int    indent  = stmt.Length - trimmed.Length;
            string prefix  = stmt[..indent];

            // FOR var = ...  →  push variable (handles both "FOR I=" and "FORI=")
            // Shares BasicDiagnostics' compiled regexes rather than re-declaring fresh,
            // uncompiled copies of the same patterns here.
            var forMatch = BasicDiagnostics._forRegex.Match(trimmed);
            if (forMatch.Success)
            {
                forStack.Push(forMatch.Groups[1].Value.ToUpperInvariant());
                result.Add(stmt);
                continue;
            }

            // NEXT with no variable  →  restore top-of-stack variable
            if (BasicDiagnostics._bareNextRegex.IsMatch(trimmed))
            {
                result.Add(forStack.Count > 0
                    ? prefix + "NEXT " + forStack.Pop()
                    : stmt);
                continue;
            }

            // NEXT var[,var...]  →  pop one entry per variable already present (handles "NEXT I" and "NEXTI")
            var nextVarMatch = BasicDiagnostics._nextVarsRegex.Match(trimmed);
            if (nextVarMatch.Success)
            {
                int varCount = trimmed[4..].Split(',').Length; // everything after "NEXT"
                for (int i = 0; i < varCount && forStack.Count > 0; i++) forStack.Pop();
                result.Add(stmt);
                continue;
            }

            result.Add(stmt);
        }

        return string.Join(":", result);
    }

    private static string ExpandENotation(string segment)
    {
        return Regex.Replace(segment, @"(?<![A-Z0-9\.])(\d+(?:\.\d+)?)E(\d+)(?![A-Z0-9])", m =>
        {
            if (!double.TryParse(m.Groups[1].Value,
                    System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out double mantissa))
                return m.Value;
            if (!int.TryParse(m.Groups[2].Value, out int exponent)) return m.Value;

            double value = mantissa * Math.Pow(10, exponent);
            // Only expand if result is a clean integer in safe range
            if (value != Math.Floor(value) || value > 1e15 || value < 0) return m.Value;

            return ((long)value).ToString();
        }, RegexOptions.IgnoreCase);
    }

    // Applies transform only to the code before a top-level REM, copying the REM and its comment
    // text through verbatim - a comment is never code, so no pass may rewrite it (e.g. ".1" in
    // "REM ABC.123" must not become "0.1", and "REM X:NEXT" must not gain a NEXT variable).
    private static string TransformBeforeRem(string code, Func<string, string> transform)
    {
        int remStart = BasicDiagnostics.FindTopLevelRemStart(code);
        return transform(code[..remStart]) + code[remStart..];
    }

    private static string TransformOutsideStrings(string code, Func<string, string> transform) =>
        BasicLineTransformUtil.TransformOutsideStrings(code, transform);

    private static string UpdateLineReferences(string code, Dictionary<int, int> mapping) =>
        BasicLineTransformUtil.UpdateLineReferences(code, mapping);

    private static List<string> SplitLines(string source) =>
        BasicLineTransformUtil.SplitLines(source);

    private static string JoinLines(List<string> lines) =>
        BasicLineTransformUtil.JoinLines(lines);

    #endregion
}
