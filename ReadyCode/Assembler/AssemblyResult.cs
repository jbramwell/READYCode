// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace ReadyCode.Assembler;

/// <summary>
/// The outcome of assembling a 6502 source program via <see cref="Asm6502Assembler"/>.
/// </summary>
public class AssemblyResult
{
    #region Public Properties

    /// <summary>
    /// Gets or sets whether assembly succeeded with no errors.
    /// </summary>
    public bool Success { get; set; }

    /// <summary>
    /// Gets or sets the complete, ready-to-transfer .prg bytes (BASIC loader stub followed by
    /// the assembled machine code), or null if assembly failed.
    /// </summary>
    public byte[]? PrgBytes { get; set; }

    /// <summary>
    /// Gets or sets every problem found while assembling, empty if <see cref="Success"/> is true.
    /// </summary>
    public IReadOnlyList<AssemblyError> Errors { get; set; } = [];

    /// <summary>
    /// Gets or sets problems that don't stop the program assembling - such as a label written
    /// without a colon that nothing uses, which may be a mistyped mnemonic. Reported whether or
    /// not <see cref="Success"/> is true.
    /// </summary>
    public IReadOnlyList<AssemblyError> Warnings { get; set; } = [];

    /// <summary>
    /// Gets or sets the address of the program's first code: normally the value given by the first
    /// ".org" directive, or the default fixed origin ($080E) when none was present. With more than
    /// one ".org", the .prg can load at a lower address than this.
    /// </summary>
    public ushort Origin { get; set; }

    /// <summary>
    /// Gets or sets whether <see cref="Origin"/> came from an explicit ".org" directive in the
    /// source, rather than the implicit BASIC-loader-stub or standalone-output default. Used to
    /// decide whether showing per-line addresses (e.g. in the editor's gutter) would be
    /// meaningful - without an explicit origin, "address" is really just an implementation detail.
    /// </summary>
    public bool HasExplicitOrigin { get; set; }

    /// <summary>
    /// Gets or sets every label successfully resolved to an address during pass 1, keyed by
    /// name. Populated even when <see cref="Success"/> is false, since pass 1 assigns every
    /// label's address before any pass-2-only error could occur.
    /// </summary>
    public IReadOnlyDictionary<string, ushort> Labels { get; set; } = new Dictionary<string, ushort>();

    /// <summary>
    /// Gets or sets every "NAME = value" constant declared in the source, keyed by name.
    /// Populated even when <see cref="Success"/> is false, for the same reason as
    /// <see cref="Labels"/>.
    /// </summary>
    public IReadOnlyDictionary<string, int> Constants { get; set; } = new Dictionary<string, int>();

    /// <summary>
    /// Gets or sets the address and bytes each source line assembled to, in source order - used
    /// to show real memory addresses in the editor's gutter (see
    /// <c>MainWindow.UpdateAsmGutterAddresses</c>). Empty unless <see cref="Success"/> is true.
    /// </summary>
    public IReadOnlyList<AsmListingEntry> ListingEntries { get; set; } = [];

    /// <summary>
    /// Gets or sets every source line as parsed during assembly, in source order. Populated
    /// regardless of <see cref="Success"/>, so a caller that also needs to index the source (e.g.
    /// <see cref="ReadyCode.Diagnostics.AsmSymbolIndex"/>) can reuse this instead of re-parsing
    /// the same text a second time.
    /// </summary>
    public IReadOnlyList<ParsedAsmLine> ParsedLines { get; set; } = [];

    #endregion

    #region Public Methods

    /// <summary>
    /// Whether the program includes a file, directly or through another file.
    /// </summary>
    /// <param name="path">The file's full path.</param>
    public bool Includes(string path) => ParsedLines.Any(l => IsSameFile(l.SourceFile, path));

    /// <summary>
    /// Returns this result as seen from a file the program includes, for editing that file: its
    /// own lines have no source file, and the main file's have the main file's path. Only problems
    /// in the file itself are kept.
    /// </summary>
    /// <param name="path">The included file's full path.</param>
    /// <param name="mainPath">The main file's full path.</param>
    public AssemblyResult ViewFrom(string path, string mainPath)
    {
        return new AssemblyResult
        {
            Success = Success,
            PrgBytes = PrgBytes,
            Errors = ProblemsHere(Errors),
            Warnings = ProblemsHere(Warnings),
            Origin = Origin,
            HasExplicitOrigin = HasExplicitOrigin,
            Labels = Labels,
            Constants = Constants,
            ListingEntries = [.. ListingEntries.Select(e => e with { SourceFile = Seen(e.SourceFile) })],
            // A file can be included more than once, but its lines are only there to see once.
            ParsedLines = [.. ParsedLines.Select(l => l with { SourceFile = Seen(l.SourceFile) }).DistinctBy(l => (l.SourceFile?.ToUpperInvariant(), l.LineNumber))],
        };

        string? Seen(string? file) => file == null ? mainPath : IsSameFile(file, path) ? null : file;

        IReadOnlyList<AssemblyError> ProblemsHere(IReadOnlyList<AssemblyError> problems) =>
            [.. problems.Where(p => IsSameFile(p.SourceFile, path)).Select(p => new AssemblyError(p.LineNumber, p.Message)).Distinct()];
    }

    /// <summary>
    /// Finds the program that a file is part of, and returns its result as seen from that file
    /// (see <see cref="ViewFrom"/>), or null if none of the programs include it. With several to
    /// choose from, the one with the fewest problems is used, since it's most likely the whole
    /// program rather than another part of it.
    /// </summary>
    /// <param name="path">The file's full path.</param>
    /// <param name="programs">Each program's main file and its result.</param>
    public static AssemblyResult? FindViewFrom(string path, IEnumerable<(string MainPath, AssemblyResult Result)> programs)
    {
        var (mainPath, result) = programs
            .Where(p => p.Result.Includes(path))
            .OrderBy(p => p.Result.Errors.Count)
            .FirstOrDefault();
        return result?.ViewFrom(path, mainPath);
    }

    #endregion

    #region Private Methods

    private static bool IsSameFile(string? file, string path) => string.Equals(file, path, StringComparison.OrdinalIgnoreCase);

    #endregion
}
