// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Sockets;
using System.Text;

namespace ReadyCode.Tests;

/// <summary>
/// A small FTP server over a folder, standing in for the C64 Ultimate. Only does what the client uses.
/// </summary>
internal sealed class FakeFtpServer : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly string _root;

    public FakeFtpServer(string root)
    {
        _root = root;
        _listener.Start();
        _ = AcceptAsync();
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    /// <summary>Gets or sets how long to wait after each 4 KB, to make a transfer slow enough to stop.</summary>
    public int DelayPerBlock { get; set; }

    public int Connections { get; private set; }

    public void Dispose() => _listener.Stop();

    private async Task AcceptAsync()
    {
        try
        {
            while (true)
            {
                var client = await _listener.AcceptTcpClientAsync();
                Connections++;
                _ = Task.Run(() => ServeAsync(client));
            }
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException or InvalidOperationException) { }
    }

    private async Task ServeAsync(TcpClient client)
    {
        TcpListener? passive = null;
        try
        {
            using var _ = client;
            var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.UTF8);
            async Task Say(string text) => await stream.WriteAsync(Encoding.UTF8.GetBytes(text + "\r\n"));
            string folder = "/", renameFrom = "";
            string Full(string path) => (path.StartsWith('/') ? path : folder.TrimEnd('/') + "/" + path);
            string Local(string path) => Path.Combine(_root, Full(path).Trim('/').Replace('/', Path.DirectorySeparatorChar));

            await Say("220 Ready");
            while (await reader.ReadLineAsync() is { } line)
            {
                int space = line.IndexOf(' ');
                string command = (space < 0 ? line : line[..space]).ToUpperInvariant();
                string argument = space < 0 ? "" : line[(space + 1)..];
                switch (command)
                {
                    case "USER": await Say("331 Password"); break;
                    case "PASS": await Say("230 In"); break;
                    case "SYST": await Say("215 UNIX Type: L8"); break;
                    case "TYPE": case "NOOP": await Say("200 OK"); break;
                    case "PWD": await Say($"257 \"{folder}\""); break;
                    case "CWD":
                        if (Directory.Exists(Local(argument))) { folder = Full(argument); await Say("250 OK"); }
                        else await Say("550 No such folder");
                        break;
                    case "SIZE":
                        await Say(File.Exists(Local(argument)) ? $"213 {new FileInfo(Local(argument)).Length}" : "550 No such file");
                        break;
                    case "MKD": Directory.CreateDirectory(Local(argument)); await Say($"257 \"{argument}\""); break;
                    case "DELE":
                        try { File.Delete(Local(argument)); await Say("250 OK"); }
                        catch (IOException) { await Say("550 File is in use"); }
                        break;
                    case "RNFR": renameFrom = Local(argument); await Say("350 To?"); break;
                    case "RNTO": File.Move(renameFrom, Local(argument)); await Say("250 OK"); break;
                    case "PASV":
                        passive?.Stop();
                        passive = new TcpListener(IPAddress.Loopback, 0);
                        // Small, like a real device's, so a stopped upload isn't already all here.
                        passive.Server.ReceiveBufferSize = 8192;
                        passive.Start();
                        int port = ((IPEndPoint)passive.LocalEndpoint).Port;
                        await Say($"227 Passive (127,0,0,1,{port / 256},{port % 256})");
                        break;
                    case "LIST":
                    case "NLST":
                    case "RETR":
                    case "STOR":
                        string path = Local(argument.StartsWith('-') ? folder : argument.Length > 0 ? argument : folder);
                        if (command == "RETR" && !File.Exists(path)) { await Say("550 No such file"); break; }
                        if (command == "STOR" && File.Exists(path))
                        {
                            bool isFree = true;
                            try { File.Open(path, FileMode.Open, FileAccess.Write, FileShare.None).Dispose(); }
                            catch (IOException) { isFree = false; }
                            if (!isFree) { await Say("550 File is in use"); break; }
                        }
                        await Say("150 Here it comes");
                        using (var data = await passive!.AcceptTcpClientAsync())
                        {
                            var wire = data.GetStream();
                            if (command == "NLST")
                            {
                                foreach (string item in Directory.GetFileSystemEntries(path))
                                    await wire.WriteAsync(Encoding.UTF8.GetBytes(Path.GetFileName(item) + "\r\n"));
                            }
                            else if (command == "LIST")
                            {
                                foreach (var item in new DirectoryInfo(path).EnumerateFileSystemInfos())
                                    await wire.WriteAsync(Encoding.UTF8.GetBytes(
                                        $"{(item is DirectoryInfo ? 'd' : '-')}rw-rw-rw- 1 user ftp {(item as FileInfo)?.Length ?? 0,10} Jan 01 2025 {item.Name}\r\n"));
                            }
                            else
                            {
                                await using Stream file = command == "RETR" ? File.OpenRead(path) : File.Create(path);
                                var (from, to) = command == "RETR" ? (file, (Stream)wire) : (wire, file);
                                byte[] block = new byte[4096];
                                int read;
                                while ((read = await from.ReadAsync(block)) > 0)
                                {
                                    await to.WriteAsync(block.AsMemory(0, read));
                                    if (DelayPerBlock > 0) await Task.Delay(DelayPerBlock);
                                }
                            }
                        }
                        await Say("226 Done");
                        break;
                    case "QUIT": await Say("221 Bye"); return;
                    default: await Say($"502 {command} is not supported"); break;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException) { }
        finally { passive?.Stop(); }
    }
}
