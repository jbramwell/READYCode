// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.IO;

namespace ReadyCode.Transfer;

/// <summary>Files and folders on this PC.</summary>
public sealed class LocalCopyLocation : ICopyLocation
{
    #region Private Fields

    private const int _bufferSize = 128 * 1024;

    private static readonly string[] _reservedNames =
        ["CON", "PRN", "AUX", "NUL", .. Enumerable.Range(1, 9).SelectMany(n => new[] { $"COM{n}", $"LPT{n}" })];

    #endregion

    #region Public Properties

    /// <inheritdoc/>
    public bool IsRemote => false;

    #endregion

    #region Public Methods

    /// <summary>Describes a file or folder, or returns null if it no longer exists.</summary>
    /// <param name="path">The full path.</param>
    public static CopyEntry? Describe(string path)
    {
        string trimmed = Path.TrimEndingDirectorySeparator(path);
        if (Directory.Exists(trimmed))
        {
            string name = Path.GetFileName(trimmed);
            return new CopyEntry(trimmed, name.Length > 0 ? name : trimmed, IsFolder: true, 0);
        }
        var file = new FileInfo(trimmed);
        return file.Exists ? new CopyEntry(trimmed, file.Name, IsFolder: false, file.Length, file.LastWriteTimeUtc) : null;
    }

    /// <summary>
    /// Gets the nearest name to the given one that Windows allows. Names on the C64 Ultimate can
    /// hold characters Windows doesn't, and must never be able to point outside the target folder.
    /// </summary>
    /// <param name="name">The name to check.</param>
    public static string ToWindowsName(string name)
    {
        char[] invalid = Path.GetInvalidFileNameChars();
        string safe = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).TrimEnd('.', ' ');
        if (safe.Length == 0) return "_";
        return _reservedNames.Contains(safe.Split('.')[0].TrimEnd(), StringComparer.OrdinalIgnoreCase) ? "_" + safe : safe;
    }

    /// <inheritdoc/>
    public string Combine(string folder, string name) => Path.Combine(folder, name);

    /// <inheritdoc/>
    public string ParentOf(string path) => Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(path)) ?? path;

    /// <inheritdoc/>
    public string MakeValidName(string name) => ToWindowsName(name);

    /// <inheritdoc/>
    public Task<IReadOnlyList<CopyEntry>> ListAsync(string folder, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var entries = new List<CopyEntry>();
        foreach (var item in new DirectoryInfo(folder).EnumerateFileSystemInfos())
        {
            // A linked folder can lead back to one of its own parents, which would never end.
            if (item is DirectoryInfo { LinkTarget: not null }) continue;
            entries.Add(item is FileInfo file
                ? new CopyEntry(file.FullName, file.Name, IsFolder: false, file.Length, file.LastWriteTimeUtc)
                : new CopyEntry(item.FullName, item.Name, IsFolder: true, 0));
        }
        return Task.FromResult<IReadOnlyList<CopyEntry>>(entries);
    }

    /// <inheritdoc/>
    public Task CreateFolderAsync(string path, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Directory.CreateDirectory(path);
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task<Stream> OpenReadAsync(string path, IProgress<long> progress, CancellationToken cancellationToken)
        => Task.FromResult<Stream>(new FileStream(path, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete, _bufferSize, useAsync: true));

    /// <inheritdoc/>
    public async Task WriteAsync(string path, Stream contents, DateTime? modified, IProgress<long> progress, CancellationToken cancellationToken)
    {
        // Written under another name first, so stopping part way never damages an existing file.
        string partial = $"{path}.{Guid.NewGuid():N}.partial";
        try
        {
            await using (var output = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, _bufferSize, useAsync: true))
            {
                byte[] buffer = new byte[_bufferSize];
                long written = 0;
                int read;
                while ((read = await contents.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    progress.Report(written += read);
                }
            }
            if (modified is { } time) File.SetLastWriteTimeUtc(partial, time);
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(partial, path, overwrite: true);
        }
        catch
        {
            try { File.Delete(partial); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    #endregion
}
