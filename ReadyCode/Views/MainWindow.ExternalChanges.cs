// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.IO;
using System.Windows;
using ReadyCode.Models;
using ReadyCode.ViewModels;

namespace ReadyCode.Views;

/// <summary>
/// Notices when an open file changes on disk behind READYCode's back - edited in another program,
/// or rewritten by a pull, stash or checkout - and brings its tab up to date: silently if the tab
/// has no unsaved edits, otherwise by asking whether to reload or keep the edits.
/// </summary>
public partial class MainWindow
{
    #region Private Fields

    private bool _checkingExternalChanges;

    #endregion

    #region Private Methods

    private void InitializeExternalChangeDetection()
    {
        // Switching back from another program is when an outside edit is most likely.
        Activated += (_, _) =>
        {
            CheckOpenTabsForExternalChanges();

            // An included file may have changed too, and doesn't need to be open.
            if (_lastAsmResult?.ParsedLines.Any(l => l.IncludeName != null) == true)
            {
                _diagnosticsTimer.Stop();
                _diagnosticsTimer.Start();
            }
        };
    }

    // Records the file's current state for every tab showing it. Called whenever READYCode has
    // just read or written the file, so that only someone else's change looks like a change.
    private void RememberDiskState(string path)
    {
        var stamp = DiskFileStamp.Read(path);
        foreach (var tab in ViewModel.OpenTabs)
        {
            if (string.Equals(tab.FilePath, path, StringComparison.OrdinalIgnoreCase))
                tab.DiskStamp = stamp;
        }
    }

    // Compares each open file with what its tab last read or wrote. A tab without unsaved edits
    // is reloaded; one with unsaved edits asks first. A file that's been deleted is left alone:
    // the tab still has its content, and saving puts the file back.
    private void CheckOpenTabsForExternalChanges()
    {
        // The question below is a dialog; closing it re-activates the window, which calls this again.
        if (_checkingExternalChanges) return;
        _checkingExternalChanges = true;
        try
        {
            foreach (var tab in ViewModel.OpenTabs.ToList())
            {
                if (tab.FilePath is not { } path || tab.DiskStamp is not { } known
                    || tab.IsCompareMode || tab.IsDisassemblyMode || tab.VirtualSourceId != null)
                    continue;

                if (DiskFileStamp.Read(path) is not { } current || current == known)
                    continue;

                if (tab.IsModified)
                {
                    ActivateTab(tab);
                    var answer = MessageBox.Show(this,
                        $"{tab.FileName} has been changed on disk by another program, and you have unsaved edits to it.\n\n"
                        + "Reload it from disk? Choose Yes to reload and lose your edits, or No to keep your version "
                        + "(saving it will replace the file on disk).",
                        "File Changed on Disk", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
                    if (answer != MessageBoxResult.Yes)
                    {
                        // Don't ask again about this change.
                        tab.DiskStamp = current;
                        continue;
                    }
                }

                try
                {
                    ReloadTabFromDisk(tab);
                    ViewModel.SetStatus($"Reloaded {tab.FileName}: it was changed on disk.");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
                {
                    // Probably still being written; the next check will try again.
                    ViewModel.SetStatus($"Couldn't reload {tab.FileName}: {ex.Message}", StatusType.Warning);
                }
            }
        }
        finally
        {
            _checkingExternalChanges = false;
        }
    }

    #endregion
}
