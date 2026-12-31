// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.IO;

namespace ReadyCode.Assembler;

/// <summary>
/// Returns the text of a file named by an ".include" directive, or null if there is no such file.
/// </summary>
/// <param name="fullPath">The file's full path.</param>
public delegate string? AsmFileReader(string fullPath);

/// <summary>
/// Returns the contents of a file named by a ".binary" directive, or null if there is no such file.
/// </summary>
/// <param name="fullPath">The file's full path.</param>
public delegate byte[]? AsmBinaryReader(string fullPath);

/// <summary>
/// Finds and reads the files a source file includes, each at most once, so that every pass over
/// the source sees the same text.
/// </summary>
/// <param name="readFile">Reads an ".include" file, or null to read from disk.</param>
/// <param name="readBinary">Reads a ".binary" file, or null to read from disk.</param>
internal sealed class AsmIncludeFiles(AsmFileReader? readFile, AsmBinaryReader? readBinary = null)
{
    #region Private Fields

    // Assembly source is far smaller than this. The limit stops a wrong name, such as a video
    // file's, from freezing the editor while it's being typed.
    private const long _maxFileLength = 4 * 1024 * 1024;

    private readonly AsmFileReader _readFile = readFile ?? ReadFromDisk;
    private readonly AsmBinaryReader _readBinary = readBinary ?? ReadBinaryFromDisk;
    private readonly Dictionary<string, string[]?> _files = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, byte[]?> _binaries = new(StringComparer.OrdinalIgnoreCase);

    #endregion

    #region Public Methods

    /// <summary>
    /// Reads an assembly source file from disk, or returns null if it doesn't exist.
    /// </summary>
    /// <param name="fullPath">The file's full path.</param>
    /// <exception cref="IOException">The file can't be read, or is too large to be source code.</exception>
    public static string? ReadFromDisk(string fullPath) =>
        CanRead(fullPath, "the file is too large to be assembly source.") ? File.ReadAllText(fullPath) : null;

    /// <summary>
    /// Reads an included file.
    /// </summary>
    /// <param name="name">The path as written in the source. A relative one starts from the including file's folder.</param>
    /// <param name="includingFile">The full path of the file with the ".include", or null if it was never saved.</param>
    /// <param name="fullPath">The included file's full path.</param>
    /// <param name="lines">The included file's lines.</param>
    /// <param name="error">Why the file can't be included, when this returns false.</param>
    /// <returns>Whether the file was read.</returns>
    public bool TryRead(string name, string? includingFile, out string fullPath, out string[] lines, out string? error) =>
        TryRead(name, includingFile, _files, path => _readFile(path) is { } text ? AsmSourceReader.SplitLines(text) : null, out fullPath, out lines, out error);

    /// <summary>
    /// Reads a ".binary" file.
    /// </summary>
    /// <param name="name">The path as written in the source. A relative one starts from the folder of the file it's in.</param>
    /// <param name="includingFile">The full path of the file with the ".binary", or null if it was never saved.</param>
    /// <param name="contents">The file's contents.</param>
    /// <param name="error">Why the file can't be used, when this returns false.</param>
    /// <returns>Whether the file was read.</returns>
    public bool TryReadBinary(string name, string? includingFile, out byte[] contents, out string? error) =>
        TryRead(name, includingFile, _binaries, path => _readBinary(path), out _, out contents, out error);

    /// <summary>
    /// Reads a ".binary" file from disk, or returns null if it doesn't exist.
    /// </summary>
    /// <param name="fullPath">The file's full path.</param>
    /// <exception cref="IOException">The file can't be read, or is far too large for a C64.</exception>
    public static byte[]? ReadBinaryFromDisk(string fullPath) =>
        CanRead(fullPath, "the file is far larger than the C64's memory.") ? File.ReadAllBytes(fullPath) : null;

    #endregion

    #region Private Methods

    // Whether a file exists. One that's too large is an error instead.
    private static bool CanRead(string fullPath, string tooLarge)
    {
        var file = new FileInfo(fullPath);
        if (!file.Exists) return false;
        return file.Length <= _maxFileLength ? true : throw new IOException(tooLarge);
    }

    private static bool TryRead<T>(
        string name, string? includingFile, Dictionary<string, T[]?> cache, Func<string, T[]?> read,
        out string fullPath, out T[] contents, out string? error)
    {
        fullPath = string.Empty;
        contents = [];
        error = null;

        try
        {
            string? folder = Path.GetDirectoryName(includingFile);
            if (folder == null && !Path.IsPathFullyQualified(name))
            {
                error = $"\"{name}\" can't be found until this file is saved, because included files are looked for in the same folder.";
                return false;
            }

            fullPath = folder != null ? Path.GetFullPath(name, folder) : Path.GetFullPath(name);

            // Just opening a source file reads what it includes, so a file from somewhere else
            // must not be able to make this computer sign in to a server of its choosing.
            if (fullPath.StartsWith(@"\\") && !string.Equals(Path.GetPathRoot(fullPath), Path.GetPathRoot(includingFile), StringComparison.OrdinalIgnoreCase))
            {
                error = $"\"{name}\" is on a network share, which is only allowed when the file that includes it is on the same share.";
                return false;
            }

            if (!cache.TryGetValue(fullPath, out T[]? found))
            {
                found = read(fullPath);
                cache[fullPath] = found;
            }

            contents = found ?? [];
            if (found == null) error = $"\"{name}\" wasn't found. It should be at {fullPath}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            error = $"\"{name}\" can't be read: {ex.Message}";
        }
        return error == null;
    }

    #endregion
}
