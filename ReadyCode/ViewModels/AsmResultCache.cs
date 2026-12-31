// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.IO;
using System.Runtime.CompilerServices;
using ICSharpCode.AvalonEdit.Document;
using ReadyCode.Assembler;

namespace ReadyCode.ViewModels;

/// <summary>
/// Remembers the result of assembling each open document, so that switching tabs doesn't assemble
/// unchanged programs again. A result is used until the document, a file it includes, or an output
/// setting changes.
/// </summary>
/// <param name="findOpenDocument">
/// Returns the document of an open tab that shows a file's source, given its full path, or null if
/// there is none. An included file that's open is used as it is there, even if it hasn't been saved.
/// </param>
public sealed class AsmResultCache(Func<string, TextDocument?> findOpenDocument)
{
    #region Private Fields

    // Holds each document weakly, so closing a tab frees its result too.
    private readonly ConditionalWeakTable<TextDocument, Entry> _entries = [];

    #endregion

    #region Public Methods

    /// <summary>
    /// Assembles a document, or returns the earlier result if nothing it depends on has changed.
    /// </summary>
    /// <param name="document">The assembly source.</param>
    /// <param name="path">The source's full path, or null if it isn't a file on this computer.</param>
    /// <param name="standaloneOutput">See <see cref="Asm6502Assembler.Assemble"/>.</param>
    /// <param name="defaultOriginAddress">See <see cref="Asm6502Assembler.Assemble"/>.</param>
    public AssemblyResult Assemble(TextDocument document, string? path, bool standaloneOutput, ushort defaultOriginAddress)
    {
        var options = (path, standaloneOutput, defaultOriginAddress);
        if (_entries.TryGetValue(document, out var entry) && ReferenceEquals(entry.Version, document.Version) && entry.Options == options
            && entry.Files.All(f => Equals(f.Value, GetState(f.Key.Path, f.Key.IsBinary))))
            return entry.Result;

        var files = new Dictionary<(string Path, bool IsBinary), object?>();
        bool readFailed = false;
        var version = document.Version;
        var result = new Asm6502Assembler().Assemble(
            document.Text, standaloneOutput, defaultOriginAddress, path,
            file => Read(file, false, () => findOpenDocument(file)?.Text ?? AsmIncludeFiles.ReadFromDisk(file)),
            file => Read(file, true, () => AsmIncludeFiles.ReadBinaryFromDisk(file)));

        // A file that couldn't be read, perhaps because another program was saving it, may be
        // readable next time without having changed.
        if (readFailed) _entries.Remove(document);
        else _entries.AddOrUpdate(document, new Entry(version, options, files, result));
        return result;

        T? Read<T>(string file, bool isBinary, Func<T?> read) where T : class
        {
            try
            {
                // Noted before reading, so a change made meanwhile is noticed next time.
                files[(file, isBinary)] = GetState(file, isBinary);
                return read();
            }
            catch
            {
                readFailed = true;
                throw;
            }
        }
    }

    #endregion

    #region Private Methods

    // Something that's different once a file's contents have changed, or null if it doesn't exist.
    private object? GetState(string path, bool isBinary)
    {
        if (!isBinary && findOpenDocument(path) is { } document) return document.Version;

        var file = new FileInfo(path);
        return file.Exists ? (file.LastWriteTimeUtc, file.Length) : null;
    }

    #endregion

    #region Private Types

    private sealed record Entry(
        ITextSourceVersion Version, (string? Path, bool StandaloneOutput, ushort DefaultOriginAddress) Options,
        Dictionary<(string Path, bool IsBinary), object?> Files, AssemblyResult Result);

    #endregion
}
