// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.IO;
using System.Net;
using FluentFTP;

namespace ReadyCode.C64U;

/// <summary>
/// Client for browsing and managing files on the Commodore 64 Ultimate's FTP file service.
/// Operations share one connection, so they run one at a time: a second one waits for the first.
/// </summary>
public class C64UFtpClient : IDisposable
{
    #region Private Fields

    private sealed class ByteProgress(IProgress<long> inner) : IProgress<FtpProgress>
    {
        public void Report(FtpProgress value) => inner.Report(value.TransferredBytes);
    }

    private readonly SemaphoreSlim _gate = new(1, 1);
    private AsyncFtpClient? _client;
    private string _host = "";
    private int _port;
    private bool _isDisposed;

    #endregion

    #region Public Methods

    /// <summary>
    /// Connects to the C64 Ultimate's FTP server on the given host, using its default
    /// "admin" account with a blank password.
    /// </summary>
    /// <param name="host">The C64 Ultimate's host name or IP address (no scheme or path).</param>
    /// <param name="port">The FTP port.</param>
    public async Task ConnectAsync(string host, int port = 21)
    {
        if (string.IsNullOrWhiteSpace(host))
            throw new InvalidOperationException("The C64 Ultimate URL has not been configured. Set it in Settings - Preferences.");

        _host = host;
        _port = port;
        _client = await OpenAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Lists the immediate children of the given remote directory.
    /// </summary>
    /// <param name="path">The full remote directory path.</param>
    /// <param name="cancellationToken">Stops the operation.</param>
    /// <returns>The child files and folders, folders first, then alphabetically by name.</returns>
    public async Task<List<(string Name, string FullPath, bool IsFolder, long Size)>> ListDirectoryAsync(string path, CancellationToken cancellationToken = default)
    {
        var items = await RunAsync(client => client.GetListing(path, cancellationToken), cancellationToken).ConfigureAwait(false);

        return items
            .Where(i => i.Type == FtpObjectType.File || i.Type == FtpObjectType.Directory)
            .Select(i => (i.Name, i.FullName, i.Type == FtpObjectType.Directory, i.Size))
            .OrderBy(i => !i.Item3)
            .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Downloads a remote file's contents as a byte array.
    /// </summary>
    /// <param name="path">The full remote file path.</param>
    /// <param name="progress">Receives the number of bytes downloaded so far, or null.</param>
    /// <param name="cancellationToken">Stops the operation.</param>
    public async Task<byte[]> DownloadBytesAsync(string path, IProgress<long>? progress = null, CancellationToken cancellationToken = default)
    {
        return await RunAsync(async client =>
        {
            using var contents = new MemoryStream();
            if (!await client.DownloadStream(contents, path, 0, progress == null ? null : new ByteProgress(progress), cancellationToken).ConfigureAwait(false))
                throw new IOException("The C64 Ultimate did not send the file.");
            return contents.ToArray();
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Uploads a byte array to the server, overwriting any existing file at that path.
    /// </summary>
    /// <param name="path">The full remote file path to write to.</param>
    /// <param name="data">The file contents to upload.</param>
    public async Task UploadBytesAsync(string path, byte[] data)
    {
        using var contents = new MemoryStream(data, writable: false);
        await UploadStreamAsync(path, contents).ConfigureAwait(false);
    }

    /// <summary>
    /// Uploads a stream to the server, overwriting any existing file at that path.
    /// </summary>
    /// <param name="path">The full remote file path to write to.</param>
    /// <param name="contents">The file contents to upload.</param>
    /// <param name="progress">Receives the number of bytes uploaded so far, or null.</param>
    /// <param name="cancellationToken">Stops the operation.</param>
    public async Task UploadStreamAsync(string path, Stream contents, IProgress<long>? progress = null, CancellationToken cancellationToken = default)
    {
        await RunAsync(async client =>
        {
            var status = await client.UploadStream(contents, path, FtpRemoteExists.Overwrite, false,
                progress == null ? null : new ByteProgress(progress), cancellationToken).ConfigureAwait(false);
            return status == FtpStatus.Failed ? throw new IOException("The C64 Ultimate did not accept the file.") : status;
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Creates a new remote directory.
    /// </summary>
    /// <param name="path">The full remote directory path to create.</param>
    /// <param name="cancellationToken">Stops the operation.</param>
    public Task CreateFolderAsync(string path, CancellationToken cancellationToken = default)
        => RunAsync(client => client.CreateDirectory(path, cancellationToken), cancellationToken);

    /// <summary>
    /// Deletes a remote file.
    /// </summary>
    /// <param name="path">The full remote file path to delete.</param>
    public Task DeleteFileAsync(string path)
        => RunAsync(async client => { await client.DeleteFile(path).ConfigureAwait(false); return true; });

    /// <summary>
    /// Deletes a remote directory and all of its contents.
    /// </summary>
    /// <param name="path">The full remote directory path to delete.</param>
    public Task DeleteFolderAsync(string path)
        => RunAsync(async client => { await client.DeleteDirectory(path).ConfigureAwait(false); return true; });

    /// <summary>
    /// Renames or moves a remote file or directory.
    /// </summary>
    /// <param name="oldPath">The current full remote path.</param>
    /// <param name="newPath">The new full remote path.</param>
    public Task RenameAsync(string oldPath, string newPath)
        => RunAsync(async client => { await client.Rename(oldPath, newPath).ConfigureAwait(false); return true; });

    /// <summary>
    /// Disconnects from the server.
    /// </summary>
    public async Task DisconnectAsync()
    {
        if (_client == null) return;
        await _client.Disconnect().ConfigureAwait(false);
    }

    /// <summary>
    /// Disconnects and releases the underlying FTP connection.
    /// </summary>
    public void Dispose()
    {
        _isDisposed = true;
        _client?.Dispose();
        _client = null;
        GC.SuppressFinalize(this);
    }

    #endregion

    #region Private Methods

    private async Task<AsyncFtpClient> OpenAsync()
    {
        var client = new AsyncFtpClient(_host, new NetworkCredential("admin", ""), _port, null, null);
        try
        {
            await client.Connect().ConfigureAwait(false);
            return client;
        }
        catch (Exception ex)
        {
            client.Dispose();
            throw new InvalidOperationException($"Could not connect to the C64 Ultimate at '{_host}': {ex.Message}", ex);
        }
    }

    // Runs one operation once any earlier one has finished.
    private async Task<T> RunAsync<T>(Func<AsyncFtpClient, Task<T>> operation, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_client == null || !_client.IsConnected)
                throw new InvalidOperationException("Not connected to the C64 Ultimate's FTP server.");
            var running = operation(_client);
            try
            {
                // Doesn't wait for the server when cancelled: it may still be working through what
                // it has already been sent.
                return await running.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Closing the connection below makes it fail. Nobody needs to hear about that.
                _ = running.ContinueWith(t => _ = t.Exception, TaskScheduler.Default);
                throw;
            }
        }
        catch (Exception) when (cancellationToken.IsCancellationRequested)
        {
            // Stopping part way through a file leaves the old connection out of step with the
            // server, so carry on with a new one.
            await ReconnectAsync().ConfigureAwait(false);
            throw new OperationCanceledException(cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task ReconnectAsync()
    {
        if (_isDisposed) return;
        _client?.Dispose();
        _client = null;
        try
        {
            var client = await OpenAsync().ConfigureAwait(false);
            if (_isDisposed) client.Dispose(); else _client = client;
        }
        catch (InvalidOperationException)
        {
            // The next operation reports that there's no connection.
        }
    }

    #endregion
}
