// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.IO;

namespace ReadyCode.Transfer;

/// <summary>A file or folder that can be copied.</summary>
/// <param name="Path">The full path in the location it belongs to.</param>
/// <param name="Name">The name without its folder.</param>
/// <param name="IsFolder">Whether this is a folder.</param>
/// <param name="Size">The size in bytes, or 0 for a folder.</param>
/// <param name="Modified">When it was last changed, or null if that isn't known.</param>
/// <param name="DiskFile">The file inside a disk image that this stands for, or null for an ordinary one.</param>
public sealed record CopyEntry(string Path, string Name, bool IsFolder, long Size, DateTime? Modified = null, DiskFile? DiskFile = null);

/// <summary>A file inside a disk image, already read.</summary>
/// <param name="Name">Its name on the disk.</param>
/// <param name="Contents">Its contents.</param>
/// <param name="IsSequential">Whether it's a SEQ file, not a PRG.</param>
public sealed record DiskFile(string Name, byte[] Contents, bool IsSequential)
{
    /// <summary>
    /// Gets the name to give this file outside the disk image. Disk names have no extension, so a
    /// program gets ".prg" and anything else ".seq", unless the name already ends in one.
    /// </summary>
    public string OutsideName =>
        !IsSequential ? (Name.EndsWith(".prg", StringComparison.OrdinalIgnoreCase) ? Name : Name + ".prg")
        : System.IO.Path.HasExtension(Name) ? Name : Name + ".seq";
}

/// <summary>How far a copy has got.</summary>
/// <param name="CurrentName">The file being copied, or null while the files are being counted.</param>
/// <param name="FilesDone">How many files are finished, including skipped and failed ones.</param>
/// <param name="FilesTotal">How many files there are in total.</param>
/// <param name="BytesDone">How many bytes are finished.</param>
/// <param name="BytesTotal">How many bytes there are in total.</param>
public sealed record CopyProgress(string? CurrentName, int FilesDone, int FilesTotal, long BytesDone, long BytesTotal)
{
    /// <summary>Gets the progress from 0 to 100, by size, or by number of files if they are all empty.</summary>
    public double Percent =>
        BytesTotal > 0 ? Math.Clamp(100.0 * BytesDone / BytesTotal, 0, 100)
        : FilesTotal > 0 ? 100.0 * FilesDone / FilesTotal
        : 0;
}

/// <summary>What to do about a file that already exists at the destination.</summary>
public enum ConflictChoice
{
    /// <summary>Replace the existing file.</summary>
    Replace,

    /// <summary>Leave the existing file alone and carry on with the next one.</summary>
    Skip,

    /// <summary>Stop the whole copy.</summary>
    Cancel,
}

/// <summary>The answer to a <see cref="CopyConflict"/>.</summary>
/// <param name="Choice">What to do.</param>
/// <param name="ApplyToAll">Whether to do the same for every later conflict in this copy.</param>
public sealed record ConflictAnswer(ConflictChoice Choice, bool ApplyToAll);

/// <summary>A file that is about to be copied over an existing one.</summary>
/// <param name="Source">The file being copied.</param>
/// <param name="Existing">The file already at the destination.</param>
public sealed record CopyConflict(CopyEntry Source, CopyEntry Existing);

/// <summary>Something that could not be copied.</summary>
/// <param name="Name">The file or folder's name.</param>
/// <param name="Message">Why it failed.</param>
public sealed record CopyFailure(string Name, string Message);

/// <summary>What happened in a copy.</summary>
/// <param name="FilesCopied">How many files were copied.</param>
/// <param name="FilesSkipped">How many files were skipped because they already existed.</param>
/// <param name="Failures">What could not be copied, and why.</param>
/// <param name="WasCancelled">Whether the copy was stopped before it finished.</param>
public sealed record CopyResult(int FilesCopied, int FilesSkipped, IReadOnlyList<CopyFailure> Failures, bool WasCancelled);

/// <summary>Somewhere files can be copied from and to: this PC or the C64 Ultimate.</summary>
public interface ICopyLocation
{
    /// <summary>Gets whether reading and writing go over the network, so are what progress should measure.</summary>
    bool IsRemote { get; }

    /// <summary>Gets the path of an item in a folder.</summary>
    string Combine(string folder, string name);

    /// <summary>Gets the folder an item is in.</summary>
    string ParentOf(string path);

    /// <summary>Gets the nearest name to the given one that is allowed here.</summary>
    string MakeValidName(string name);

    /// <summary>Lists what is directly inside a folder.</summary>
    Task<IReadOnlyList<CopyEntry>> ListAsync(string folder, CancellationToken cancellationToken);

    /// <summary>Creates a folder.</summary>
    Task CreateFolderAsync(string path, CancellationToken cancellationToken);

    /// <summary>Opens a file's contents, reporting the bytes read so far.</summary>
    Task<Stream> OpenReadAsync(string path, IProgress<long> progress, CancellationToken cancellationToken);

    /// <summary>
    /// Writes a file, replacing any existing one and reporting the bytes written so far. If it
    /// fails or is cancelled, no half-written file is left behind.
    /// </summary>
    Task WriteAsync(string path, Stream contents, DateTime? modified, IProgress<long> progress, CancellationToken cancellationToken);
}
