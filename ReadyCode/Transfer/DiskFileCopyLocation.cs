// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.IO;

namespace ReadyCode.Transfer;

/// <summary>One file inside a disk image, as somewhere to copy from. Nothing can be copied to it.</summary>
/// <param name="file">The file.</param>
public sealed class DiskFileCopyLocation(DiskFile file) : ICopyLocation
{
    /// <inheritdoc/>
    public bool IsRemote => false;

    /// <inheritdoc/>
    public string Combine(string folder, string name) => name;

    /// <inheritdoc/>
    public string ParentOf(string path) => "";

    /// <inheritdoc/>
    public string MakeValidName(string name) => name;

    /// <inheritdoc/>
    public Task<IReadOnlyList<CopyEntry>> ListAsync(string folder, CancellationToken cancellationToken) => throw new NotSupportedException();

    /// <inheritdoc/>
    public Task CreateFolderAsync(string path, CancellationToken cancellationToken) => throw new NotSupportedException();

    /// <inheritdoc/>
    public Task<Stream> OpenReadAsync(string path, IProgress<long> progress, CancellationToken cancellationToken)
        => Task.FromResult<Stream>(new MemoryStream(file.Contents, writable: false));

    /// <inheritdoc/>
    public Task WriteAsync(string path, Stream contents, DateTime? modified, IProgress<long> progress, CancellationToken cancellationToken)
        => throw new NotSupportedException();
}
