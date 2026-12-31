// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using ReadyCode.C64U;
using ReadyCode.Transfer;
using Xunit;

namespace ReadyCode.Tests;

public sealed class FileCopierTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ReadyCodeCopyTests", Guid.NewGuid().ToString("N"));
    private readonly string _pc;
    private readonly string _device;
    private readonly FakeFtpServer _server;
    private readonly List<CopyProgress> _progress = [];
    private readonly List<string> _questions = [];

    public FileCopierTests()
    {
        _pc = Directory.CreateDirectory(Path.Combine(_root, "pc")).FullName;
        _device = Directory.CreateDirectory(Path.Combine(_root, "device")).FullName;
        Directory.CreateDirectory(Path.Combine(_device, "Usb0"));
        Directory.CreateDirectory(Path.Combine(_pc, "to"));
        _server = new FakeFtpServer(_device);
    }

    public void Dispose()
    {
        _server.Dispose();
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private string Write(string relativePath, int size = 10, byte fill = 1)
    {
        string path = Path.Combine(_root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        byte[] data = new byte[size];
        Array.Fill(data, fill);
        File.WriteAllBytes(path, data);
        return path;
    }

    private async Task<C64UFtpClient> ConnectAsync()
    {
        var client = new C64UFtpClient();
        await client.ConnectAsync("127.0.0.1", _server.Port);
        return client;
    }

    private FileCopier Copier(ICopyLocation from, ICopyLocation to, ConflictChoice choice = ConflictChoice.Cancel, bool all = false)
        => new(from, to, p => { lock (_progress) _progress.Add(p); }, c =>
        {
            _questions.Add(c.Existing.Name);
            return Task.FromResult(new ConflictAnswer(choice, all));
        });

    private Task<CopyResult> CopyLocal(string path, string folder, ConflictChoice choice = ConflictChoice.Cancel, bool all = false)
        => Copier(new LocalCopyLocation(), new LocalCopyLocation(), choice, all)
            .CopyAsync([LocalCopyLocation.Describe(path)!], folder, CancellationToken.None);

    private string To => Path.Combine(_pc, "to");

    [Fact]
    public async Task LocalFolder_IsCopiedWithEverythingInside()
    {
        Write("pc/games/a.prg", 300_000);
        Write("pc/games/sub/b.prg", 5);
        Directory.CreateDirectory(Path.Combine(_pc, "games", "empty"));

        var result = await CopyLocal(Path.Combine(_pc, "games"), To);

        Assert.Equal(new CopyResult(2, 0, result.Failures, false), result);
        Assert.Empty(result.Failures);
        Assert.Equal(300_000, new FileInfo(Path.Combine(To, "games", "a.prg")).Length);
        Assert.True(File.Exists(Path.Combine(To, "games", "sub", "b.prg")));
        Assert.True(Directory.Exists(Path.Combine(To, "games", "empty")));
        Assert.Equal(100, _progress[^1].Percent);
        Assert.Equal(_progress.Select(p => p.BytesDone).Order(), _progress.Select(p => p.BytesDone));
    }

    [Fact]
    public async Task LocalFile_KeepsItsModifiedTime()
    {
        string path = Write("pc/a.prg");
        var time = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(path, time);
        await CopyLocal(path, To);
        Assert.Equal(time, File.GetLastWriteTimeUtc(Path.Combine(To, "a.prg")));
    }

    [Theory]
    [InlineData(ConflictChoice.Replace, 1, 0, false, 1)]
    [InlineData(ConflictChoice.Skip, 0, 1, false, 2)]
    [InlineData(ConflictChoice.Cancel, 0, 0, true, 2)]
    public async Task ExistingFile_FollowsTheAnswer(ConflictChoice choice, int copied, int skipped, bool cancelled, byte contents)
    {
        string path = Write("pc/a.prg", fill: 1);
        Write("pc/to/A.PRG", fill: 2);
        var result = await CopyLocal(path, To, choice);
        Assert.Equal((copied, skipped, cancelled), (result.FilesCopied, result.FilesSkipped, result.WasCancelled));
        Assert.Equal(contents, File.ReadAllBytes(Path.Combine(To, "a.prg"))[0]);
        Assert.Single(_questions);
        Assert.Single(Directory.GetFiles(To));
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 3)]
    public async Task ApplyToAll_AsksOnlyOnce(bool all, int questions)
    {
        foreach (string name in new[] { "a", "b", "c" }) { Write($"pc/games/{name}"); Write($"pc/to/games/{name}"); }
        await CopyLocal(Path.Combine(_pc, "games"), To, ConflictChoice.Replace, all);
        Assert.Equal(questions, _questions.Count);
    }

    [Fact]
    public async Task CopyingIntoTheSameFolder_MakesASecondCopy()
    {
        string path = Write("pc/a.prg");
        await CopyLocal(path, _pc);
        await CopyLocal(path, _pc);
        Assert.True(File.Exists(Path.Combine(_pc, "a - Copy.prg")));
        Assert.True(File.Exists(Path.Combine(_pc, "a - Copy (2).prg")));
        Assert.Empty(_questions);
    }

    [Fact]
    public async Task FolderIntoItself_IsRefused()
    {
        Write("pc/games/sub/a.prg");
        var result = await CopyLocal(Path.Combine(_pc, "games"), Path.Combine(_pc, "games", "sub"));
        Assert.Single(result.Failures);
        Assert.Single(Directory.GetFileSystemEntries(Path.Combine(_pc, "games", "sub")));
    }

    [Fact]
    public async Task OneFailure_DoesNotStopTheRest()
    {
        Write("pc/games/a.prg");
        Write("pc/games/b.prg");
        Directory.CreateDirectory(Path.Combine(To, "games", "a.prg"));
        var result = await CopyLocal(Path.Combine(_pc, "games"), To);
        Assert.Equal("a.prg", Assert.Single(result.Failures).Name);
        Assert.Equal(1, result.FilesCopied);
        Assert.True(File.Exists(Path.Combine(To, "games", "b.prg")));
    }

    [Fact]
    public async Task Upload_CopiesFoldersToTheDevice()
    {
        Write("pc/games/a.prg", 50_000, 7);
        Write("pc/games/sub/b.prg", 3);
        using var client = await ConnectAsync();
        var result = await Copier(new LocalCopyLocation(), new C64UCopyLocation(client))
            .CopyAsync([LocalCopyLocation.Describe(Path.Combine(_pc, "games"))!], "/Usb0", CancellationToken.None);

        Assert.Empty(result.Failures);
        Assert.Equal(2, result.FilesCopied);
        Assert.Equal(File.ReadAllBytes(Path.Combine(_pc, "games", "a.prg")), File.ReadAllBytes(Path.Combine(_device, "Usb0", "games", "a.prg")));
        Assert.True(File.Exists(Path.Combine(_device, "Usb0", "games", "sub", "b.prg")));
        Assert.Equal(100, _progress[^1].Percent);
    }

    [Fact]
    public async Task Download_CopiesFoldersFromTheDevice()
    {
        Write("device/Usb0/games/a.prg", 50_000, 7);
        Write("device/Usb0/games/sub/b.prg", 3);
        using var client = await ConnectAsync();
        var result = await Copier(new C64UCopyLocation(client), new LocalCopyLocation())
            .CopyAsync([new CopyEntry("/Usb0/games", "games", true, 0)], To, CancellationToken.None);

        Assert.Empty(result.Failures);
        Assert.Equal(File.ReadAllBytes(Path.Combine(_device, "Usb0", "games", "a.prg")), File.ReadAllBytes(Path.Combine(To, "games", "a.prg")));
        Assert.True(File.Exists(Path.Combine(To, "games", "sub", "b.prg")));
    }

    [Fact]
    public async Task CopyOnTheDevice_MakesASecondCopy()
    {
        Write("device/Usb0/a.prg", 20_000, 9);
        using var client = await ConnectAsync();
        var place = new C64UCopyLocation(client);
        var result = await Copier(place, place).CopyAsync([new CopyEntry("/Usb0/a.prg", "a.prg", false, 20_000)], "/Usb0", CancellationToken.None);
        Assert.Equal(1, result.FilesCopied);
        Assert.Equal(20_000, new FileInfo(Path.Combine(_device, "Usb0", "a - Copy.prg")).Length);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Cancel_StopsPartWay_LeavesNoPartFile_AndTheConnectionStillWorks(bool upload)
    {
        Write("pc/big.d81", 800_000);
        Write("device/Usb0/big.d81.source", 800_000);
        _server.DelayPerBlock = 15;
        using var client = await ConnectAsync();
        using var cancel = new CancellationTokenSource(600);
        var device = new C64UCopyLocation(client);
        var timer = System.Diagnostics.Stopwatch.StartNew();

        var result = upload
            ? await Copier(new LocalCopyLocation(), device).CopyAsync([LocalCopyLocation.Describe(Path.Combine(_pc, "big.d81"))!], "/Usb0", cancel.Token)
            : await Copier(device, new LocalCopyLocation()).CopyAsync([new CopyEntry("/Usb0/big.d81.source", "big.d81", false, 800_000)], To, cancel.Token);

        Assert.True(result.WasCancelled);
        Assert.Equal(0, result.FilesCopied);
        Assert.True(timer.ElapsedMilliseconds < 5000, $"Took {timer.ElapsedMilliseconds} ms to stop.");
        Assert.Empty(Directory.GetFiles(To));
        Assert.Equal(["big.d81.source"], (await client.ListDirectoryAsync("/Usb0")).Select(f => f.Name));
        Assert.Equal(2, _server.Connections);
    }

    [Fact]
    public async Task FailedReplace_KeepsTheOldFile()
    {
        Write("device/Usb0/a.prg", 100, 5);
        string path = Write("pc/a.prg", 200, 6);
        using var client = await ConnectAsync();
        // Something else has the file open, so the server refuses the upload.
        using (File.OpenRead(Path.Combine(_device, "Usb0", "a.prg")))
        {
            var result = await Copier(new LocalCopyLocation(), new C64UCopyLocation(client), ConflictChoice.Replace)
                .CopyAsync([LocalCopyLocation.Describe(path)!], "/Usb0", CancellationToken.None);
            Assert.Single(result.Failures);
        }
        Assert.Equal(5, File.ReadAllBytes(Path.Combine(_device, "Usb0", "a.prg"))[0]);
    }

    [Fact]
    public async Task OperationsOnOneConnection_WaitForEachOther()
    {
        Write("device/Usb0/a.prg", 40_000, 3);
        using var client = await ConnectAsync();
        var downloads = Enumerable.Range(0, 4).Select(_ => client.DownloadBytesAsync("/Usb0/a.prg")).ToList();
        var listing = client.ListDirectoryAsync("/Usb0");
        foreach (var data in await Task.WhenAll(downloads)) Assert.Equal(40_000, data.Length);
        Assert.Single(await listing);
    }

    [Theory]
    [InlineData("game.prg", "game.prg")]
    [InlineData("what?.prg", "what_.prg")]
    [InlineData("..", "_")]
    [InlineData("..\\evil.exe", ".._evil.exe")]
    [InlineData("a:b*c.", "a_b_c")]
    [InlineData("CON.prg", "_CON.prg")]
    [InlineData("console.prg", "console.prg")]
    public void NamesFromTheDevice_AreMadeSafeForWindows(string name, string expected)
        => Assert.Equal(expected, LocalCopyLocation.ToWindowsName(name));

    [Theory]
    [InlineData("NYE2027", false, "NYE2027.prg")]
    [InlineData("GAME.PRG", false, "GAME.PRG")]
    [InlineData("MUSIC.ASM", true, "MUSIC.ASM")]
    [InlineData("SCORES", true, "SCORES.seq")]
    public void DiskFiles_GetAnExtensionOutside(string name, bool isSequential, string expected)
        => Assert.Equal(expected, new DiskFile(name, [], isSequential).OutsideName);

    [Fact]
    public async Task DiskFile_IsCopiedOut_AndAsksBeforeReplacing()
    {
        var file = new DiskFile("A", [1, 8, 5], false);
        var entry = new CopyEntry("disk.d64", file.OutsideName, false, 3, DiskFile: file);
        for (int i = 0; i < 2; i++)
            await Copier(new DiskFileCopyLocation(file), new LocalCopyLocation(), ConflictChoice.Skip).CopyAsync([entry], To, CancellationToken.None);
        Assert.Equal(file.Contents, File.ReadAllBytes(Path.Combine(To, "A.prg")));
        Assert.Single(_questions);
    }
}
