// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace ReadyCode.Shortcuts;

/// <summary>
/// A command whose keyboard shortcut can be changed.
/// </summary>
/// <param name="Id">
/// The command's stable ID, e.g. "File.Save". Saved profiles refer to commands by this ID, so it
/// never changes, even if the menu item is renamed or moved.
/// </param>
/// <param name="Category">The group it's listed under in Settings: its top-level menu.</param>
/// <param name="Name">Where it is in the menus, e.g. "New › BASIC File (.bas)".</param>
/// <param name="Defaults">The shortcuts it has in the Default profile; empty if none.</param>
public sealed record ShortcutDefinition(string Id, string Category, string Name, IReadOnlyList<KeySequence> Defaults);

/// <summary>
/// Every command whose shortcut can be changed, with its default shortcuts - which together make
/// up the built-in Default profile. This covers the commands in the main menu, plus a few from
/// the tab and editor context menus that have shortcuts of their own. Cut, Copy and Paste
/// aren't here: their shortcuts are the operating system's, so they can't be changed.
/// </summary>
public static class ShortcutCatalog
{
    #region Private Fields

    private static readonly List<ShortcutDefinition> _all = [];

    private static readonly Dictionary<string, ShortcutDefinition> _byId = new(StringComparer.Ordinal);

    #endregion

    #region Constructors

    static ShortcutCatalog()
    {
        const string file = "File";
        Add("File.NewProgram", file, "New › Program File (.prg)", "Ctrl+N");
        Add("File.NewBasic", file, "New › BASIC File (.bas)", "Ctrl+Shift+N");
        Add("File.NewAssembly", file, "New › Assembly File (.asm)", "Ctrl+Alt+N");
        Add("File.OpenFile", file, "Open File...", "Ctrl+O");
        Add("File.OpenFolder", file, "Open Folder...", "Ctrl+K Ctrl+O");
        Add("File.ReopenClosedEditor", file, "Open Recent › Reopen Closed Editor", "Ctrl+Shift+T");
        Add("File.CloseEditor", file, "Close Editor", "Ctrl+F4");
        Add("File.CloseSavedEditors", file, "Close Saved Editors (tab menu › Close Saved)", "Ctrl+K U");
        Add("File.CloseAllEditors", file, "Close All Editors (tab menu › Close All)", "Ctrl+K W");
        Add("File.CloseFolder", file, "Close Folder", "Ctrl+K F");
        Add("File.Save", file, "Save", "Ctrl+S");
        Add("File.SaveAs", file, "Save As...", "Ctrl+Shift+S");
        Add("File.Export", file, "Export...");
        Add("File.Import", file, "Import...");
        Add("File.PageSetup", file, "Page Setup...");
        Add("File.PrintPreview", file, "Print Preview...");
        Add("File.Print", file, "Print...", "Ctrl+P");
        Add("File.Exit", file, "Exit");

        const string edit = "Edit";
        Add("Edit.Undo", edit, "Undo", "Ctrl+Z");
        Add("Edit.Redo", edit, "Redo", "Ctrl+Y");
        Add("Edit.GoToLine", edit, "Go to Line...", "Ctrl+G");
        Add("Edit.GoToNextBreakpoint", edit, "Go to Next Breakpoint", "Ctrl+F8");
        Add("Edit.GoToPreviousBreakpoint", edit, "Go to Previous Breakpoint", "Ctrl+Shift+F8");
        Add("Edit.GoToDefinition", edit, "Go to Definition (editor menu)", "F12");
        Add("Edit.Delete", edit, "Delete", "Delete");
        Add("Edit.CommentSelection", edit, "Comment Selection", "Ctrl+K Ctrl+C");
        Add("Edit.UncommentSelection", edit, "Uncomment Selection", "Ctrl+K Ctrl+U");
        Add("Edit.MakeUppercase", edit, "Make Uppercase", "Ctrl+Shift+U");
        Add("Edit.MakeLowercase", edit, "Make Lowercase");
        Add("Edit.LowerCaseMode", edit, "Lower Case Mode", "Ctrl+Shift+L");
        Add("Edit.Minify", edit, "Minify Code", "Ctrl+M");
        Add("Edit.Prettify", edit, "Prettify Code", "Ctrl+Shift+M");
        Add("Edit.Renumber", edit, "Renumber Code", "Ctrl+R");
        Add("Edit.Format", edit, "Format Code", "Ctrl+K Ctrl+F");
        Add("Edit.Find", edit, "Find", "Ctrl+F");
        Add("Edit.FindNext", edit, "Find Next", "F3");
        Add("Edit.FindPrevious", edit, "Find Previous", "Shift+F3");
        Add("Edit.Replace", edit, "Replace", "Ctrl+H");
        Add("Edit.FindInFiles", edit, "Find in Files", "Ctrl+Shift+F");
        Add("Edit.ReplaceInFiles", edit, "Replace in Files", "Ctrl+Shift+H");

        const string view = "View";
        Add("View.FullScreen", view, "Full Screen", "Alt+Shift+Enter");
        Add("View.ColumnGuide", view, "Column Guide");
        Add("View.PrimarySideBar", view, "Primary Side Bar", "Ctrl+B");
        Add("View.SecondarySideBar", view, "Secondary Side Bar", "Ctrl+Alt+B");
        Add("View.Explorer", view, "Explorer", "Ctrl+Shift+E");
        Add("View.Variables", view, "Variables", "Ctrl+Alt+V");
        Add("View.DebugPanel", view, "Debug Panel");
        Add("View.ErrorsPanel", view, "Errors Panel");
        Add("View.WordWrap", view, "Word Wrap", "Alt+Z");
        Add("View.CodeStatistics", view, "Code Statistics");

        const string git = "Git";
        Add("Git.Clone", git, "Clone Repository...");
        Add("Git.CommitOrStash", git, "Commit or Stash...", "Ctrl+Shift+G");
        Add("Git.StashAll", git, "Stash › Stash All Changes...");
        Add("Git.StashStaged", git, "Stash › Stash Staged Changes...");
        Add("Git.StashUnstaged", git, "Stash › Stash Unstaged Changes...");
        Add("Git.ApplyLatestStash", git, "Stash › Apply Latest Stash");
        Add("Git.PopLatestStash", git, "Stash › Pop Latest Stash");
        Add("Git.DropAllStashes", git, "Stash › Drop All Stashes...");
        Add("Git.Fetch", git, "Fetch");
        Add("Git.Pull", git, "Pull");
        Add("Git.Push", git, "Push");
        Add("Git.Sync", git, "Sync");
        Add("Git.PublishBranch", git, "Publish Branch...");
        Add("Git.NewBranch", git, "New Branch...");
        Add("Git.SwitchBranch", git, "Switch Branch...");
        Add("Git.MergeBranch", git, "Merge Branch...");
        Add("Git.AbortMerge", git, "Abort Merge");
        Add("Git.ManageBranches", git, "Manage Branches...");
        Add("Git.OpenRepositoryOnGitHub", git, "GitHub › Open Repository on GitHub");
        Add("Git.OpenFileOnGitHub", git, "GitHub › Open File on GitHub");
        Add("Git.CopyPermalink", git, "GitHub › Copy Permalink");
        Add("Git.ViewPullRequests", git, "GitHub › View Pull Requests");
        Add("Git.CreatePullRequest", git, "GitHub › Create Pull Request");
        Add("Git.ViewIssues", git, "GitHub › View Issues");
        Add("Git.Refresh", git, "Refresh");
        Add("Git.OpenInFileExplorer", git, "Open in File Explorer");
        Add("Git.OpenInTerminal", git, "Open in Terminal");
        Add("Git.InitializeRepository", git, "Initialize Repository");
        Add("Git.ManageRemotes", git, "Manage Remotes...");
        Add("Git.Settings", git, "Settings...");

        // The C64U and VICE menus hold the same debugging commands; VICE's shortcuts add Alt.
        AddMachine("C64U", "", "About My C64U");
        AddMachine("VICE", "Alt+", "About VICE");

        const string preferences = "Preferences";
        Add("Preferences.ShowStatusBar", preferences, "Show Status Bar");
        Add("Preferences.Settings", preferences, "Settings...", "Ctrl+,");

        const string help = "Help";
        Add("Help.GitHub", help, "Visit READYCode on GitHub");
        Add("Help.Docs", help, "View Online Docs");
        Add("Help.CopyDiagnosticInfo", help, "Copy Diagnostic Info");
        Add("Help.About", help, "About READYCode");
    }

    #endregion

    #region Public Properties

    /// <summary>
    /// Gets every command whose shortcut can be changed, in menu order.
    /// </summary>
    public static IReadOnlyList<ShortcutDefinition> All => _all;

    #endregion

    #region Public Methods

    /// <summary>
    /// Finds a command by its ID.
    /// </summary>
    /// <param name="id">The command's ID, e.g. "File.Save".</param>
    /// <returns>The command, or null if there's none with that ID.</returns>
    public static ShortcutDefinition? Find(string id) => _byId.GetValueOrDefault(id);

    #endregion

    #region Private Methods

    private static void Add(string id, string category, string name, params string[] defaults)
    {
        var definition = new ShortcutDefinition(id, category, name, defaults.Select(KeySequence.Parse).ToList());
        _all.Add(definition);
        _byId.Add(id, definition);
    }

    // One machine's menu (C64U or VICE). "alt" is added to every debugging shortcut, so the
    // VICE versions are the C64U ones with Alt held.
    private static void AddMachine(string machine, string alt, string aboutName)
    {
        string Keys(string shortcut) => shortcut.Length == 0 ? "" : alt + shortcut;
        void AddDebug(string command, string name, string shortcut)
        {
            if (shortcut.Length == 0) Add($"{machine}.{command}", machine, name);
            else Add($"{machine}.{command}", machine, name, Keys(shortcut));
        }

        Add($"{machine}.Load", machine, "Load");
        AddDebug("StartWithoutDebugging", "Start Without Debugging", "Ctrl+F5");
        AddDebug("StartDebugging", "Start Debugging / Continue", "F5");
        AddDebug("Pause", "Pause", "F6");
        AddDebug("RestartDebugging", "Restart Debugging", "Ctrl+Shift+F5");
        AddDebug("StopDebugging", "Stop Debugging", "Shift+F5");
        AddDebug("StepOver", "Step Over", "F10");
        AddDebug("StepInto", "Step Into", "F11");
        AddDebug("StepOut", "Step Out", "Shift+F11");
        AddDebug("RunToCursor", "Run to Cursor", "Ctrl+F10");
        AddDebug("ToggleBreakpoint", "Toggle Breakpoint", "F9");
        AddDebug("EnableDisableBreakpoint", "Enable/Disable Breakpoint", "Ctrl+F9");
        AddDebug("DeleteAllBreakpoints", "Delete All Breakpoints", "Ctrl+Shift+F9");
        Add($"{machine}.Reset", machine, "Reset");
        Add($"{machine}.Reboot", machine, "Reboot");
        Add($"{machine}.PowerOff", machine, "Power Off");
        Add($"{machine}.DisassembleAt", machine, "Disassemble at...");
        Add($"{machine}.About", machine, aboutName);
    }

    #endregion
}
