// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.ComponentModel;
using System.IO;
using System.Windows.Threading;
using ReadyCode.Diff;
using ReadyCode.Editor;
using ReadyCode.Git;
using ReadyCode.Models;
using ReadyCode.Tokenizer;
using ReadyCode.ViewModels;

namespace ReadyCode.Views;

// The editor's change gutter: green, blue and red markers next to the text for lines that are
// new, changed or removed compared with the version Git has - the staged one, as in VS Code, so
// it matches what Changes in the Source Control panel would show once saved.
//
// Git's version is read once per tab switch and after each status refresh (staging or committing
// changes it); the comparison with the editor's text is redone shortly after typing stops.
public partial class MainWindow
{
    #region Gutter Fields

    private readonly GitChangeMargin _gitChangeMargin = new();
    private readonly DispatcherTimer _gitGutterTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(300) };

    // The tab the gutter is for, and Git's version of its file as the editor would show it -
    // null when there's nothing to compare with (not in the repository, untracked, or not a file).
    private EditorTab? _gitGutterTab;
    private string? _gitGutterBase;

    // Bumped by each new read of Git's version, and each comparison, so a slow one that finishes
    // after a newer one is dropped.
    private int _gitGutterBaseVersion;
    private int _gitGutterComputeVersion;

    #endregion

    #region Gutter Setup

    private void InitializeGitGutter()
    {
        // Added last, so it sits right next to the text (other margins are inserted at the start).
        Editor.TextArea.LeftMargins.Add(_gitChangeMargin);
        _gitChangeMargin.ChangeClicked += async (_, _) => await OpenGitDiffForActiveTabAsync();

        _gitGutterTimer.Tick += async (_, _) =>
        {
            _gitGutterTimer.Stop();
            await UpdateGitGutterAsync();
        };
        Editor.TextChanged += (_, _) =>
        {
            if (_gitGutterBase == null) return;
            _gitGutterTimer.Stop();
            _gitGutterTimer.Start();
        };
        ViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.ActiveTab)) RefreshGitGutterBase();
        };
    }

    #endregion

    #region Gutter Updates

    // Reads Git's version of the active tab's file, then compares. Called on tab switches and
    // after each Git status refresh.
    private async void RefreshGitGutterBase()
    {
        int version = ++_gitGutterBaseVersion;
        var tab = ViewModel.ActiveTab;
        var repository = _gitRepository;
        string? relativePath = tab != null && repository != null ? GitGutterPathFor(tab, repository) : null;

        if (relativePath == null || !ViewModel.Settings.GitEnabled || !ViewModel.Settings.GitShowGutterChanges)
        {
            _gitGutterTab = null;
            _gitGutterBase = null;
            _gitChangeMargin.Changes = [];
            return;
        }

        bool tokenized = tab!.Kind == C64UFileKind.Prg;
        int padding = ViewModel.Settings.LineNumberPadding;
        string? baseText;
        try
        {
            baseText = await Task.Run(async () =>
            {
                // The staged version; null for a file Git doesn't track.
                byte[]? bytes = await repository!.GetFileBytesAsync(string.Empty, relativePath);
                return bytes == null ? null : ToEditorText(bytes, tokenized, padding);
            });
        }
        catch (Exception ex) when (ex is GitCommandException or TimeoutException or IOException or Win32Exception or InvalidOperationException)
        {
            baseText = null;
        }

        if (version != _gitGutterBaseVersion) return;
        _gitGutterTab = tab;
        _gitGutterBase = baseText;
        await UpdateGitGutterAsync();
    }

    // Compares the editor's text with Git's version and shows the result.
    private async Task UpdateGitGutterAsync()
    {
        int version = ++_gitGutterComputeVersion;
        var tab = _gitGutterTab;
        string? baseText = _gitGutterBase;
        if (tab == null || baseText == null || !ReferenceEquals(tab, ViewModel.ActiveTab))
        {
            _gitChangeMargin.Changes = [];
            return;
        }

        string current = tab.Document.Text;
        var changes = await Task.Run(() => GitLineChanges.Compute(baseText, current));
        if (version == _gitGutterComputeVersion && ReferenceEquals(tab, ViewModel.ActiveTab))
            _gitChangeMargin.Changes = changes;
    }

    // The file's path in the repository, with forward slashes - or null if the tab isn't a file
    // in this repository shown as text (hex view, compare and disassembly tabs, files elsewhere).
    private static string? GitGutterPathFor(EditorTab tab, GitRepository repository)
    {
        if (tab.FilePath is not { } path || tab.IsHexMode || tab.IsCompareMode || tab.IsDisassemblyMode || tab.VirtualSourceId != null)
            return null;

        string relative = Path.GetRelativePath(repository.Root, Path.GetFullPath(path));
        if (Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            return null;
        return relative.Replace(Path.DirectorySeparatorChar, '/');
    }

    // Git's bytes as the editor shows the file: a tokenized program as BASIC text, with the same
    // line-number padding the editor adds, so unchanged lines compare equal.
    private static string? ToEditorText(byte[] bytes, bool tokenized, int padding)
    {
        if (!tokenized) return CompareFileResolver.DecodeSourceText(bytes);
        try
        {
            return PadLineNumbers(new PrgConverter().ConvertFromPrg(bytes), padding);
        }
        catch (Exception)
        {
            return null;   // not a program Git's version can be read as - show no markers
        }
    }

    // A click on a marker shows the file's diff, as the Source Control panel does.
    private async Task OpenGitDiffForActiveTabAsync()
    {
        if (ViewModel.ActiveTab is not { FilePath: { } path } tab) return;

        var item = ViewModel.GitChangeGroups.OfType<GitChangeGroup>()
            .Where(g => g.Kind == GitChangeGroupKind.Changes)
            .SelectMany(g => g.Items)
            .FirstOrDefault(i => string.Equals(i.FullPath, Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase));

        if (item != null)
            await OpenGitDiffAsync(item);
        else if (tab.IsModified)
            ViewModel.SetStatus($"Save {tab.FileName} to compare it with the version Git has.");
    }

    #endregion
}
