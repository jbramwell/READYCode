// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.IO;
using ReadyCode.C64U;

namespace ReadyCode.Transfer;

/// <summary>Files and folders on the C64 Ultimate, over FTP.</summary>
/// <param name="client">The connected client to use.</param>
public sealed class C64UCopyLocation(C64UFtpClient client) : ICopyLocation
{
    // Passes progress on, and remembers whether any of the file has been sent.
    private sealed class StartedProgress(IProgress<long> inner) : IProgress<long>
    {
        public bool HasStarted { get; private set; }

        public void Report(long value)
        {
            HasStarted |= value > 0;
            inner.Report(value);
        }
    }

    /// <inheritdoc/>
    public bool IsRemote => true;

    /// <inheritdoc/>
    public string Combine(string folder, string name) => $"{folder.TrimEnd('/')}/{name}";

    /// <inheritdoc/>
    public string ParentOf(string path)
    {
        string trimmed = path.TrimEnd('/');
        int slash = trimmed.LastIndexOf('/');
        return slash <= 0 ? "/" : trimmed[..slash];
    }

    /// <inheritdoc/>
    public string MakeValidName(string name) => name.Replace('/', '_');

    /// <inheritdoc/>
    public async Task<IReadOnlyList<CopyEntry>> ListAsync(string folder, CancellationToken cancellationToken)
    {
        var items = await client.ListDirectoryAsync(folder, cancellationToken).ConfigureAwait(false);
        return items.Where(i => i.Name is not ("." or ".."))
            .Select(i => new CopyEntry(i.FullPath, i.Name, i.IsFolder, i.IsFolder ? 0 : i.Size)).ToList();
    }

    /// <inheritdoc/>
    public Task CreateFolderAsync(string path, CancellationToken cancellationToken)
        => client.CreateFolderAsync(path, cancellationToken);

    /// <inheritdoc/>
    public async Task<Stream> OpenReadAsync(string path, IProgress<long> progress, CancellationToken cancellationToken)
        => new MemoryStream(await client.DownloadBytesAsync(path, progress, cancellationToken).ConfigureAwait(false), writable: false);

    /// <inheritdoc/>
    public async Task WriteAsync(string path, Stream contents, DateTime? modified, IProgress<long> progress, CancellationToken cancellationToken)
    {
        var started = new StartedProgress(progress);
        try
        {
            await client.UploadStreamAsync(path, contents, started, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // Don't leave half a file on the C64 Ultimate looking like a whole one. If nothing was
            // sent, any file there is the old one, so it stays.
            if (started.HasStarted) await RemovePartFileAsync(path, cancellationToken.IsCancellationRequested ? 8 : 1).ConfigureAwait(false);
            throw;
        }
    }

    // The C64 Ultimate can hold the file open for a moment after an upload is stopped, so this
    // tries a few times. If it still can't be removed, the original problem matters more.
    private async Task RemovePartFileAsync(string path, int attempts)
    {
        for (int attempt = 0; attempt < attempts; attempt++)
        {
            try
            {
                await client.DeleteFileAsync(path).ConfigureAwait(false);
                return;
            }
            catch
            {
                await Task.Delay(500).ConfigureAwait(false);
            }
        }
    }
}
