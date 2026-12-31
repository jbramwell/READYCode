// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using ReadyCode.Models;
using ReadyCode.Shortcuts;

namespace ReadyCode.Views;

// Customizable keyboard shortcuts: connects each ShortcutCatalog command to what it runs, and
// puts the active profile's shortcuts into effect.
public partial class MainWindow
{
    #region Private Fields

    // Catalog ID -> the command it runs (and its parameter, if any).
    private Dictionary<string, (ICommand Command, object? Parameter)> _shortcutCommands = [];

    // The KeyBindings made from the active profile, so they can be taken out again when it changes.
    private readonly List<KeyBinding> _shortcutKeyBindings = [];

    // Two-step shortcuts: first chord -> second chord -> catalog ID.
    private Dictionary<KeyChord, Dictionary<KeyChord, string>> _chordShortcuts = [];

    // Find Next and Find Previous are handled in Window_PreviewKeyDown rather than as KeyBindings,
    // as F3 always was: Find Previous only acts while the Find bar is open, and otherwise leaves
    // its key (Shift+F3 by default) to the Quick Keys binding underneath.
    private Dictionary<KeyChord, string> _previewShortcuts = [];

    // The first chord of a two-step shortcut, once it's been pressed; see Window_PreviewKeyDown.
    private KeyChord? _pendingChord;

    // Shortcuts that stay fixed - Cut, Copy, Paste and the Quick Keys, which are still KeyBindings
    // in MainWindow.xaml - and what each does, so a profile can't take them over.
    private Dictionary<KeyChord, string> _fixedShortcuts = [];

    // Whether the active editor is an assembly file, whose Variables tab shows symbols; see
    // UpdateVariablesToggleToolTip, which also runs when the profile changes.
    private bool _variablesToggleShowsSymbols;

    private const string FindNextId = "Edit.FindNext";
    private const string FindPreviousId = "Edit.FindPrevious";

    #endregion

    #region Shortcuts

    /// <summary>
    /// Gets the keys that can't be given to a command, and what they do: Cut, Copy, Paste, the
    /// Quick Keys, and keys the window handles itself (Ctrl+Tab, Esc).
    /// </summary>
    internal IReadOnlyDictionary<KeyChord, string> FixedShortcuts => _fixedShortcuts;

    // Called once from the constructor, after every command exists.
    private void InitializeShortcuts()
    {
        _fixedShortcuts = CollectFixedShortcuts();

        ICommand Command(Action execute, Func<bool>? canExecute = null) =>
            new RelayCommand(_ => execute(), canExecute == null ? null : _ => canExecute());
        ICommand Toggle(Func<bool> get, Action<bool> set) => Command(() => set(!get()));

        var vm = ViewModel;
        _shortcutCommands = new Dictionary<string, (ICommand, object?)>(StringComparer.Ordinal)
        {
            ["File.NewProgram"] = (FileNewCommand, null),
            ["File.NewBasic"] = (FileNewBasCommand, null),
            ["File.NewAssembly"] = (FileNewAsmCommand, null),
            ["File.OpenFile"] = (FileOpenCommand, null),
            ["File.OpenFolder"] = (FileOpenFolderCommand, null),
            ["File.ReopenClosedEditor"] = (TabReopenClosedCommand, null),
            ["File.CloseEditor"] = (TabCloseCurrentCommand, null),
            ["File.CloseSavedEditors"] = (Command(CloseSavedTabs), null),
            ["File.CloseAllEditors"] = (Command(CloseAllTabs), null),
            ["File.CloseFolder"] = (FileCloseFolderCommand, null),
            ["File.Save"] = (FileSaveCommand, null),
            ["File.SaveAs"] = (FileSaveAsCommand, null),
            ["File.Export"] = (FileExportCommand, null),
            ["File.Import"] = (FileImportCommand, null),
            ["File.PageSetup"] = (vm.FilePageSetupCommand, null),
            ["File.PrintPreview"] = (vm.FilePrintPreviewCommand, null),
            ["File.Print"] = (vm.FilePrintCommand, null),
            ["File.Exit"] = (Command(Close), null),

            ["Edit.Undo"] = (EditUndoCommand, null),
            ["Edit.Redo"] = (EditRedoCommand, null),
            ["Edit.GoToLine"] = (EditGoToLineCommand, null),
            ["Edit.GoToNextBreakpoint"] = (EditGoToNextBreakpointCommand, null),
            ["Edit.GoToPreviousBreakpoint"] = (EditGoToPreviousBreakpointCommand, null),
            ["Edit.GoToDefinition"] = (GoToDefinitionCommand, null),
            ["Edit.Delete"] = (EditDeleteCommand, null),
            ["Edit.CommentSelection"] = (EditCommentCommand, null),
            ["Edit.UncommentSelection"] = (EditUncommentCommand, null),
            ["Edit.MakeUppercase"] = (EditMakeUppercaseCommand, null),
            ["Edit.MakeLowercase"] = (EditMakeLowercaseCommand, null),
            ["Edit.LowerCaseMode"] = (EditToggleLowerCaseModeCommand, null),
            ["Edit.Minify"] = (EditMinifyCommand, null),
            ["Edit.Prettify"] = (EditPrettifyCommand, null),
            ["Edit.Renumber"] = (EditRenumberCommand, null),
            ["Edit.Format"] = (EditFormatCommand, null),
            ["Edit.Find"] = (EditFindCommand, null),
            [FindNextId] = (Command(() =>
            {
                // With the Find bar closed, reopen it with the last search first.
                if (FindBar.Visibility != Visibility.Visible) OpenFind();
                FindNext();
            }), null),
            [FindPreviousId] = (Command(FindPrev, () => FindBar.Visibility == Visibility.Visible), null),
            ["Edit.Replace"] = (EditReplaceCommand, null),
            ["Edit.FindInFiles"] = (EditFindInFilesCommand, null),
            ["Edit.ReplaceInFiles"] = (EditReplaceInFilesCommand, null),

            ["View.FullScreen"] = (ViewFullScreenCommand, null),
            ["View.ColumnGuide"] = (Toggle(() => vm.ShowColumnGuide, v => vm.ShowColumnGuide = v), null),
            ["View.PrimarySideBar"] = (ViewPrimarySideBarCommand, null),
            ["View.SecondarySideBar"] = (ViewSecondarySideBarCommand, null),
            ["View.Explorer"] = (ViewExplorerCommand, null),
            ["View.Variables"] = (ViewVariablesCommand, null),
            ["View.DebugPanel"] = (Toggle(() => vm.IsDebugPanelActive, v => vm.IsDebugPanelActive = v), null),
            ["View.ErrorsPanel"] = (Toggle(() => vm.IsErrorsPanelActive, v => vm.IsErrorsPanelActive = v), null),
            ["View.WordWrap"] = (ViewWordWrapCommand, null),
            ["View.CodeStatistics"] = (ViewCodeStatisticsCommand, null),

            ["Git.Clone"] = (GitCloneCommand, null),
            ["Git.CommitOrStash"] = (GitOpenSourceControlCommand, null),
            ["Git.StashAll"] = (GitStashAllCommand, null),
            ["Git.StashStaged"] = (GitStashStagedCommand, null),
            ["Git.StashUnstaged"] = (GitStashUnstagedCommand, null),
            ["Git.ApplyLatestStash"] = (GitApplyLatestStashCommand, null),
            ["Git.PopLatestStash"] = (GitPopStashCommand, null),
            ["Git.DropAllStashes"] = (GitDropAllStashesCommand, null),
            ["Git.Fetch"] = (GitFetchCommand, null),
            ["Git.Pull"] = (GitPullCommand, null),
            ["Git.Push"] = (GitPushCommand, null),
            ["Git.Sync"] = (GitSyncCommand, null),
            ["Git.PublishBranch"] = (GitPublishBranchCommand, null),
            ["Git.NewBranch"] = (GitNewBranchCommand, null),
            ["Git.SwitchBranch"] = (GitSwitchBranchCommand, null),
            ["Git.MergeBranch"] = (GitMergeBranchCommand, null),
            ["Git.AbortMerge"] = (GitAbortMergeCommand, null),
            ["Git.ManageBranches"] = (GitManageBranchesCommand, null),
            ["Git.OpenRepositoryOnGitHub"] = (GitOpenRepositoryOnGitHubCommand, null),
            ["Git.OpenFileOnGitHub"] = (GitOpenFileOnGitHubCommand, null),
            ["Git.CopyPermalink"] = (GitCopyGitHubPermalinkCommand, null),
            ["Git.ViewPullRequests"] = (GitViewPullRequestsCommand, null),
            ["Git.CreatePullRequest"] = (GitCreatePullRequestCommand, null),
            ["Git.ViewIssues"] = (GitViewIssuesCommand, null),
            ["Git.Refresh"] = (GitRefreshCommand, null),
            ["Git.OpenInFileExplorer"] = (GitOpenInFileExplorerCommand, null),
            ["Git.OpenInTerminal"] = (GitOpenInTerminalCommand, null),
            ["Git.InitializeRepository"] = (GitInitCommand, null),
            ["Git.ManageRemotes"] = (GitManageRemotesCommand, null),
            ["Git.Settings"] = (GitSettingsCommand, null),

            ["C64U.Load"] = (vm.C64UTransferCommand, null),
            ["C64U.StartWithoutDebugging"] = (vm.C64URunCommand, null),
            ["C64U.StartDebugging"] = (vm.DebugStartOrContinueOnC64UCommand, null),
            ["C64U.RestartDebugging"] = (vm.DebugRestartOnC64UCommand, null),
            ["C64U.Reset"] = (vm.C64UResetCommand, null),
            ["C64U.Reboot"] = (vm.C64URebootCommand, null),
            ["C64U.PowerOff"] = (vm.C64UPowerOffCommand, null),
            ["C64U.DisassembleAt"] = (Command(() => OpenDisassemblyTab(DisassemblySource.C64U)), null),
            ["C64U.About"] = (vm.C64USystemInfoCommand, null),

            ["VICE.Load"] = (vm.ViceTransferCommand, null),
            ["VICE.StartWithoutDebugging"] = (vm.ViceRunCommand, null),
            ["VICE.StartDebugging"] = (vm.DebugStartOrContinueOnViceCommand, null),
            ["VICE.RestartDebugging"] = (vm.DebugRestartOnViceCommand, null),
            ["VICE.Reset"] = (vm.ViceResetCommand, null),
            ["VICE.Reboot"] = (vm.ViceRebootCommand, null),
            ["VICE.PowerOff"] = (vm.VicePowerOffCommand, null),
            ["VICE.DisassembleAt"] = (Command(() => OpenDisassemblyTab(DisassemblySource.Vice)), null),
            ["VICE.About"] = (vm.ViceSystemInfoCommand, null),

            ["Preferences.ShowStatusBar"] = (Toggle(() => vm.ShowStatusBar, v => vm.ShowStatusBar = v), null),
            ["Preferences.Settings"] = (PreferencesSettingsCommand, null),

            ["Help.GitHub"] = (vm.HelpGitHubCommand, null),
            ["Help.Docs"] = (vm.HelpDocsCommand, null),
            ["Help.CopyDiagnosticInfo"] = (vm.HelpCopyDiagnosticInfoCommand, null),
            ["Help.About"] = (vm.HelpAboutCommand, null),
        };

        // The debugging commands act on whichever machine is being debugged, so the C64U and
        // VICE menus share them; each menu still has its own entry, with its own shortcut.
        foreach (string machine in new[] { "C64U", "VICE" })
        {
            _shortcutCommands[$"{machine}.Pause"] = (vm.DebugPauseCommand, null);
            _shortcutCommands[$"{machine}.StopDebugging"] = (vm.DebugStopCommand, null);
            _shortcutCommands[$"{machine}.StepOver"] = (vm.DebugStepOverCommand, null);
            _shortcutCommands[$"{machine}.StepInto"] = (vm.DebugStepIntoCommand, null);
            _shortcutCommands[$"{machine}.StepOut"] = (vm.DebugStepOutCommand, null);
            _shortcutCommands[$"{machine}.RunToCursor"] = (DebugRunToCursorCommand, null);
            _shortcutCommands[$"{machine}.ToggleBreakpoint"] = (DebugToggleBreakpointCommand, null);
            _shortcutCommands[$"{machine}.EnableDisableBreakpoint"] = (DebugToggleBreakpointEnabledCommand, null);
            _shortcutCommands[$"{machine}.DeleteAllBreakpoints"] = (DebugDeleteAllBreakpointsCommand, null);
        }

        ApplyShortcuts();
    }

    /// <summary>
    /// Puts the active profile's shortcuts into effect: key bindings, two-step shortcuts, and
    /// the shortcut text in menus and tooltips. Called at startup and when Settings changes the
    /// profile.
    /// </summary>
    private void ApplyShortcuts()
    {
        var map = new ShortcutMap(ViewModel.Settings.GetActiveShortcutProfile());

        foreach (var keyBinding in _shortcutKeyBindings)
            InputBindings.Remove(keyBinding);
        _shortcutKeyBindings.Clear();
        _chordShortcuts = [];
        _previewShortcuts = [];
        _pendingChord = null;

        foreach (var (definition, shortcut) in map.GetBindings())
        {
            if (!_shortcutCommands.TryGetValue(definition.Id, out var target)) continue;

            if (shortcut.Second is { } second)
            {
                if (!_chordShortcuts.TryGetValue(shortcut.First, out var seconds))
                    _chordShortcuts[shortcut.First] = seconds = [];
                seconds.TryAdd(second, definition.Id);
            }
            else if (definition.Id is FindNextId or FindPreviousId)
            {
                _previewShortcuts.TryAdd(shortcut.First, definition.Id);
            }
            else
            {
                // Setting Key and Modifiers (rather than passing a KeyGesture) allows keys such
                // as Delete that a KeyGesture rejects without a modifier.
                var keyBinding = new KeyBinding
                {
                    Command = target.Command,
                    CommandParameter = target.Parameter,
                    Key = shortcut.First.Key,
                    Modifiers = shortcut.First.Modifiers,
                };
                _shortcutKeyBindings.Add(keyBinding);
                InputBindings.Add(keyBinding);
            }
        }

        ShortcutDisplay.Current.SetMap(map);
        UpdateVariablesToggleToolTip();
    }

    // Handles a key for a two-step shortcut or Find Next/Previous; see Window_PreviewKeyDown,
    // which calls this before its own keys. Returns whether the key was used.
    private bool TryHandleShortcutKey(KeyEventArgs e)
    {
        var chord = new KeyChord(e.Key == Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers);

        // The second chord of a two-step shortcut. Whatever it is, the pending shortcut ends; a
        // key that doesn't complete one goes on to do what it normally does.
        if (_pendingChord is { } first)
        {
            _pendingChord = null;
            if (_chordShortcuts.TryGetValue(first, out var seconds) && seconds.TryGetValue(chord, out string? id))
            {
                RunShortcutCommand(id);
                return true;
            }
            return false;
        }

        if (_previewShortcuts.TryGetValue(chord, out string? previewId))
            return RunShortcutCommand(previewId);

        return false;
    }

    // Starts a two-step shortcut if this key is the first chord of one. Called after the Find
    // bar and clipboard keys, so those keep working.
    private bool TryStartChord(KeyEventArgs e)
    {
        var chord = new KeyChord(e.Key == Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers);
        if (!_chordShortcuts.ContainsKey(chord)) return false;
        _pendingChord = chord;
        return true;
    }

    // Runs a catalog command if it can run now. Returns whether it ran.
    private bool RunShortcutCommand(string id)
    {
        if (!_shortcutCommands.TryGetValue(id, out var target) || !target.Command.CanExecute(target.Parameter))
            return false;
        target.Command.Execute(target.Parameter);
        return true;
    }

    // The KeyBindings still in MainWindow.xaml (Cut, Copy, Paste and the Quick Keys), plus the
    // keys Window_PreviewKeyDown keeps for itself.
    private Dictionary<KeyChord, string> CollectFixedShortcuts()
    {
        var fixedShortcuts = new Dictionary<KeyChord, string>
        {
            [new KeyChord(Key.Tab, ModifierKeys.Control)] = "switching editor tabs",
            [new KeyChord(Key.Tab, ModifierKeys.Control | ModifierKeys.Shift)] = "switching editor tabs",
            [new KeyChord(Key.A, ModifierKeys.Control)] = "Select All",
        };
        // Alt and a menu's underlined letter opens that menu.
        foreach (var menu in MainMenu.Items.OfType<MenuItem>())
        {
            if (menu.Header is not string header) continue;
            int underscore = header.IndexOf('_');
            if (underscore < 0 || underscore + 1 >= header.Length) continue;
            if (KeyChord.TryParse("Alt+" + header[underscore + 1], out var altKey))
                fixedShortcuts.TryAdd(altKey, $"opening the {header.Replace("_", "")} menu");
        }

        foreach (var keyBinding in InputBindings.OfType<KeyBinding>())
        {
            // Read from the XAML binding's path: this runs before DataContext is set, so the
            // Command itself isn't there yet.
            string description = BindingOperations.GetBinding(keyBinding, InputBinding.CommandProperty)?.Path.Path switch
            {
                nameof(EditCutCommand) => "Cut",
                nameof(EditCopyCommand) => "Copy",
                nameof(EditPasteCommand) => "Paste",
                _ => ShortcutProfileEditor.QuickKeysUse,
            };
            fixedShortcuts.TryAdd(new KeyChord(keyBinding.Key, keyBinding.Modifiers), description);
        }
        return fixedShortcuts;
    }

    #endregion
}
