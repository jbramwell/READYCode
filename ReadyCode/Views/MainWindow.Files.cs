// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using ReadyCode.C64U;
using ReadyCode.IO;
using ReadyCode.Models;
using ReadyCode.Shortcuts;
using ReadyCode.Tokenizer;
using ReadyCode.ViewModels;

namespace ReadyCode.Views;

// File menu commands - New, Open, Save, Save As, Export/Import, recent files - and dropping files from Windows onto the window.
public partial class MainWindow
{
    #region New / Open / Save

    // A new BASIC tab defaults to the tokenized .prg format - the same target
    // SaveTabWithDialog/FileSaveAs_Click already default to (DefaultExt = ".prg") - so it
    // renders with the C64 font/PETSCII glyph substitution from the start rather than only
    // after the user actually saves it. File > New > BASIC File (.bas) opts into the
    // untokenized plain-text format instead, for a user who specifically wants that.
    private void FileNew_Click(object sender, RoutedEventArgs e) =>
        CreateNewTab(EditorLanguage.Basic, C64UFileKind.Prg, "Untitled.prg");

    private void FileNewBas_Click(object sender, RoutedEventArgs e) =>
        CreateNewTab(EditorLanguage.Basic, C64UFileKind.Bas, "Untitled.bas");

    private void FileNewAsm_Click(object sender, RoutedEventArgs e) =>
        CreateNewTab(EditorLanguage.Asm, C64UFileKind.Asm, "Untitled.asm");

    private void CreateNewTab(EditorLanguage language, C64UFileKind kind, string displayName)
    {
        var tab = new EditorTab { Language = language, Kind = kind, DisplayName = displayName };

        ViewModel.OpenTabs.Add(tab);
        ActivateTab(tab);

        // ActivateTab already focuses the editor, but invoking via the File menu lets the
        // menu's own focus-restore logic run afterward and steal it back - defer one more
        // focus call so the editor keeps focus regardless of invocation path (menu or Ctrl+N).
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () => Editor.Focus());
    }

    private void FileOpen_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = "Commodore 64 Programs (*.prg)|*.prg|BASIC Source (*.bas)|*.bas|6502 Assembly (*.asm;*.s)|*.asm;*.s|All Files (*.*)|*.*",
            Title = "Open File"
        };
        if (dialog.ShowDialog() == true)
            OpenFileByPath(dialog.FileName);
    }

    // Shows the Windows "busy" cursor for the scope of the returned IDisposable - used around
    // file-open operations that can take a second or two (large disk reads, PRG detokenization,
    // FTP downloads) so there's visual feedback while the UI is otherwise unresponsive. Reused by
    // every "open a file into a tab" entry point rather than each duplicating the
    // Mouse.OverrideCursor set/reset pair itself.
    private static IDisposable BeginBusyCursor()
    {
        Mouse.OverrideCursor = Cursors.Wait;
        return new BusyCursorScope();
    }

    private sealed class BusyCursorScope : IDisposable
    {
        public void Dispose()
        {
            // Deferred rather than reset immediately - the caller's synchronous work finishing
            // doesn't mean the UI has visually caught up yet. Assigning a virtualized
            // ItemsControl's ItemsSource (the hex grid) or a new AvalonEdit Document (the text
            // editor) only QUEUES that content's layout/render pass; it runs later on the
            // dispatcher, at Render priority. Resetting the cursor synchronously here would hide
            // it well before the actual (occasionally 1-2 second, for a large hex grid) work is
            // done. ApplicationIdle is lower priority than Render, Loaded, Background, and Input,
            // so this only runs once all of that pending work has actually been processed.
            Application.Current.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => Mouse.OverrideCursor = null);
        }
    }

    // forceHex: when true, always opens the file's raw bytes as a hex tab regardless of its kind
    // - even a disk image or a confirmed-BASIC .prg, letting the hex editor be used on any file
    // type READYCode supports, not just the ones it auto-detects as needing it (a
    // machine-language .prg).
    private void OpenFileByPath(string path, bool forceHex = false)
    {
        using var _ = BeginBusyCursor();

        // A disk image isn't text - it's ~175KB-800KB of binary bytes. Reading it as UTF-8 and
        // running it through AvalonEdit's colorizers/diagnostics would be pathologically slow
        // (looks like a hang) rather than throw, since decoding arbitrary binary as text usually
        // "succeeds" with garbage. Expand it in the Explorer tree to see its contents instead -
        // unless the caller explicitly wants the raw bytes via forceHex.
        if (!forceHex && FileClassifier.Classify(path, isFolder: false).IsDiskImageKind())
        {
            ViewModel.SetStatus("Disk images can't be opened as text - expand it in the Explorer tree to see the programs inside.", StatusType.Warning);
            return;
        }

        byte[]? prgData = null;
        C64UFileKind kind;
        if (path.EndsWith(".prg", StringComparison.OrdinalIgnoreCase))
        {
            prgData = File.ReadAllBytes(path);
            kind = FileClassifier.Classify(path, isFolder: false, () => prgData);
        }
        else
        {
            kind = FileClassifier.Classify(path, isFolder: false);
        }
        bool wantsHexMode = forceHex || kind == C64UFileKind.Ml;

        // If already open in the requested mode, just activate that tab instead of opening a
        // duplicate. If it's open in the OTHER mode (e.g. previously opened via "Open as Hex",
        // now double-clicked for its normal view, or vice versa), reload that same tab's content
        // into the newly requested mode instead of silently doing nothing.
        var existing = ViewModel.OpenTabs.FirstOrDefault(t =>
            string.Equals(t.FilePath, path, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
        {
            if (existing.IsHexMode == wantsHexMode)
            {
                ActivateTab(existing);
                return;
            }

            if (existing.IsModified)
            {
                ViewModel.SetStatus($"{Path.GetFileName(path)} has unsaved changes - save or close it before reopening in a different view.", StatusType.Warning);
                ActivateTab(existing);
                return;
            }
        }

        try
        {
            var tab = existing ?? new EditorTab
            {
                FilePath = path,
                Language = LanguageClassifier.Classify(path),
            };
            tab.Kind = kind;

            if (wantsHexMode)
            {
                tab.RawBytes = prgData ?? File.ReadAllBytes(path);
                tab.Document.Text = string.Empty;
            }
            else if (prgData != null)
            {
                tab.RawBytes = null;
                tab.Document.Text = PadLineNumbers(new PrgConverter().ConvertFromPrg(prgData));
            }
            else
            {
                tab.RawBytes = null;
                tab.Document.Text = File.ReadAllText(path, Encoding.UTF8);
            }

            if (existing == null)
                ViewModel.OpenTabs.Add(tab);
            ActivateTab(tab);
            tab.IsModified = false; // reset any spurious change event from document setup
            TrackRecentFile(path);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"Error opening file: {ex.Message}",
                "Open File Error",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    // Opens a "virtual" file found inside a mounted .d64 image in the Folder Explorer tree -
    // its content is already in memory, so no disk read is needed beyond what already happened
    // when the disk image itself was expanded. forceHex: see OpenFileByPath.
    private Task OpenLocalVirtualFileInEditor(FileTreeItem item, bool forceHex = false)
    {
        if (item.Content == null) return Task.CompletedTask;

        using var _ = BeginBusyCursor();

        bool wantsHexMode = forceHex || item.Kind == C64UFileKind.Ml;

        // Virtual entries have no real FilePath to dedupe on, so use the disk image's own path
        // plus the entry's name as a stable identity instead - re-activate an already-open tab
        // rather than opening a duplicate. If it's open in the OTHER mode, reload it into the
        // newly requested mode instead of silently doing nothing - see OpenFileByPath.
        string sourceId = $"{item.SourcePath}!{item.Name}";
        var existingTab = ViewModel.OpenTabs.FirstOrDefault(t => t.VirtualSourceId == sourceId);
        if (existingTab != null)
        {
            if (existingTab.IsHexMode == wantsHexMode)
            {
                ActivateTab(existingTab);
                return Task.CompletedTask;
            }

            if (existingTab.IsModified)
            {
                ViewModel.SetStatus($"{item.Name} has unsaved changes - save or close it before reopening in a different view.", StatusType.Warning);
                ActivateTab(existingTab);
                return Task.CompletedTask;
            }
        }

        try
        {
            var tab = existingTab ?? new EditorTab { DisplayName = item.Name, VirtualSourceId = sourceId };
            FillTab(tab, item.Kind, item.Content, wantsHexMode);

            if (existingTab == null)
                ViewModel.OpenTabs.Add(tab);
            ActivateTab(tab);
            tab.IsModified = false;
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Error opening file: {ex.Message}", "Open File Error",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }

        return Task.CompletedTask;
    }

    // Loads a file's bytes into a tab, as text or for the hex editor.
    private void FillTab(EditorTab tab, C64UFileKind kind, byte[] bytes, bool asHex)
    {
        tab.Kind = kind;
        tab.Language = kind == C64UFileKind.Asm ? EditorLanguage.Asm : EditorLanguage.Basic;
        tab.RawBytes = asHex ? bytes : null;
        tab.Document.Text = asHex ? string.Empty
            : kind == C64UFileKind.Prg ? PadLineNumbers(new PrgConverter().ConvertFromPrg(bytes))
            : DecodeSourceText(bytes);
    }

    private void FileSave_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.ActiveTab == null) return;
        if (ViewModel.ActiveTab.VirtualSourceId != null)
        {
            _ = SaveVirtualTabAsync(ViewModel.ActiveTab);
            return;
        }
        if (string.IsNullOrEmpty(ViewModel.ActiveTab.FilePath))
        {
            FileSaveAs_Click(sender, e);
            return;
        }
        SaveFile(ViewModel.ActiveTab.FilePath);
    }

    // Saves a tab whose file isn't an ordinary one on this PC: a file on the C64 Ultimate, or one
    // inside a disk image, here or there. A disk image on the C64 Ultimate is downloaded, changed
    // and uploaded again.
    private async Task SaveVirtualTabAsync(EditorTab tab)
    {
        var (sourcePath, entryName) = FileClassifier.SplitDiskImagePath(tab.VirtualSourceId!);
        if (!TryEncodeVirtualTab(tab, out byte[] newContent)) return;
        if (entryName == null)
        {
            await SaveC64UTabAsync(tab, sourcePath, newContent);
            return;
        }

        if (File.Exists(sourcePath))
        {
            try
            {
                byte[] diskBytes = File.ReadAllBytes(sourcePath);
                var kind = FileClassifier.Classify(sourcePath, isFolder: false);
                byte[] updated = DiskImage.ForKind(kind).ReplaceEntry(diskBytes, entryName, newContent);
                AtomicFile.WriteAllBytes(sourcePath, updated);

                tab.IsModified = false;
                ViewModel.SetStatus("File saved.");
                RefreshDiskImageNode(sourcePath);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error saving to disk image: {ex.Message}", "Save File Error",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
            return;
        }

        if (ViewModel.C64UFtp == null)
        {
            MessageBox.Show(
                "Not connected to the C64 Ultimate, so this disk image can't be saved to. Connect in the C64U Explorer panel, then try again.",
                "Save Failed", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            byte[] diskBytes = await ViewModel.C64UFtp.DownloadBytesAsync(sourcePath);
            var kind = FileClassifier.Classify(sourcePath, isFolder: false);
            byte[] updated = DiskImage.ForKind(kind).ReplaceEntry(diskBytes, entryName, newContent);
            await ViewModel.C64UFtp.UploadBytesAsync(sourcePath, updated);

            tab.IsModified = false;
            ViewModel.SetStatus("File saved.");
            await RefreshC64UNode(sourcePath);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Error saving to disk image: {ex.Message}", "Save File Error",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    // Turns a tab back into the bytes of its file: the reverse of FillTab.
    private static bool TryEncodeVirtualTab(EditorTab tab, out byte[] bytes)
    {
        bytes = [];
        string text = tab.Document.Text;

        // What decoding puts in place of bytes that aren't text. They're gone, so saving would damage the file.
        const char lostByte = '\uFFFD';
        if (!tab.IsHexMode && tab.Kind != C64UFileKind.Prg && text.Contains(lostByte))
        {
            MessageBox.Show($"\"{tab.FileName}\" isn't a plain text file, so saving it from here would damage it. Nothing was saved.\n\n" +
                "To change it, close this tab, then right-click the file and choose \"Open in Hex editor\".",
                "Save Failed", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        try
        {
            bytes = tab.IsHexMode ? (byte[])tab.RawBytes!.Clone()
                : tab.Kind == C64UFileKind.Prg ? new PrgConverter().ConvertToPrg(text)
                : Encoding.UTF8.GetBytes(text);
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Error saving file: {ex.Message}", "Save File Error", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
    }

    private async Task SaveC64UTabAsync(EditorTab tab, string path, byte[] contents)
    {
        if (ViewModel.C64UFtp is not { } client)
        {
            MessageBox.Show(
                $"Not connected to the C64 Ultimate, so \"{tab.FileName}\" can't be saved. Connect in the C64U Explorer panel, then try again.",
                "Save Failed", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            ViewModel.SetStatus($"Saving \"{tab.FileName}\" to the C64 Ultimate...");
            var savedVersion = tab.Document.Version;
            await client.UploadBytesAsync(path, contents);

            // Editing can carry on during the upload, and that hasn't been saved.
            bool isUnchanged = tab.IsHexMode ? tab.RawBytes.AsSpan().SequenceEqual(contents)
                : tab.Document.Version.CompareAge(savedVersion) == 0;
            if (isUnchanged) tab.IsModified = false;
            ViewModel.SetStatus($"File saved to the C64 Ultimate: {contents.Length:N0} bytes.");
            ActivateErrorsPanelIfDiagnostics(tab);
        }
        catch (Exception ex)
        {
            ViewModel.SetStatus($"\"{tab.FileName}\" wasn't saved.", StatusType.Error);
            MessageBox.Show($"Error saving to the C64 Ultimate: {ex.Message}", "Save File Error",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void FileSaveAs_Click(object sender, RoutedEventArgs e)
    {
        var (filter, defaultExt) = GetSaveFilterFor(ViewModel.ActiveTab);
        var dialog = new SaveFileDialog
        {
            Filter = filter,
            Title = "Save File As",
            DefaultExt = defaultExt,
            AddExtension = true
        };
        if (!string.IsNullOrEmpty(ViewModel.CurrentFilePath))
            dialog.FileName = Path.GetFileNameWithoutExtension(ViewModel.CurrentFilePath);

        if (dialog.ShowDialog() == true)
        {
            ViewModel.CurrentFilePath = dialog.FileName;
            if (ViewModel.ActiveTab != null)
            {
                // From now on it's the copy on this PC, not the file on the C64 Ultimate or in a disk image.
                ViewModel.ActiveTab.VirtualSourceId = null;
                ViewModel.ActiveTab.Language = LanguageClassifier.Classify(ViewModel.CurrentFilePath!);
                ViewModel.ActiveTab.Kind = FileClassifier.Classify(ViewModel.CurrentFilePath!, isFolder: false);
                ApplyLineTransformersForLanguage(ViewModel.ActiveTab.Language);

                // Saving a disassembly listing turns it into an ordinary editable .asm file from
                // now on - re-disassembling in place isn't offered (see EditorTab.IsDisassemblyMode).
                if (ViewModel.ActiveTab.IsDisassemblyMode)
                {
                    ViewModel.ActiveTab.IsDisassemblyMode = false;
                    ViewModel.ActiveTab.DisassemblyLineAddresses = null;
                    DisassemblyToolbar.Visibility = Visibility.Collapsed;
                    Editor.IsReadOnly = false;
                    _asmLineNumberMargin.LineAddresses = null;
                    _asmLineNumberMargin.InvalidateMeasure();
                    _asmLineNumberMargin.InvalidateVisual();
                }
            }
            SaveFile(ViewModel.CurrentFilePath!);
            RefreshExplorerForSavedFile(ViewModel.CurrentFilePath!);
        }
    }

    // Writes the active tab's content to filePath - plain text for assembly source or .bas
    // BASIC listings, or BASIC-tokenized PRG bytes otherwise (see
    // PrgConverter.ShouldTokenizeOnSave). Must check this rather than always tokenizing, or
    // saving a .asm/.bas file would silently overwrite it with binary PRG data.
    private void SaveFile(string filePath)
    {
        try
        {
            if (ViewModel.ActiveTab?.IsHexMode == true)
            {
                byte[] rawBytes = ViewModel.ActiveTab.RawBytes!;
                AtomicFile.WriteAllBytes(filePath, rawBytes);
                ViewModel.IsModified = false;
                TrackRecentFile(filePath);
                ViewModel.SetStatus($"File saved: {rawBytes.Length:N0} bytes.");
            }
            else if (ViewModel.ActiveTab != null && !PrgConverter.ShouldTokenizeOnSave(ViewModel.ActiveTab.Language, filePath))
            {
                AtomicFile.WriteAllText(filePath, Editor.Text, Encoding.UTF8);
                ViewModel.IsModified = false;
                TrackRecentFile(filePath);
                ViewModel.SetStatus("File saved.");
                ActivateErrorsPanelIfDiagnostics(ViewModel.ActiveTab!);
            }
            else
            {
                var converter = new PrgConverter();
                var prgData = converter.ConvertToPrg(Editor.Text);
                AtomicFile.WriteAllBytes(filePath, prgData);
                ViewModel.IsModified = false;
                TrackRecentFile(filePath);
                ViewModel.SetStatus($"File saved: {prgData.Length:N0} tokenized bytes.");
                ActivateErrorsPanelIfDiagnostics(ViewModel.ActiveTab!);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"Error saving file: {ex.Message}",
                "Save File Error",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    // After a Save/Save As writes a file to a brand-new path, refresh just the affected
    // explorer folder (or root) so it appears without collapsing other expanded folders,
    // and select/focus it since it's the active tab.
    private void RefreshExplorerForSavedFile(string filePath)
    {
        string folder = ViewModel.Project.RootPath;
        if (string.IsNullOrEmpty(folder)) return;

        string? dir = Path.GetDirectoryName(filePath);
        if (dir == null) return;

        string normalizedFolder = folder.TrimEnd(Path.DirectorySeparatorChar);
        bool isFolderItself = string.Equals(dir, normalizedFolder, StringComparison.OrdinalIgnoreCase);
        bool isNestedInFolder = dir.StartsWith(normalizedFolder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        if (!isFolderItself && !isNestedInFolder) return;

        RefreshAfterCreate(dir, filePath);
    }

    // Picks a Save/Save As dialog's file-type filter and default extension for a tab, keyed off
    // its Kind rather than just Language - a Basic-language tab can be either the tokenized .prg
    // format or the untokenized .bas format (see EditorTab.Kind), and the dialog should default
    // to whichever one the tab already is instead of always assuming .prg.
    private static (string Filter, string DefaultExt) GetSaveFilterFor(EditorTab? tab)
    {
        if (tab?.Language == EditorLanguage.Asm)
            return ("6502 Assembly (*.asm;*.s)|*.asm;*.s|All Files (*.*)|*.*", ".asm");

        if (tab?.Language == EditorLanguage.PlainText)
            return ("Markdown (*.md)|*.md;*.markdown|All Files (*.*)|*.*", ".md");

        if (tab?.Kind == C64UFileKind.Bas)
            return ("BASIC Source (*.bas)|*.bas|Commodore 64 Programs (*.prg)|*.prg|All Files (*.*)|*.*", ".bas");

        return ("Commodore 64 Programs (*.prg)|*.prg|BASIC Source (*.bas)|*.bas|All Files (*.*)|*.*", ".prg");
    }

    // Runs a save that may need the C64 Ultimate and waits for it, for callers such as closing the
    // window that need the answer before they return. The window still redraws, but takes no input.
    private bool SaveVirtualTabAndWait(EditorTab tab)
    {
        IsEnabled = false;
        try
        {
            var save = SaveVirtualTabAsync(tab);
            if (!save.IsCompleted)
            {
                var frame = new DispatcherFrame();
                save.ContinueWith(_ => frame.Continue = false, TaskScheduler.Default);
                Dispatcher.PushFrame(frame);
            }
            save.GetAwaiter().GetResult();
            return !tab.IsModified;
        }
        finally
        {
            IsEnabled = true;
        }
    }

    // Saves a tab (possibly not the active one); prompts for path if untitled.
    // Returns false if the user cancels or it can't be saved.
    private bool SaveTabWithDialog(EditorTab tab)
    {
        if (tab.VirtualSourceId != null) return SaveVirtualTabAndWait(tab);

        if (string.IsNullOrEmpty(tab.FilePath))
        {
            var (filter, defaultExt) = GetSaveFilterFor(tab);
            var dialog = new SaveFileDialog
            {
                Filter = filter,
                Title = "Save File",
                DefaultExt = defaultExt,
                AddExtension = true
            };
            if (dialog.ShowDialog() != true) return false;
            tab.FilePath = dialog.FileName;
            tab.Language = LanguageClassifier.Classify(tab.FilePath);
            tab.Kind = FileClassifier.Classify(tab.FilePath, isFolder: false);
            if (ReferenceEquals(tab, ViewModel.ActiveTab))
                ApplyLineTransformersForLanguage(tab.Language);

            // Saving a disassembly listing turns it into an ordinary editable .asm file from now
            // on. Only touch the shared toolbar/Editor UI if this tab actually is the one
            // currently showing - SaveTabWithDialog can also save a tab that isn't active.
            if (tab.IsDisassemblyMode)
            {
                tab.IsDisassemblyMode = false;
                tab.DisassemblyLineAddresses = null;
                if (ReferenceEquals(tab, ViewModel.ActiveTab))
                {
                    DisassemblyToolbar.Visibility = Visibility.Collapsed;
                    Editor.IsReadOnly = false;
                    _asmLineNumberMargin.LineAddresses = null;
                    _asmLineNumberMargin.InvalidateMeasure();
                    _asmLineNumberMargin.InvalidateVisual();
                }
            }
        }
        try
        {
            if (tab.IsHexMode)
            {
                AtomicFile.WriteAllBytes(tab.FilePath, tab.RawBytes!);
                tab.IsModified = false;
                TrackRecentFile(tab.FilePath);
                RefreshExplorerForSavedFile(tab.FilePath);
                ViewModel.SetStatus($"File saved: {tab.RawBytes!.Length:N0} bytes.");
            }
            else if (!PrgConverter.ShouldTokenizeOnSave(tab.Language, tab.FilePath))
            {
                AtomicFile.WriteAllText(tab.FilePath, tab.Document.Text, Encoding.UTF8);
                tab.IsModified = false;
                TrackRecentFile(tab.FilePath);
                RefreshExplorerForSavedFile(tab.FilePath);
                ViewModel.SetStatus("File saved.");
                ActivateErrorsPanelIfDiagnostics(tab);
            }
            else
            {
                var converter = new PrgConverter();
                var prgData = converter.ConvertToPrg(tab.Document.Text);
                AtomicFile.WriteAllBytes(tab.FilePath, prgData);
                tab.IsModified = false;
                TrackRecentFile(tab.FilePath);
                RefreshExplorerForSavedFile(tab.FilePath);
                ViewModel.SetStatus($"File saved: {prgData.Length:N0} tokenized bytes.");
                ActivateErrorsPanelIfDiagnostics(tab);
            }
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Error saving file: {ex.Message}", "Save File Error",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
    }

    private void FileExport_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(Editor.Text))
        {
            MessageBox.Show("There is no code to export.", "Export",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var dialog = new SaveFileDialog
        {
            Filter = "Text Files (*.txt)|*.txt|All Files (*.*)|*.*",
            Title = "Export as Text File",
            DefaultExt = ".txt",
            AddExtension = true
        };
        if (!string.IsNullOrEmpty(ViewModel.CurrentFilePath))
            dialog.FileName = Path.GetFileNameWithoutExtension(ViewModel.CurrentFilePath);

        if (dialog.ShowDialog() == true)
        {
            try { AtomicFile.WriteAllText(dialog.FileName, Editor.Text, Encoding.UTF8); }
            catch (Exception ex)
            {
                MessageBox.Show($"Error exporting file: {ex.Message}", "Export Error",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    private void FileImport_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = "Text Files (*.txt)|*.txt|All Files (*.*)|*.*",
            Title = "Import Text File"
        };
        if (dialog.ShowDialog() == true)
        {
            try
            {
                var tab = new EditorTab();
                tab.Document.Text = File.ReadAllText(dialog.FileName, Encoding.UTF8);
                ViewModel.OpenTabs.Add(tab);
                ActivateTab(tab);
                tab.IsModified = false;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error importing file: {ex.Message}", "Import Error",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    private void FileExit_Click(object sender, RoutedEventArgs e) => Close();

    // Called whenever a file has just been opened or saved.
    private void TrackRecentFile(string path)
    {
        RememberDiskState(path);
        // Don't rely on the file watcher alone to show a save in Source Control (it can miss
        // changes, e.g. on a network drive or after a buffer overflow). Cheap: refreshes that
        // overlap are folded into one.
        RequestGitRefresh();
        ViewModel.Settings.AddRecentFile(path);
        ViewModel.Settings.Save();
    }

    // File › Open Recent, as in VS Code: Reopen Closed Editor, the recent folders (not the one
    // that's open), the recent files, then Clear Recently Opened - with separators between.
    // Rebuilt each time the submenu opens, so it always reflects the folder open now.
    private void RefreshRecentMenu()
    {
        var menu = RecentFilesMenuItem;
        menu.Items.Clear();
        var reopenItem = new MenuItem
        {
            Header = "Reopen Closed _Editor",
            Command = TabReopenClosedCommand,
        };
        reopenItem.SetBinding(MenuItem.InputGestureTextProperty, ShortcutDisplay.CreateBinding("File.ReopenClosedEditor"));
        menu.Items.Add(reopenItem);

        var settings = ViewModel.Settings;
        string openFolder = ViewModel.Project.IsOpen ? Path.TrimEndingDirectorySeparator(ViewModel.Project.RootPath) : string.Empty;
        var folders = settings.RecentFolders.Where(f => !string.Equals(f, openFolder, StringComparison.OrdinalIgnoreCase)).ToList();
        var files = settings.RecentFiles;

        if (folders.Count > 0)
        {
            menu.Items.Add(new Separator());
            foreach (string folder in folders)
                menu.Items.Add(RecentMenuItem(folder, () => OpenRecentFolder(folder)));
        }
        if (files.Count > 0)
        {
            menu.Items.Add(new Separator());
            foreach (string file in files)
                menu.Items.Add(RecentMenuItem(file, () => OpenRecentFile(file)));
        }

        menu.Items.Add(new Separator());
        var clear = new MenuItem { Header = "_Clear Recently Opened...", IsEnabled = folders.Count > 0 || files.Count > 0 };
        clear.Click += (_, _) => ClearRecentlyOpened();
        menu.Items.Add(clear);
    }

    // A recent folder or file, shown by its full path. Underscores are doubled so WPF doesn't
    // take them for access keys.
    private static MenuItem RecentMenuItem(string path, Action open)
    {
        var item = new MenuItem { Header = path.Replace("_", "__"), ToolTip = path };
        item.Click += (_, _) => open();
        return item;
    }

    private void OpenRecentFolder(string folder)
    {
        if (!Directory.Exists(folder))
        {
            OfferToForgetRecent(folder, isFolder: true);
            return;
        }
        OpenFolderPath(folder);
    }

    private void OpenRecentFile(string file)
    {
        if (!File.Exists(file))
        {
            OfferToForgetRecent(file, isFolder: false);
            return;
        }
        OpenFileByPath(file);
    }

    // A recent item that was moved or deleted since: offers to take it off the list.
    private void OfferToForgetRecent(string path, bool isFolder)
    {
        if (MessageBox.Show(this,
                $"The {(isFolder ? "folder" : "file")} \"{path}\" no longer exists. It may have been moved, renamed or deleted.\n\n" +
                "Remove it from the recently opened list?",
                "Open Recent", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.Yes) != MessageBoxResult.Yes)
            return;

        var list = isFolder ? ViewModel.Settings.RecentFolders : ViewModel.Settings.RecentFiles;
        list.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        ViewModel.Settings.Save();
    }

    private void ClearRecentlyOpened()
    {
        if (MessageBox.Show(this, "Clear the list of recently opened folders and files?\n\nThis can't be undone.",
                "Clear Recently Opened", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        ViewModel.Settings.ClearRecent();
        ViewModel.Settings.Save();
        ViewModel.SetStatus("Cleared the recently opened folders and files.");
    }

    private void RecentFilesMenuItem_SubmenuOpened(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource == RecentFilesMenuItem) RefreshRecentMenu();
    }

    #endregion

    #region Drag and Drop from Windows

    // Files dropped from Windows on either tree are copied into the folder under the mouse, or added
    // to the disk image there. Anywhere else, they open as new tabs, but only if every one is a .prg.
    private void Window_PreviewDragOver(object sender, DragEventArgs e)
    {
        if (_isTreeDrag || !e.Data.GetDataPresent(DataFormats.FileDrop)) return;

        e.Handled = true;
        object? target = FindOsDropTarget(e);
        bool canOpen = target == null && IsAllPrgFileDrop(e, out _);
        e.Effects = target is RefusedDrop || (target == null && !canOpen) ? DragDropEffects.None : DragDropEffects.Copy;
        ShowDropHint(target switch
        {
            RefusedDrop refused => refused.Reason,
            string localFolder => $"Drop to copy to {DescribeFolder(localFolder)}.",
            FileTreeItem localDiskImage => $"Drop to add to the disk image \"{localDiskImage.Name}\".",
            C64UFileItem { IsFolder: true } c64uFolder => $"Drop to copy to \"{c64uFolder.FullPath}\" on {_c64uPlaceName}.",
            C64UFileItem c64uDiskImage => $"Drop to add to the disk image \"{c64uDiskImage.Name}\" on {_c64uPlaceName}.",
            _ => canOpen ? "Drop to open in a new tab." : null,
        });
    }

    // Raised when the drag leaves the window, but also as it moves from one part to another. In that
    // case the next DragOver puts everything straight back.
    private void Window_PreviewDragLeave(object sender, DragEventArgs e)
    {
        if (_isTreeDrag || !e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        ClearOsDropHighlight();
        ShowDropHint(null);
    }

    // Says in the status bar where files being dragged in from Windows would go.
    private void ShowDropHint(string? hint)
    {
        if (hint == _dropHint) return;
        if (hint != null) ViewModel.SetStatus(hint);
        else if (ViewModel.StatusMessage == _dropHint) ViewModel.SetStatus("Ready");
        _dropHint = hint;
    }

    private async void Window_PreviewDrop(object sender, DragEventArgs e)
    {
        if (_isTreeDrag || !e.Data.GetDataPresent(DataFormats.FileDrop)) return;

        e.Handled = true;
        var paths = (string[])e.Data.GetData(DataFormats.FileDrop)!;
        object? target = FindOsDropTarget(e);
        ClearOsDropHighlight();
        ShowDropHint(null);
        if (target is RefusedDrop) { e.Effects = DragDropEffects.None; return; }
        e.Effects = target != null || IsAllPrgFileDrop(e, out _) ? DragDropEffects.Copy : DragDropEffects.None;

        // Let Windows finish the drop first. File Explorer is frozen until this returns, and a
        // question about replacing a file could take a while to answer.
        await Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);

        switch (target)
        {
            case string localFolder:
                await CopyToLocalFolderAsync(DescribeLocal(paths), localFolder);
                return;
            case FileTreeItem localDiskImage:
                AddFilesToLocalDiskImage(paths, localDiskImage);
                return;
            case C64UFileItem { IsFolder: true } c64uFolder:
                await UploadToC64UFolderAsync(DescribeLocal(paths), c64uFolder.FullPath);
                return;
            case C64UFileItem c64uDiskImage:
                await AddFilesToC64UDiskImageAsync(paths, c64uDiskImage);
                return;
        }

        if (paths.Length == 0 || !paths.All(IsPrg)) return;
        foreach (string path in paths)
            OpenFileByPath(path);
    }

    private static bool IsAllPrgFileDrop(DragEventArgs e, out string[] paths)
    {
        paths = (string[])e.Data.GetData(DataFormats.FileDrop)!;
        return paths.Length > 0 && paths.All(IsPrg);
    }

    private static bool IsPrg(string path) => path.EndsWith(".prg", StringComparison.OrdinalIgnoreCase);

    // A place files can't be dropped, and why.
    private sealed record RefusedDrop(string Reason);

    // Finds where files dragged in from Windows would go, and highlights it as a drag within a
    // tree does: a local folder's path, a local disk image, or a C64 Ultimate folder or disk
    // image. Over a file, that's the folder the file is in, and over a program inside a disk image,
    // that image. Null means they aren't over a tree.
    // The window claims every drop from Windows before the rows' own handlers see it, so this
    // finds the row itself.
    private object? FindOsDropTarget(DragEventArgs e)
    {
        var source = e.OriginalSource as DependencyObject;
        object? row = FindAncestor<TreeViewItem>(source)?.DataContext;

        if (row is FileTreeItem { IsVirtual: true, SourcePath: { } localImage }) row = FindItemByPath(localImage);
        if (row is C64UFileItem { IsVirtual: true, SourcePath: { } remoteImage }) row = FindC64UItemByPath(remoteImage);

        // Someone dropping onto a disk image means to put the files inside it, so copying them
        // next to it instead would be a surprise.
        string? name = (row as FileTreeItem)?.Name ?? (row as C64UFileItem)?.Name;
        bool isFolder = row is FileTreeItem { IsFolder: true } or C64UFileItem { IsFolder: true };
        if (name != null && !isFolder && FileClassifier.IsUnsupportedDiskImage(name))
        {
            ClearOsDropHighlight();
            return new RefusedDrop(ExplainUnsupportedDiskImage(name));
        }

        if (row is FileTreeItem { IsVirtual: false, IsNew: false } local)
        {
            if (local.Kind.IsDiskImageKind()) { SetOsDropHighlight(local); return local; }
            string folder = local.IsFolder ? local.FullPath : Path.GetDirectoryName(local.FullPath)!;
            if ((local.IsFolder ? local : FindItemByPath(folder)) is { } folderRow) SetOsDropHighlight(folderRow);
            else ClearOsDropHighlight();
            return folder;
        }
        if (row is C64UFileItem { IsVirtual: false, IsNew: false } remote)
        {
            var target = remote.IsFolder || remote.Kind.IsDiskImageKind() ? remote : FindC64UParentFolder(remote);
            if (target == null) { ClearOsDropHighlight(); return null; }
            SetOsDropHighlight(target);
            return target;
        }

        ClearOsDropHighlight();
        // The space below the rows, and the heading above them, stand for the open folder itself.
        bool isOverExplorer = row == null && source is System.Windows.Media.Visual visual && ExplorerPanel.IsAncestorOf(visual);
        return isOverExplorer && !string.IsNullOrEmpty(ViewModel.Project.RootPath) ? ViewModel.Project.RootPath : null;
    }

    private void SetOsDropHighlight(FileTreeItem target)
    {
        if (_c64uCurrentDropTarget != null) { _c64uCurrentDropTarget.IsDropTarget = false; _c64uCurrentDropTarget = null; }
        if (ReferenceEquals(_currentDropTarget, target)) return;
        if (_currentDropTarget != null) _currentDropTarget.IsDropTarget = false;
        _currentDropTarget = target;
        target.IsDropTarget = true;
    }

    private void SetOsDropHighlight(C64UFileItem target)
    {
        if (_currentDropTarget != null) { _currentDropTarget.IsDropTarget = false; _currentDropTarget = null; }
        if (ReferenceEquals(_c64uCurrentDropTarget, target)) return;
        if (_c64uCurrentDropTarget != null) _c64uCurrentDropTarget.IsDropTarget = false;
        _c64uCurrentDropTarget = target;
        target.IsDropTarget = true;
    }

    private void ClearOsDropHighlight()
    {
        if (_currentDropTarget != null) { _currentDropTarget.IsDropTarget = false; _currentDropTarget = null; }
        if (_c64uCurrentDropTarget != null) { _c64uCurrentDropTarget.IsDropTarget = false; _c64uCurrentDropTarget = null; }
    }

    #endregion
}
