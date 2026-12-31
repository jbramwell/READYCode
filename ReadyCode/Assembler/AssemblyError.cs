// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.IO;

namespace ReadyCode.Assembler;

/// <summary>
/// A single problem found while assembling a line of 6502 assembly source.
/// </summary>
/// <param name="LineNumber">1-based source line the problem was found on.</param>
/// <param name="Message">Human-readable description of the problem.</param>
/// <param name="SourceFile">The full path of the included file the problem is in, or null for the main file.</param>
/// <param name="MainLineNumber">For a problem in an included file, the main file's line that brought the file in; otherwise 0.</param>
public readonly record struct AssemblyError(int LineNumber, string Message, string? SourceFile = null, int MainLineNumber = 0)
{
    /// <summary>
    /// Returns the problem and where it is, as shown in an error dialog.
    /// </summary>
    public string Describe() => SourceFile == null
        ? $"Line {LineNumber}: {Message}"
        : $"{Path.GetFileName(SourceFile)}, line {LineNumber}: {Message}";
}
