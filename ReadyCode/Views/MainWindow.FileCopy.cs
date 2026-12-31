// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using ReadyCode.C64U;
using ReadyCode.Interop;
using ReadyCode.Models;
using ReadyCode.Transfer;
using ReadyCode.ViewModels;

namespace ReadyCode.Views;

// Copying files between this PC, the C64 Ultimate and Windows File Explorer, for copy/paste and
// drag and drop: the progress window, the clipboard, and handing C64 Ultimate files to Windows.
public partial class MainWindow
{
    #region Private Fields

    // The only copy running, if any. One at a time keeps the status bar and the FTP connection simple.
    private CopyProgressWindow? _copyWindow;

    // A file on the clipboard that isn't on this PC as such: one on the C64 Ultimate, or inside a
    // disk image. Windows asks the data object for it; pasting inside READYCode uses the entry.
    private VirtualFileDataObject? _virtualClipboard;
    private CopyEntry? _virtualClipboardEntry;

    // True while a row from either tree is being dragged, so the window doesn't treat it as files
    // coming in from Windows.
    private bool _isTreeDrag;

    // True while that drag is over a folder in its own tree, where dropping moves instead of copies.
    private bool _isTreeDropMove;

    // What the status bar says about files being dragged in from Windows, or null if nothing.
    private string? _dropHint;

    private const string _c64uPlaceName = "the C64 Ultimate";

    #endregion

    #region Copying

    // Copies with a progress window, reports the outcome, and returns whether any file was copied.
    private async Task<bool> RunCopyAsync(ICopyLocation source, IReadOnlyList<CopyEntry> items, string from,
        ICopyLocation destination, string targetFolder, string to)
    {
        if (items.Count == 0 || !TryStartCopy(from, to, out var window)) return false;

        CopyResult result;
        try
        {
            async Task<ConflictAnswer> AskAsync(CopyConflict conflict) => await Dispatcher.InvokeAsync(() =>
            {
                var question = new CopyConflictWindow(conflict) { Owner = window.IsVisible ? window : this };
                question.ShowDialog();
                return question.Answer;
            });

            var copier = new FileCopier(source, destination, window.Report, AskAsync);
            result = await Task.Run(() => copier.CopyAsync(items, targetFolder, window.Token));
        }
        catch (Exception ex)
        {
            result = new CopyResult(0, 0, [new CopyFailure(items[0].Name, ex.Message)], WasCancelled: false);
        }
        await window.FinishAsync();
        _copyWindow = null;
        ReportCopyResult(result, to);
        return result.FilesCopied > 0 || items.Any(i => i.IsFolder);
    }

    private bool TryStartCopy(string from, string to, out CopyProgressWindow window)
    {
        window = null!;
        if (_copyWindow != null)
        {
            ViewModel.SetStatus("Another copy is still running. Wait for it to finish, or cancel it.", StatusType.Warning);
            return false;
        }
        _copyWindow = window = new CopyProgressWindow(from, to, text => ViewModel.SetStatus(text)) { Owner = this };
        window.Show();
        return true;
    }

    private void ReportCopyResult(CopyResult result, string to)
    {
        string copied = CountFiles(result.FilesCopied);
        string skipped = result.FilesSkipped > 0 ? $" {CountFiles(result.FilesSkipped)} skipped." : "";

        if (result.WasCancelled)
            ViewModel.SetStatus($"Copy cancelled. {copied} copied to {to} before it stopped.{skipped}", StatusType.Warning);
        else if (result.Failures.Count > 0)
            ViewModel.SetStatus($"{copied} copied to {to}.{skipped} {result.Failures.Count:N0} could not be copied.", StatusType.Error);
        else
            ViewModel.SetStatus($"{copied} copied to {to}.{skipped}");

        if (result.Failures.Count == 0) return;
        const int maxShown = 10;
        string details = string.Join("\n", result.Failures.Take(maxShown).Select(f => $"{f.Name}: {f.Message}"));
        if (result.Failures.Count > maxShown) details += $"\n...and {result.Failures.Count - maxShown:N0} more.";
        MessageBox.Show(this, $"These could not be copied:\n\n{details}", "Copy Failed", MessageBoxButton.OK, MessageBoxImage.Error);
    }

    private static string CountFiles(int count) => count == 1 ? "1 file" : $"{count:N0} files";

    private static List<CopyEntry> DescribeLocal(IEnumerable<string?> paths)
        => paths.Where(p => !string.IsNullOrEmpty(p)).Select(p => LocalCopyLocation.Describe(p!)).OfType<CopyEntry>().ToList();

    private static CopyEntry DescribeC64U(C64UFileItem item)
        => item.IsVirtual ? DescribeDiskFile(item.Name, item.Content!, item.Kind, item.SourcePath!)
            : new(item.FullPath, item.Name, item.IsFolder, item.IsFolder ? 0 : item.Size);

    // A file inside a disk image. Its path only says which image it came from.
    private static CopyEntry DescribeDiskFile(string name, byte[] contents, C64UFileKind kind, string diskImagePath)
    {
        var file = new DiskFile(name, contents, IsSequential: kind is not (C64UFileKind.Prg or C64UFileKind.Ml));
        return new CopyEntry(diskImagePath, file.OutsideName, IsFolder: false, contents.Length, DiskFile: file);
    }

    private static CopyEntry DescribeDiskFile(FileTreeItem item)
        => DescribeDiskFile(item.Name, item.Content!, item.Kind, item.SourcePath!);

    // Where to copy a file from, given that it's on the C64 Ultimate or inside a disk image, and
    // what to call that place. Returns false if that needs a connection there isn't one for.
    private bool TryGetVirtualSource(CopyEntry item, out ICopyLocation source, out string from)
    {
        source = null!;
        from = DescribePlace(item);
        if (item.DiskFile is { } file) source = new DiskFileCopyLocation(file);
        else if (TryGetC64U(out var client)) source = new C64UCopyLocation(client);
        return source != null;
    }

    private static string DescribePlace(CopyEntry item)
        => item.DiskFile == null ? _c64uPlaceName : $"\"{Path.GetFileName(item.Path)}\"";

    private static string DescribeFolder(string path)
    {
        string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
        return name.Length > 0 ? $"\"{name}\"" : path;
    }

    private async Task CopyToLocalFolderAsync(IReadOnlyList<CopyEntry> items, string targetFolder)
    {
        var local = new LocalCopyLocation();
        string from = items.Count > 0 ? DescribeFolder(local.ParentOf(items[0].Path)) : "";
        if (await RunCopyAsync(local, items, from, local, targetFolder, DescribeFolder(targetFolder)))
            RefreshLocalFolder(targetFolder);
    }

    private async Task CopyVirtualToLocalFolderAsync(CopyEntry item, string targetFolder)
    {
        if (!TryGetVirtualSource(item, out var source, out string from)) return;
        if (await RunCopyAsync(source, [item], from,
                new LocalCopyLocation(), targetFolder, DescribeFolder(targetFolder)))
            RefreshLocalFolder(targetFolder);
    }

    private async Task CopyToC64UFolderAsync(ICopyLocation source, IReadOnlyList<CopyEntry> items, string from, string targetFolder)
    {
        if (!TryGetC64U(out var client)) return;
        if (await RunCopyAsync(source, items, from, new C64UCopyLocation(client), targetFolder, $"\"{targetFolder}\" on {_c64uPlaceName}"))
            await RefreshC64UNode(targetFolder);
    }

    private async Task CopyVirtualToC64UFolderAsync(CopyEntry item, string targetFolder)
    {
        if (TryGetVirtualSource(item, out var source, out string from)) await CopyToC64UFolderAsync(source, [item], from, targetFolder);
    }

    private Task UploadToC64UFolderAsync(IReadOnlyList<CopyEntry> items, string targetFolder)
    {
        var local = new LocalCopyLocation();
        string from = items.Count > 0 ? DescribeFolder(local.ParentOf(items[0].Path)) : "";
        return CopyToC64UFolderAsync(local, items, from, targetFolder);
    }

    private bool TryGetC64U(out C64UFtpClient client)
    {
        client = ViewModel.C64UFtp!;
        if (client != null) return true;
        ViewModel.SetStatus("Connect to the C64 Ultimate first.", StatusType.Warning);
        return false;
    }

    private void RefreshLocalFolder(string folder)
    {
        if (FindItemByPath(folder) is { } item)
        {
            item.RefreshChildren();
            item.IsExpanded = true;
        }
        else
        {
            ViewModel.RefreshRootItems();
        }
    }

    #endregion

    #region Clipboard

    private void CopyC64UItemToClipboard(C64UFileItem item)
    {
        if (!item.IsNew && !item.IsEmptyDiskNote) CopyVirtualToClipboard(DescribeC64U(item));
    }

    private void CopyLocalDiskFileToClipboard(FileTreeItem item)
    {
        if (item.IsVirtual && !item.IsEmptyDiskNote) CopyVirtualToClipboard(DescribeDiskFile(item));
    }

    private void LocalDiskEntryContextCopy_Click(object sender, RoutedEventArgs e)
    {
        if (GetContextItem(sender) is { } item) CopyLocalDiskFileToClipboard(item);
    }

    private void CopyVirtualToClipboard(CopyEntry entry)
    {
        try
        {
            var data = CreateWindowsDataObject(entry);
            data.CopyToClipboard();
            _virtualClipboard = data;
            _virtualClipboardEntry = entry;
            ViewModel.SetStatus($"\"{entry.DiskFile?.Name ?? entry.Name}\" is ready to paste.");
        }
        catch (System.Runtime.InteropServices.COMException ex)
        {
            ViewModel.SetStatus($"Could not use the clipboard: {ex.Message}", StatusType.Error);
        }
    }

    private bool HasVirtualClipboard() => _virtualClipboard?.IsOnClipboard() == true;

    private bool CanPasteFiles() => HasVirtualClipboard() || Clipboard.ContainsFileDropList();

    // The folder a paste onto this row goes into: the folder itself, or the one a file is in.
    private static string GetC64UPasteFolder(C64UFileItem item)
        => item.IsFolder ? item.FullPath : GetC64UParentPath(item.IsVirtual ? item.SourcePath! : item.FullPath);

    private async Task PasteToC64UFolderAsync(string targetFolder)
    {
        if (HasVirtualClipboard())
        {
            await CopyVirtualToC64UFolderAsync(_virtualClipboardEntry!, targetFolder);
            return;
        }
        if (Clipboard.ContainsFileDropList())
            await UploadToC64UFolderAsync(DescribeLocal(Clipboard.GetFileDropList().Cast<string?>()), targetFolder);
    }

    private void C64UContextCopy_Click(object sender, RoutedEventArgs e)
    {
        if (GetC64UContextItem(sender) is { } item) CopyC64UItemToClipboard(item);
    }

    private async void C64UContextPaste_Click(object sender, RoutedEventArgs e)
    {
        if (GetC64UContextItem(sender) is { } item) await PasteOntoC64UItemAsync(item);
    }

    #endregion

    #region Disk Images

    private static string ExplainUnsupportedDiskImage(string name)
        => $"READYCode can't add files to {Path.GetExtension(name)} disk images, only .d64 and .d81.";

    // Disk images can only hold files, and not other disk images.
    private static bool CanGoInDiskImage(string name, bool isFolder)
        => !isFolder && !FileClassifier.Classify(name, isFolder: false).IsDiskImageKind() && !FileClassifier.IsUnsupportedDiskImage(name);

    private static bool RejectForDiskImage(string name, bool isFolder)
    {
        if (CanGoInDiskImage(name, isFolder)) return false;
        MessageBox.Show($"\"{name}\" is a {(isFolder ? "folder" : "disk image")}, so it can't be added to a disk image.",
            "Add File Failed", MessageBoxButton.OK, MessageBoxImage.Warning);
        return true;
    }

    // One go at adding files to a disk image, and how it's going.
    private sealed class DiskImageBatch(string imageName, int total)
    {
        public string ImageName => imageName;
        public int Total => total;
        public int Added { get; set; }
        public int Skipped { get; set; }
        public bool WasCancelled { get; set; }

        // The answer to give for every file that already exists, once the user has chosen one.
        public ConflictChoice? ChoiceForAll { get; set; }
    }

    // Works out a disk image's new bytes with a file added, and the file as stored. If the image
    // already has a file of that name, asks first. Returns null if the user skips it or cancels.
    private (byte[] Image, D64Entry Entry)? AddToDiskImage(byte[] image, string imagePath, DiskImageEntry file, DiskImageBatch batch)
    {
        var disk = DiskImage.ForKind(FileClassifier.Classify(imagePath, isFolder: false));
        if (disk.FindEntry(image, file.Name) is { } existing)
        {
            switch (batch.ChoiceForAll ?? AskAboutDiskImageConflict(existing, imagePath, file, batch))
            {
                case ConflictChoice.Skip: batch.Skipped++; return null;
                case ConflictChoice.Cancel: batch.WasCancelled = true; return null;
            }
            image = disk.DeleteEntry(image, existing.Name);
        }

        var kind = FileClassifier.Classify(file.Name + ".prg", isFolder: false, () => file.Data);
        image = disk.AddEntry(image, file.Name, kind, file.Data, file.IsSequential);
        return (image, disk.FindEntry(image, file.Name)!);
    }

    private ConflictChoice AskAboutDiskImageConflict(D64Entry existing, string imagePath, DiskImageEntry file, DiskImageBatch batch)
    {
        var conflict = new CopyConflict(new CopyEntry("", file.Name, IsFolder: false, file.Data.Length),
            new CopyEntry(imagePath, existing.Name, IsFolder: false, existing.Content.Length));
        var question = new CopyConflictWindow(conflict, isOnlyFile: batch.Total == 1,
            hasUnsavedEdits: FindDiskImageTab(imagePath, existing.Name)?.IsModified == true) { Owner = this };
        question.ShowDialog();
        if (question.Answer.ApplyToAll) batch.ChoiceForAll = question.Answer.Choice;
        return question.Answer.Choice;
    }

    private EditorTab? FindDiskImageTab(string imagePath, string entryName)
        => ViewModel.OpenTabs.FirstOrDefault(t => t.VirtualSourceId == $"{imagePath}!{entryName}");

    // Shows a replaced file's new contents if it's open, unless that would lose edits.
    private void ReloadDiskImageTab(string imagePath, D64Entry entry)
    {
        if (FindDiskImageTab(imagePath, entry.Name) is not { IsModified: false } tab) return;
        FillTab(tab, entry.Kind, entry.Content, asHex: tab.IsHexMode || entry.Kind == C64UFileKind.Ml);
        if (tab == ViewModel.ActiveTab) ActivateTab(tab);
        tab.IsModified = false;
    }

    private void AddFilesToLocalDiskImage(IReadOnlyList<string> paths, FileTreeItem diskImage)
    {
        var batch = new DiskImageBatch(diskImage.Name, paths.Count);
        foreach (string path in paths)
        {
            if (RejectForDiskImage(Path.GetFileName(path), Directory.Exists(path))) continue;
            if (TryReadForDiskImage(path) is { } source) AddFileToLocalDiskImage(source, diskImage, batch);
            if (batch.WasCancelled) break;
        }
        ReportAddedToDiskImage(batch);
    }

    private async Task AddFilesToC64UDiskImageAsync(IReadOnlyList<string> paths, C64UFileItem diskImage)
    {
        var batch = new DiskImageBatch(diskImage.Name, paths.Count);
        foreach (string path in paths)
        {
            string name = Path.GetFileName(path);
            if (RejectForDiskImage(name, Directory.Exists(path))) continue;
            ViewModel.SetStatus($"Adding \"{name}\" to \"{diskImage.Name}\"...");
            if (TryReadForDiskImage(path) is { } source) await AddFileToC64UDiskImageAsync(source, diskImage, batch);
            if (batch.WasCancelled) break;
        }
        ReportAddedToDiskImage(batch);
    }

    // Adds a file that's on the C64 Ultimate, or inside another disk image, to a disk image there.
    private async Task AddVirtualToC64UDiskImageAsync(CopyEntry file, C64UFileItem diskImage)
    {
        if (RejectForDiskImage(file.Name, file.IsFolder)) return;
        ViewModel.SetStatus($"Adding \"{file.Name}\" to \"{diskImage.Name}\"...");
        var batch = new DiskImageBatch(diskImage.Name, 1);
        if (await TryDownloadForDiskImageAsync(file) is { } source) await AddFileToC64UDiskImageAsync(source, diskImage, batch);
        ReportAddedToDiskImage(batch);
    }

    // The same, for a disk image on this PC.
    private async Task AddVirtualToLocalDiskImageAsync(CopyEntry file, FileTreeItem diskImage)
    {
        if (RejectForDiskImage(file.Name, file.IsFolder)) return;
        var batch = new DiskImageBatch(diskImage.Name, 1);
        if (await TryDownloadForDiskImageAsync(file) is { } source) AddFileToLocalDiskImage(source, diskImage, batch);
        ReportAddedToDiskImage(batch);
    }

    private static DiskImageSource? TryReadForDiskImage(string path)
    {
        try { return DiskImageSource.FromLocalFile(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ShowDiskImageError(ex); return null; }
    }

    private async Task<DiskImageSource?> TryDownloadForDiskImageAsync(CopyEntry file)
    {
        if (file.DiskFile is { } diskFile) return new DiskImageSource(diskFile.Name, diskFile.Contents, DiskFile: diskFile);
        if (!TryGetC64U(out var client)) return null;
        try { return new DiskImageSource(file.Name, await client.DownloadBytesAsync(file.Path)); }
        catch (Exception ex) { ShowDiskImageError(ex); return null; }
    }

    private void ReportAddedToDiskImage(DiskImageBatch batch)
    {
        string text = batch.Added == 0 ? $"Nothing was added to \"{batch.ImageName}\"" : $"{CountFiles(batch.Added)} added to \"{batch.ImageName}\"";
        if (batch.Skipped > 0) text += $", {batch.Skipped:N0} skipped";
        if (batch.WasCancelled) text = $"Cancelled. {text}";
        ViewModel.SetStatus(text + ".", batch.Added + batch.Skipped == batch.Total ? StatusType.Info : StatusType.Warning);
    }

    // A copied disk image pasted onto a disk image, usually itself, goes next to it.
    private bool ClipboardHoldsOnlyDiskImages()
    {
        if (HasVirtualClipboard()) return IsDiskImage(_virtualClipboardEntry!.Name, _virtualClipboardEntry.IsFolder);
        return Clipboard.ContainsFileDropList()
            && Clipboard.GetFileDropList().Cast<string?>().All(p => p != null && IsDiskImage(p, Directory.Exists(p)));

        static bool IsDiskImage(string name, bool isFolder) => !isFolder && !CanGoInDiskImage(name, isFolder);
    }

    // Pastes into the disk image a row stands for, or belongs to. Otherwise pastes into the folder.
    private async Task PasteOntoC64UItemAsync(C64UFileItem item)
    {
        if (!CanPasteFiles()) return;
        bool isBeside = item.IsFolder || ClipboardHoldsOnlyDiskImages();
        if (!isBeside && FileClassifier.IsUnsupportedDiskImage(item.Name))
        {
            ViewModel.SetStatus(ExplainUnsupportedDiskImage(item.Name), StatusType.Warning);
            return;
        }

        var diskImage = item.IsVirtual ? FindC64UItemByPath(item.SourcePath!) : item.Kind.IsDiskImageKind() ? item : null;
        if (isBeside || diskImage == null) await PasteToC64UFolderAsync(GetC64UPasteFolder(item));
        else if (HasVirtualClipboard()) await AddVirtualToC64UDiskImageAsync(_virtualClipboardEntry!, diskImage);
        else await AddFilesToC64UDiskImageAsync(Clipboard.GetFileDropList().Cast<string>().ToList(), diskImage);
    }

    // The same, for the Explorer tab.
    private async Task PasteOntoLocalItemAsync(FileTreeItem item)
    {
        if (!CanPasteFiles()) return;
        bool isBeside = item.IsFolder || ClipboardHoldsOnlyDiskImages();
        if (!isBeside && FileClassifier.IsUnsupportedDiskImage(item.Name))
        {
            ViewModel.SetStatus(ExplainUnsupportedDiskImage(item.Name), StatusType.Warning);
            return;
        }

        var diskImage = item.IsVirtual ? FindItemByPath(item.SourcePath!) : item.Kind.IsDiskImageKind() ? item : null;
        if (isBeside || diskImage == null)
        {
            string path = item.IsVirtual ? item.SourcePath! : item.FullPath;
            await PasteToFolderAsync(item.IsFolder ? path : Path.GetDirectoryName(path) ?? path);
        }
        else if (HasVirtualClipboard())
        {
            await AddVirtualToLocalDiskImageAsync(_virtualClipboardEntry!, diskImage);
        }
        else
        {
            AddFilesToLocalDiskImage(Clipboard.GetFileDropList().Cast<string>().ToList(), diskImage);
        }
    }

    #endregion

    #region Handing Files to Windows

    // Offers an item to Windows. The downloads happen when File Explorer asks for them, under a
    // progress window that spans the whole paste or drop.
    private VirtualFileDataObject CreateWindowsDataObject(CopyEntry item)
    {
        var handover = new WindowsHandover(this, item);
        return new VirtualFileDataObject(handover.List, handover.Read, handover.Finish);
    }

    private sealed class WindowsHandover
    {
        private readonly MainWindow _window;
        private readonly CopyEntry _item;
        private readonly DispatcherTimer _idleTimer;
        private CopyProgressWindow? _progress;
        private List<CopyEntry> _files = [];
        private int _filesRead;
        private long _bytesRead;
        private bool _isReading;
        private string? _failure;

        // Windows can call on one of its own threads. The timer belongs to the window's.
        public WindowsHandover(MainWindow window, CopyEntry item)
        {
            _window = window;
            _item = item;
            // Covers a program that takes the files but never says it has finished.
            _idleTimer = new DispatcherTimer(DispatcherPriority.Normal, window.Dispatcher) { Interval = TimeSpan.FromSeconds(3) };
            _idleTimer.Tick += (_, _) => { if (!_isReading) Finish(); };
        }

        public IReadOnlyList<CopyEntry>? List() => _window.Dispatcher.Invoke(() =>
        {
            string name = LocalCopyLocation.ToWindowsName(_item.Name);
            if (!_item.IsFolder) return _files = [_item with { Name = name }];

            var found = new List<CopyEntry> { _item with { Name = name } };
            bool isListed = RunHere(async (client, token) =>
            {
                await AddContentsAsync(new C64UCopyLocation(client), _item.Path, name, found, token).ConfigureAwait(false);
                return true;
            });
            return isListed ? _files = found : null;
        });

        public byte[]? Read(CopyEntry file) => _window.Dispatcher.Invoke(() =>
        {
            // Already here, so there's nothing to download or show progress for.
            if (file.DiskFile is { } diskFile)
            {
                _filesRead++;
                _idleTimer.Start();
                return diskFile.Contents;
            }

            int total = _files.Count(f => !f.IsFolder);
            long totalBytes = _files.Sum(f => f.Size);
            void Report(long bytes) => _progress?.Report(new CopyProgress(Path.GetFileName(file.Name), _filesRead, total,
                Math.Min(totalBytes, _bytesRead + Math.Min(bytes, file.Size)), totalBytes));

            byte[]? contents = RunHere((client, token) =>
            {
                Report(0);
                return client.DownloadBytesAsync(file.Path, new DirectProgress(Report), token);
            });
            if (contents == null) return null;
            _filesRead++;
            _bytesRead += file.Size;
            Report(0);
            return contents;
        });

        public void Finish() => _window.Dispatcher.InvokeAsync(async () =>
        {
            _idleTimer.Stop();
            if (_progress is not { } progress)
            {
                if (_filesRead > 0) _window.ViewModel.SetStatus($"{CountFiles(_filesRead)} copied from {DescribePlace(_item)} to Windows.");
                _filesRead = 0;
                return;
            }
            _progress = null;
            bool wasCancelled = progress.Token.IsCancellationRequested;
            int count = _filesRead;
            string? failure = _failure;
            _failure = null;
            _filesRead = 0;
            _bytesRead = 0;
            await progress.FinishAsync();
            _window._copyWindow = null;
            if (failure != null)
            {
                _window.ViewModel.SetStatus($"Could not copy from {_c64uPlaceName}: {failure} {CountFiles(count)} copied before it stopped.", StatusType.Error);
                return;
            }
            _window.ViewModel.SetStatus(wasCancelled
                ? $"Copy cancelled. {CountFiles(count)} copied to Windows before it stopped."
                : $"{CountFiles(count)} copied from {_c64uPlaceName} to Windows.",
                wasCancelled ? StatusType.Warning : StatusType.Info);
        });

        private static async Task AddContentsAsync(C64UCopyLocation source, string folder, string relativeFolder, List<CopyEntry> found, CancellationToken token)
        {
            foreach (var entry in await source.ListAsync(folder, token).ConfigureAwait(false))
            {
                string name = $"{relativeFolder}\\{LocalCopyLocation.ToWindowsName(entry.Name)}";
                found.Add(entry with { Name = name });
                if (entry.IsFolder) await AddContentsAsync(source, entry.Path, name, found, token).ConfigureAwait(false);
            }
        }

        // Runs a download while keeping the window alive: Windows is waiting for the answer, so
        // this can't return before it's ready. Returns default if it was cancelled or failed; Windows
        // is then told it was cancelled, and Finish explains a failure in the status bar.
        private T? RunHere<T>(Func<C64UFtpClient, CancellationToken, Task<T>> work)
        {
            if (_failure != null || !_window.TryGetC64U(out var client)) return default;
            if (_progress == null && !_window.TryStartCopy(_c64uPlaceName, "Windows", out _progress)) return default;
            var token = _progress!.Token;
            if (token.IsCancellationRequested) return default;

            _isReading = true;
            _idleTimer.Stop();
            try
            {
                var task = Task.Run(() => work(client, token));
                var frame = new DispatcherFrame();
                task.ContinueWith(_ => frame.Continue = false, TaskScheduler.Default);
                Dispatcher.PushFrame(frame);
                return task.GetAwaiter().GetResult();
            }
            catch (OperationCanceledException)
            {
                return default;
            }
            catch (Exception ex)
            {
                _failure = ex.GetBaseException().Message;
                return default;
            }
            finally
            {
                _isReading = false;
                _idleTimer.Start();
            }
        }

        private sealed class DirectProgress(Action<long> action) : IProgress<long>
        {
            public void Report(long value) => action(value);
        }
    }

    #endregion

    #region Dragging Tree Rows

    // Only copying is offered to other programs, because Windows would otherwise move a file
    // dropped on the same drive. Dropping on a folder in the same tree still moves it.
    private void DragLocalItem(UIElement row, FileTreeItem item)
    {
        var data = new DataObject();
        data.SetFileDropList([item.FullPath]);
        GiveFeedbackEventHandler feedback = (_, e) =>
        {
            if (e.Effects == DragDropEffects.None || !ShowTreeDropCursor()) return;
            e.UseDefaultCursors = false;
            e.Handled = true;
        };

        row.GiveFeedback += feedback;
        _isTreeDrag = true;
        _isTreeDropMove = false;
        try
        {
            var effect = DragDrop.DoDragDrop(row, data, DragDropEffects.Copy);
            // A drop inside READYCode has already used up _dragItem.
            if (effect != DragDropEffects.None && _dragItem != null)
                ViewModel.SetStatus($"\"{item.Name}\" given to Windows to copy.");
        }
        finally
        {
            row.GiveFeedback -= feedback;
            _isTreeDrag = false;
            _dragItem = null;
        }
    }

    // Drags a file that's on the C64 Ultimate or inside a disk image.
    private void DragVirtual(CopyEntry item)
    {
        _isTreeDrag = true;
        _isTreeDropMove = false;
        try
        {
            CreateWindowsDataObject(item).Drag(ShowTreeDropCursor);
        }
        finally
        {
            _isTreeDrag = false;
            _dragItem = null;
            _c64uDragItem = null;
        }
    }

    // Shows a plain pointer for a move, since the standard one for a copy has a plus sign.
    private bool ShowTreeDropCursor()
    {
        if (!_isTreeDropMove) return false;
        Mouse.SetCursor(Cursors.Arrow);
        return true;
    }

    #endregion
}
