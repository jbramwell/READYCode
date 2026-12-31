// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using ReadyCode.Interop;
using ReadyCode.Transfer;
using Xunit;

namespace ReadyCode.Tests;

public class VirtualFileDataObjectTests
{
    private int _lists;

    private VirtualFileDataObject Create(Func<CopyEntry, byte[]?> read) => new(() =>
    {
        _lists++;
        return [new("/games", "games", true, 0), new("/games/a.prg", "games\\a.prg", false, 5_000_000_000)];
    }, read, () => { });

    private static FORMATETC Format(string name, TYMED medium, int index = -1) => new()
    {
        cfFormat = unchecked((short)System.Windows.DataFormats.GetDataFormat(name).Id),
        dwAspect = DVASPECT.DVASPECT_CONTENT, lindex = index, tymed = medium,
    };

    private static byte[] ReadMemory(STGMEDIUM medium)
    {
        byte[] data = new byte[(int)GlobalSize(medium.unionmember)];
        Marshal.Copy(GlobalLock(medium.unionmember), data, 0, data.Length);
        return data;
    }

    [Fact]
    public void Descriptors_DescribeEachFile_AndAreListedOnce()
    {
        var data = Create(_ => []);
        Assert.Equal(0, _lists);
        var format = Format("FileGroupDescriptorW", TYMED.TYMED_HGLOBAL);
        data.GetData(ref format, out _);
        data.GetData(ref format, out var medium);
        byte[] bytes = ReadMemory(medium);

        Assert.Equal(1, _lists);
        Assert.Equal(2, BitConverter.ToInt32(bytes, 0));
        Assert.Equal(0x10u, BitConverter.ToUInt32(bytes, 4 + 36));
        Assert.Equal(5_000_000_000, ((long)BitConverter.ToUInt32(bytes, 4 + 592 + 64) << 32) + BitConverter.ToUInt32(bytes, 4 + 592 + 68));
        Assert.StartsWith("games\\a.prg\0", Encoding.Unicode.GetString(bytes, 4 + 592 + 72, 520));
    }

    [Fact]
    public void Contents_AreReadOnRequest()
    {
        var data = Create(f => Encoding.ASCII.GetBytes(f.Path));
        var format = Format("FileContents", TYMED.TYMED_ISTREAM | TYMED.TYMED_HGLOBAL, 1);
        data.GetData(ref format, out var medium);
        Assert.Equal(TYMED.TYMED_ISTREAM, medium.tymed);
        var stream = (IStream)Marshal.GetObjectForIUnknown(medium.unionmember);
        byte[] buffer = new byte[100];
        stream.Read(buffer, buffer.Length, IntPtr.Zero);
        Assert.StartsWith("/games/a.prg\0", Encoding.ASCII.GetString(buffer));
    }

    [Fact]
    public void Cancelling_TellsWindowsTheUserCancelled()
    {
        var data = Create(_ => null);
        var format = Format("FileContents", TYMED.TYMED_ISTREAM, 1);
        Assert.Equal(unchecked((int)0x800704C7), data.GetData(ref format, out _));
    }

    [Fact]
    public void NotesFromWindows_AreAccepted()
    {
        var format = Format("Performed DropEffect", TYMED.TYMED_HGLOBAL);
        var medium = new STGMEDIUM { tymed = TYMED.TYMED_HGLOBAL, unionmember = GlobalAlloc(2, 4) };
        Assert.Equal(0, Create(_ => []).SetData(ref format, ref medium, true));
    }

    [Fact]
    public void OtherFormats_AreRefused()
    {
        var format = Format("Text", TYMED.TYMED_HGLOBAL);
        Assert.NotEqual(0, Create(_ => []).QueryGetData(ref format));
        Assert.NotEqual(0, Create(_ => []).GetData(ref format, out _));
    }

    [DllImport("kernel32.dll")] private static extern IntPtr GlobalAlloc(uint flags, nuint size);
    [DllImport("kernel32.dll")] private static extern nuint GlobalSize(IntPtr handle);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalLock(IntPtr handle);
}
