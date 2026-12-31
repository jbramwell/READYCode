// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using ReadyCode.Assembler;

namespace ReadyCode.Diagnostics;

/// <summary>
/// Analyzes 6502 assembly source by running it through <see cref="Asm6502Assembler"/> and
/// surfacing every assembly error and warning as a live diagnostic. Unlike
/// <see cref="BasicDiagnostics"/>, each reported span covers the whole source line, since
/// <see cref="AssemblyError"/> only carries a line number, not a column.
/// </summary>
public static class AsmDiagnostics
{
    #region Public Methods

    /// <summary>
    /// Analyzes the given assembly source and returns every assembly error and warning found,
    /// one line-spanning diagnostic each.
    /// </summary>
    /// <param name="source">The full assembly source to analyze.</param>
    /// <param name="result">
    /// An already-computed <see cref="AssemblyResult"/> for <paramref name="source"/>, if the
    /// caller has one to hand (e.g. it also needs the result for something else, like the Symbols
    /// panel), so the source isn't assembled a second time just to get its errors. Assembled
    /// fresh with default settings when omitted.
    /// </param>
    public static IReadOnlyList<EditorDiagnostic> Analyze(string source, AssemblyResult? result = null)
    {
        result ??= new Asm6502Assembler().Assemble(source);
        if (result.Errors.Count == 0 && result.Warnings.Count == 0) return [];

        var lines = new List<(string Line, int Offset)>(BasicDiagnostics.EnumerateLines(source));
        var diagnostics = new List<EditorDiagnostic>(result.Errors.Count + result.Warnings.Count);

        Add(result.Errors, DiagnosticSeverity.Error);
        Add(result.Warnings, DiagnosticSeverity.Warning);

        diagnostics.Sort((a, b) => a.Offset.CompareTo(b.Offset));
        return diagnostics;

        // A problem in an included file is marked on the line that includes it. Warnings there
        // are left for when that file is opened, since they don't stop this one from assembling.
        void Add(IReadOnlyList<AssemblyError> problems, DiagnosticSeverity severity)
        {
            foreach (var problem in problems)
            {
                if (problem.SourceFile != null && severity == DiagnosticSeverity.Warning) continue;

                int index = (problem.SourceFile == null ? problem.LineNumber : problem.MainLineNumber) - 1;
                if (index < 0 || index >= lines.Count) continue;

                var (line, offset) = lines[index];
                diagnostics.Add(new EditorDiagnostic(offset, line.Length, problem.Message, severity,
                    problem.SourceFile, problem.SourceFile == null ? 0 : problem.LineNumber));
            }
        }
    }

    #endregion
}
