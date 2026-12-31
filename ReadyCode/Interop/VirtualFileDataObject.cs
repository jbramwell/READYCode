// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using ReadyCode.Transfer;

namespace ReadyCode.Interop;

/// <summary>
/// Offers files that don't exist on this PC to Windows, for the clipboard or a drag. Windows asks
/// for the list and then each file's contents only when the user pastes or drops, so nothing is
/// downloaded before then.
/// </summary>
/// <remarks>
/// WPF's own DataObject can't be used: it has no way to offer the contents of more than one file.
/// Windows often asks for things that aren't on offer, so every method answers with a result code
/// instead of throwing. That is why this uses its own <see cref="IWindowsDataObject"/>: the .NET
/// version of the interface can only say no by throwing. WPF still needs the .NET version when this is
/// dragged over READYCode's own window, so both are here, and Windows is always given the first.
/// </remarks>
[ComVisible(true)]
public sealed class VirtualFileDataObject : IWindowsDataObject, IDataObject, IDataObjectAsyncCapability, ICustomQueryInterface
{
    #region Private Fields

    private const int _descriptorSize = 592;
    private const int _descriptorNameOffset = 72;
    private const int _maxNameLength = 259;
    private const int _sOk = 0;
    private const int _notImplemented = unchecked((int)0x80004001);
    private const int _badFormat = unchecked((int)0x80040064);
    private const int _badIndex = unchecked((int)0x80040068);
    private const int _badMedium = unchecked((int)0x80040069);
    private const int _adviseNotSupported = unchecked((int)0x80040003);
    private const int _outOfMemory = unchecked((int)0x8007000E);
    private const int _nameTooLong = unchecked((int)0x800700CE);
    private const int _cancelled = unchecked((int)0x800704C7);
    private const int _dragDropDrop = 0x00040100;
    private const int _dragDropCancel = 0x00040101;
    private const int _dragDropUseDefaultCursors = 0x00040102;
    private const int _copyEffect = 1;

    private static readonly short _descriptorFormat = RegisterFormat("FileGroupDescriptorW");
    private static readonly short _contentsFormat = RegisterFormat("FileContents");
    private static readonly short _preferredEffectFormat = RegisterFormat("Preferred DropEffect");

    private readonly Func<IReadOnlyList<CopyEntry>?> _listFiles;
    private readonly Func<CopyEntry, byte[]?> _readFile;
    private readonly Action _finished;
    private IReadOnlyList<CopyEntry>? _files;
    private bool _isInOperation;

    #endregion

    #region Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="VirtualFileDataObject"/> class.
    /// </summary>
    /// <param name="listFiles">
    /// Lists everything on offer, folders before their contents. Each name is relative, with
    /// backslashes, such as "Games\Pong.prg". Returns null if the user cancelled.
    /// </param>
    /// <param name="readFile">Gets one file's contents, or null if the user cancelled.</param>
    /// <param name="finished">Called when Windows says it has finished copying.</param>
    public VirtualFileDataObject(Func<IReadOnlyList<CopyEntry>?> listFiles, Func<CopyEntry, byte[]?> readFile, Action finished)
    {
        _listFiles = listFiles;
        _readFile = readFile;
        _finished = finished;
    }

    #endregion

    #region Public Methods

    /// <summary>Puts this object on the Windows clipboard.</summary>
    public void CopyToClipboard() => Marshal.ThrowExceptionForHR(OleSetClipboard(this));

    /// <summary>Gets whether this object is still what's on the Windows clipboard.</summary>
    public bool IsOnClipboard() => OleIsCurrentClipboard(this) == _sOk;

    /// <summary>
    /// Takes this object off the clipboard if it's still there, since nothing can supply the
    /// files once the application has closed.
    /// </summary>
    public void RemoveFromClipboard()
    {
        if (IsOnClipboard()) _ = OleSetClipboard(null);
    }

    /// <summary>
    /// Drags this object with the mouse until the user drops it or presses Escape. Only copying
    /// is allowed, so another program can never ask for the original to be deleted.
    /// </summary>
    /// <param name="showFeedback">
    /// Called as the mouse moves over something that accepts the drop. Returns true if it set the
    /// mouse pointer itself.
    /// </param>
    /// <returns>True if something accepted the drop.</returns>
    public bool Drag(Func<bool> showFeedback)
        => DoDragDrop(this, new DropSource(showFeedback), _copyEffect, out int effect) == _dragDropDrop && effect != 0;

    #endregion

    #region Interface Implementations

    /// <inheritdoc/>
    public int GetData(ref FORMATETC format, out STGMEDIUM medium)
    {
        medium = default;
        int check = QueryGetData(ref format);
        if (check != _sOk) return check;

        if (format.cfFormat == _preferredEffectFormat)
        {
            medium = ToMemory(BitConverter.GetBytes(_copyEffect));
            return _sOk;
        }

        _files ??= _listFiles();
        if (_files == null) return _cancelled;
        if (format.cfFormat == _descriptorFormat)
        {
            if (_files.Any(f => f.Name.Length > _maxNameLength)) return _nameTooLong;
            medium = ToMemory(BuildDescriptors(_files));
            return _sOk;
        }

        int index = format.lindex == -1 && _files.Count == 1 ? 0 : format.lindex;
        if (index < 0 || index >= _files.Count) return _badIndex;
        byte[]? contents = _files[index].IsFolder ? [] : _readFile(_files[index]);
        if (contents == null) return _cancelled;

        if (format.tymed.HasFlag(TYMED.TYMED_ISTREAM))
        {
            medium.tymed = TYMED.TYMED_ISTREAM;
            medium.unionmember = SHCreateMemStream(contents, contents.Length);
            if (medium.unionmember == IntPtr.Zero) return _outOfMemory;
        }
        else
        {
            medium = ToMemory(contents);
        }
        return _sOk;
    }

    /// <inheritdoc/>
    public int QueryGetData(ref FORMATETC format)
    {
        bool isContents = format.cfFormat == _contentsFormat;
        if (!isContents && format.cfFormat != _descriptorFormat && format.cfFormat != _preferredEffectFormat) return _badFormat;
        var allowed = isContents ? TYMED.TYMED_ISTREAM | TYMED.TYMED_HGLOBAL : TYMED.TYMED_HGLOBAL;
        return (format.tymed & allowed) == 0 ? _badMedium : _sOk;
    }

    /// <inheritdoc/>
    public int EnumFormatEtc(DATADIR direction, out IEnumFORMATETC? enumerator)
    {
        enumerator = null;
        if (direction != DATADIR.DATADIR_GET) return _notImplemented;
        FORMATETC[] formats =
        [
            Format(_descriptorFormat, TYMED.TYMED_HGLOBAL, -1),
            Format(_contentsFormat, TYMED.TYMED_ISTREAM, -1),
            Format(_preferredEffectFormat, TYMED.TYMED_HGLOBAL, -1),
        ];
        return SHCreateStdEnumFmtEtc((uint)formats.Length, formats, out enumerator);
    }

    /// <inheritdoc/>
    public int GetDataHere(ref FORMATETC format, ref STGMEDIUM medium) => _notImplemented;

    /// <inheritdoc/>
    public int GetCanonicalFormatEtc(ref FORMATETC formatIn, out FORMATETC formatOut)
    {
        formatOut = formatIn;
        formatOut.ptd = IntPtr.Zero;
        return 0x00040130; // DATA_S_SAMEFORMATETC
    }

    /// <inheritdoc/>
    public int SetData(ref FORMATETC formatIn, ref STGMEDIUM medium, bool release)
    {
        // Windows stores notes here, such as how a copy went. Nothing needs them, so they are
        // accepted and thrown away. When release is true, freeing them is this object's job.
        if (release) ReleaseStgMedium(ref medium);
        return _sOk;
    }

    /// <inheritdoc/>
    public int DAdvise(ref FORMATETC format, uint flags, IntPtr adviseSink, out int connection)
    {
        connection = 0;
        return _adviseNotSupported;
    }

    /// <inheritdoc/>
    public int DUnadvise(int connection) => _adviseNotSupported;

    /// <inheritdoc/>
    public int EnumDAdvise(out IntPtr enumAdvise)
    {
        enumAdvise = IntPtr.Zero;
        return _adviseNotSupported;
    }

    // Both interfaces have the same ID, so this makes sure Windows gets the one that doesn't throw.
    CustomQueryInterfaceResult ICustomQueryInterface.GetInterface(ref Guid iid, out IntPtr pointer)
    {
        pointer = IntPtr.Zero;
        if (iid != typeof(IWindowsDataObject).GUID) return CustomQueryInterfaceResult.NotHandled;
        pointer = Marshal.GetComInterfaceForObject(this, typeof(IWindowsDataObject), CustomQueryInterfaceMode.Ignore);
        return CustomQueryInterfaceResult.Handled;
    }

    // The .NET version, for WPF. It asks what is on offer first, so it doesn't meet a refusal.
    void IDataObject.GetData(ref FORMATETC format, out STGMEDIUM medium) => Marshal.ThrowExceptionForHR(GetData(ref format, out medium));

    void IDataObject.GetDataHere(ref FORMATETC format, ref STGMEDIUM medium) => Marshal.ThrowExceptionForHR(GetDataHere(ref format, ref medium));

    void IDataObject.SetData(ref FORMATETC formatIn, ref STGMEDIUM medium, bool release) => Marshal.ThrowExceptionForHR(SetData(ref formatIn, ref medium, release));

    IEnumFORMATETC IDataObject.EnumFormatEtc(DATADIR direction)
    {
        Marshal.ThrowExceptionForHR(EnumFormatEtc(direction, out var enumerator));
        return enumerator!;
    }

    int IDataObject.DAdvise(ref FORMATETC format, ADVF advf, IAdviseSink adviseSink, out int connection)
        => DAdvise(ref format, 0, IntPtr.Zero, out connection);

    void IDataObject.DUnadvise(int connection) => Marshal.ThrowExceptionForHR(DUnadvise(connection));

    int IDataObject.EnumDAdvise(out IEnumSTATDATA? enumAdvise)
    {
        enumAdvise = null;
        return _adviseNotSupported;
    }

    // Saying yes to these lets File Explorer copy in the background instead of freezing.
    int IDataObjectAsyncCapability.SetAsyncMode(int isAsync) => _sOk;

    int IDataObjectAsyncCapability.GetAsyncMode(out int isAsync)
    {
        isAsync = -1; // VARIANT_TRUE
        return _sOk;
    }

    int IDataObjectAsyncCapability.StartOperation(IntPtr bindContext)
    {
        _isInOperation = true;
        return _sOk;
    }

    int IDataObjectAsyncCapability.InOperation(out int isInOperation)
    {
        isInOperation = _isInOperation ? -1 : 0;
        return _sOk;
    }

    int IDataObjectAsyncCapability.EndOperation(int result, IntPtr bindContext, uint effects)
    {
        _isInOperation = false;
        _finished();
        return _sOk;
    }

    #endregion

    #region Private Methods

    private static short RegisterFormat(string name) => unchecked((short)RegisterClipboardFormat(name));

    private static FORMATETC Format(short format, TYMED medium, int index)
        => new() { cfFormat = format, dwAspect = DVASPECT.DVASPECT_CONTENT, lindex = index, ptd = IntPtr.Zero, tymed = medium };

    // A FILEGROUPDESCRIPTORW: a count, then one FILEDESCRIPTORW for each file.
    private static byte[] BuildDescriptors(IReadOnlyList<CopyEntry> files)
    {
        const uint hasAttributes = 0x4, hasSize = 0x40, isUnicode = 0x80000000;
        const uint folderAttribute = 0x10, normalAttribute = 0x80;

        byte[] data = new byte[4 + files.Count * _descriptorSize];
        BitConverter.TryWriteBytes(data, files.Count);
        for (int i = 0; i < files.Count; i++)
        {
            var file = files[i];
            var descriptor = data.AsSpan(4 + i * _descriptorSize, _descriptorSize);
            BitConverter.TryWriteBytes(descriptor, hasAttributes | isUnicode | (file.IsFolder ? 0 : hasSize));
            BitConverter.TryWriteBytes(descriptor[36..], file.IsFolder ? folderAttribute : normalAttribute);
            BitConverter.TryWriteBytes(descriptor[64..], (uint)(file.Size >> 32));
            BitConverter.TryWriteBytes(descriptor[68..], (uint)file.Size);
            Encoding.Unicode.GetBytes(file.Name, descriptor[_descriptorNameOffset..]);
        }
        return data;
    }

    private static STGMEDIUM ToMemory(byte[] data)
    {
        IntPtr handle = GlobalAlloc(0x0002, (nuint)Math.Max(data.Length, 1)); // GMEM_MOVEABLE
        if (handle == IntPtr.Zero) throw new OutOfMemoryException();
        Marshal.Copy(data, 0, GlobalLock(handle), data.Length);
        GlobalUnlock(handle);
        return new STGMEDIUM { tymed = TYMED.TYMED_HGLOBAL, unionmember = handle };
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterClipboardFormat(string name);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GlobalAlloc(uint flags, nuint size);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GlobalLock(IntPtr handle);

    [DllImport("kernel32.dll")]
    private static extern bool GlobalUnlock(IntPtr handle);

    [DllImport("shlwapi.dll")]
    private static extern IntPtr SHCreateMemStream(byte[] data, int size);

    [DllImport("shell32.dll")]
    private static extern int SHCreateStdEnumFmtEtc(uint count, FORMATETC[] formats, out IEnumFORMATETC? enumerator);

    [DllImport("ole32.dll")]
    private static extern void ReleaseStgMedium(ref STGMEDIUM medium);

    [DllImport("ole32.dll")]
    private static extern int OleSetClipboard(IWindowsDataObject? data);

    [DllImport("ole32.dll")]
    private static extern int OleIsCurrentClipboard(IWindowsDataObject data);

    [DllImport("ole32.dll")]
    private static extern int DoDragDrop(IWindowsDataObject data, IDropSource source, int allowedEffects, out int effect);

    #endregion

    #region Private Types

    [ComImport, Guid("00000121-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDropSource
    {
        [PreserveSig] int QueryContinueDrag(int escapePressed, int keyState);
        [PreserveSig] int GiveFeedback(int effect);
    }

    private sealed class DropSource(Func<bool> showFeedback) : IDropSource
    {
        public int QueryContinueDrag(int escapePressed, int keyState)
            => escapePressed != 0 ? _dragDropCancel
            : (keyState & 1) == 0 ? _dragDropDrop // The left button has been let go.
            : _sOk;

        public int GiveFeedback(int effect)
            => effect != 0 && showFeedback() ? _sOk : _dragDropUseDefaultCursors;
    }

    #endregion
}

/// <summary>The Windows IDataObject interface, with every method returning its result code.</summary>
[ComImport, Guid("0000010E-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IWindowsDataObject
{
    /// <summary>Gets the data in one format.</summary>
    [PreserveSig] int GetData(ref FORMATETC format, out STGMEDIUM medium);

    /// <summary>Gets the data into memory the caller supplies.</summary>
    [PreserveSig] int GetDataHere(ref FORMATETC format, ref STGMEDIUM medium);

    /// <summary>Gets whether a format is on offer.</summary>
    [PreserveSig] int QueryGetData(ref FORMATETC format);

    /// <summary>Gets the simplest format that gives the same data.</summary>
    [PreserveSig] int GetCanonicalFormatEtc(ref FORMATETC formatIn, out FORMATETC formatOut);

    /// <summary>Stores data in this object.</summary>
    [PreserveSig] int SetData(ref FORMATETC formatIn, ref STGMEDIUM medium, [MarshalAs(UnmanagedType.Bool)] bool release);

    /// <summary>Lists the formats on offer.</summary>
    [PreserveSig] int EnumFormatEtc(DATADIR direction, out IEnumFORMATETC? enumerator);

    /// <summary>Asks to be told when the data changes.</summary>
    [PreserveSig] int DAdvise(ref FORMATETC format, uint flags, IntPtr adviseSink, out int connection);

    /// <summary>Stops being told when the data changes.</summary>
    [PreserveSig] int DUnadvise(int connection);

    /// <summary>Lists who is told when the data changes.</summary>
    [PreserveSig] int EnumDAdvise(out IntPtr enumAdvise);
}

/// <summary>Lets the program receiving files fetch them in the background.</summary>
[ComImport, Guid("3D8B0590-F691-11D2-8EA9-006097DF5BD4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IDataObjectAsyncCapability
{
    /// <summary>Turns background copying on or off.</summary>
    [PreserveSig] int SetAsyncMode(int isAsync);

    /// <summary>Gets whether background copying is allowed.</summary>
    [PreserveSig] int GetAsyncMode(out int isAsync);

    /// <summary>Called when a background copy starts.</summary>
    [PreserveSig] int StartOperation(IntPtr bindContext);

    /// <summary>Gets whether a background copy is running.</summary>
    [PreserveSig] int InOperation(out int isInOperation);

    /// <summary>Called when a background copy ends.</summary>
    [PreserveSig] int EndOperation(int result, IntPtr bindContext, uint effects);
}
