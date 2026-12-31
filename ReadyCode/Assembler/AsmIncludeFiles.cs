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
/// Finds and reads the files a source file includes, each at most once, so that every pass over
/// the source sees the same text.
/// </summary>
/// <param name="readFile">Reads a file, or null to read from disk.</param>
internal sealed class AsmIncludeFiles(AsmFileReader? readFile)
{
    #region Private Fields

    // Assembly source is far smaller than this. The limit stops a wrong name, such as a video
    // file's, from freezing the editor while it's being typed.
    private const long _maxFileLength = 4 * 1024 * 1024;

    private readonly AsmFileReader _readFile = readFile ?? ReadFromDisk;
    private readonly Dictionary<string, string[]?> _files = new(StringComparer.OrdinalIgnoreCase);

    #endregion

    #region Public Methods

    /// <summary>
    /// Reads an assembly source file from disk, or returns null if it doesn't exist.
    /// </summary>
    /// <param name="fullPath">The file's full path.</param>
    /// <exception cref="IOException">The file can't be read, or is too large to be source code.</exception>
    public static string? ReadFromDisk(string fullPath)
    {
        var file = new FileInfo(fullPath);
        if (!file.Exists) return null;
        if (file.Length > _maxFileLength) throw new IOException("the file is too large to be assembly source.");
        return File.ReadAllText(fullPath);
    }

    /// <summary>
    /// Reads an included file.
    /// </summary>
    /// <param name="name">The path as written in the source. A relative one starts from the including file's folder.</param>
    /// <param name="includingFile">The full path of the file with the ".include", or null if it was never saved.</param>
    /// <param name="fullPath">The included file's full path.</param>
    /// <param name="lines">The included file's lines.</param>
    /// <param name="error">Why the file can't be included, when this returns false.</param>
    /// <returns>Whether the file was read.</returns>
    public bool TryRead(string name, string? includingFile, out string fullPath, out string[] lines, out string? error)
    {
        fullPath = string.Empty;
        lines = [];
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

            if (!_files.TryGetValue(fullPath, out string[]? found))
            {
                found = _readFile(fullPath) is { } text ? AsmSourceReader.SplitLines(text) : null;
                _files[fullPath] = found;
            }

            lines = found ?? [];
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
