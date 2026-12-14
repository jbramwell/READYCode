// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.IO;
using ReadyCode.Logging;
using ReadyCode.Shortcuts;

namespace ReadyCode.Settings;

/// <summary>
/// Persisted application settings for ReadyCode.
/// </summary>
public class AppSettings
{
    #region Public Properties

    /// <summary>
    /// Whether the C64U menu is shown in the main menu bar.
    /// </summary>
    public bool ShowC64UMenu { get; set; } = true;

    /// <summary>
    /// The <see cref="C64UUrl"/> a new install starts with: a reminder to enter the device's
    /// address, not a usable URL.
    /// </summary>
    public const string C64UUrlPlaceholder = "http://{YOUR-C64U-IP-ADDRESS-GOES-HERE}/";

    /// <summary>
    /// Base URL of the Commodore 64 Ultimate's REST API (e.g. http://192.168.50.123/).
    /// </summary>
    public string C64UUrl { get; set; } = C64UUrlPlaceholder;

    /// <summary>
    /// Whether the VICE menu is shown in the main menu bar.
    /// </summary>
    public bool ShowViceMenu { get; set; } = true;

    /// <summary>
    /// Path to the VICE emulator executable, used when launching VICE.
    /// </summary>
    public string ViceEmulatorPath { get; set; } = "";

    /// <summary>
    /// Host VICE's binary monitor listens on.
    /// </summary>
    public string ViceMonitorHost { get; set; } = "127.0.0.1";

    /// <summary>
    /// Port VICE's binary monitor listens on.
    /// </summary>
    public int ViceMonitorPort { get; set; } = 6502;

    /// <summary>
    /// Whether to bring the VICE window to the foreground when loading or running a program.
    /// </summary>
    public bool ViceBringToForeground { get; set; } = true;

    /// <summary>
    /// Whether to show a vertical column guide line at the specified column in the editor.
    /// </summary>
    public bool ShowColumnGuide { get; set; } = true;

    /// <summary>
    /// The column at which to show the vertical column guide line for a BASIC tab
    /// (e.g. 40 for the C64, 22 for the VIC-20).
    /// </summary>
    public int BasicColumnGuideColumn { get; set; } = 40;

    /// <summary>
    /// The column at which to show the vertical column guide line for an assembly tab.
    /// </summary>
    public int AsmColumnGuideColumn { get; set; } = 80;

    /// <summary>
    /// The column assembly mnemonics are indented to (e.g. 9 for an 8-space indent).
    /// </summary>
    public int AsmMnemonicIndentColumn { get; set; } = 9;

    /// <summary>
    /// The column inline ";" comments are aligned to in assembly source.
    /// </summary>
    public int AsmCommentAlignColumn { get; set; } = 32;

    /// <summary>
    /// Whether pressing Enter in an assembly tab automatically indents the new line to match the
    /// previous one.
    /// </summary>
    public bool AsmAutoIndent { get; set; } = true;

    /// <summary>
    /// How the assembler packages its output: "Auto" (a tiny BASIC loader stub, so the result
    /// runs on its own with SYS) or "Standalone" (a raw .prg with no loader, starting at
    /// <see cref="AsmDefaultOriginAddress"/> unless the source has its own ".org").
    /// </summary>
    public string AsmOutputMode { get; set; } = "Auto";

    /// <summary>
    /// The memory address standalone assembler output starts at when the source has no ".org"
    /// directive of its own. Only used when <see cref="AsmOutputMode"/> is "Standalone".
    /// </summary>
    public int AsmDefaultOriginAddress { get; set; } = 0xC000;

    /// <summary>
    /// Number of digits to zero-pad line numbers to (e.g. 4 -> 0010, 0020). 0 disables padding.
    /// </summary>
    public int LineNumberPadding { get; set; } = 4;

    /// <summary>
    /// When true, pressing Enter after a non-empty line automatically inserts the next line number.
    /// </summary>
    public bool AutoNumberLines { get; set; } = false;

    /// <summary>
    /// Amount added to the previous line number when auto-numbering (e.g. 10 → 10, 20, 30…).
    /// </summary>
    public int AutoNumberIncrement { get; set; } = 10;

    /// <summary>
    /// Font size used in the code editor.
    /// </summary>
    public int EditorFontSize { get; set; } = 12;

    /// <summary>
    /// Whether the editor wraps long lines.
    /// </summary>
    public bool WordWrap { get; set; } = false;

    /// <summary>
    /// Whether the status bar is visible.
    /// </summary>
    public bool ShowStatusBar { get; set; } = true;

    /// <summary>
    /// Remembered width of the Settings window.
    /// </summary>
    public double SettingsWindowWidth { get; set; } = 750;

    /// <summary>
    /// Remembered height of the Settings window.
    /// </summary>
    public double SettingsWindowHeight { get; set; } = 520;

    /// <summary>
    /// The most recently opened or saved files (up to <see cref="MaxRecentItems"/>), newest first.
    /// </summary>
    public List<string> RecentFiles { get; set; } = new();

    /// <summary>
    /// The most recently opened folders (up to <see cref="MaxRecentItems"/>), newest first.
    /// </summary>
    public List<string> RecentFolders { get; set; } = new();

    /// <summary>
    /// When true, tabs open at the end of the previous session are reopened on startup.
    /// </summary>
    public bool RestoreOpenTabsOnStartup { get; set; } = true;

    /// <summary>
    /// File paths of the tabs open when the app last closed, in tab order. Only populated when
    /// <see cref="RestoreOpenTabsOnStartup"/> is true.
    /// </summary>
    public List<string> OpenTabPaths { get; set; } = new();

    /// <summary>
    /// The subset of <see cref="OpenTabPaths"/> that were showing as a hex byte grid rather than
    /// text when the app last closed, so they're reopened the same way rather than defaulting
    /// back to their auto-detected mode.
    /// </summary>
    public List<string> OpenTabHexModePaths { get; set; } = new();

    /// <summary>
    /// UI color theme: "Light", "Dark", or "C64".
    /// </summary>
    public string Theme { get; set; } = "Light";

    /// <summary>
    /// Remembers the width of the left panel in the main window.
    /// </summary>
    public double LeftPanelWidth { get; set; } = 230;

    /// <summary>
    /// Remembers the width of the right panel in the main window.
    /// </summary>
    public double RightPanelWidth { get; set; } = 230;

    /// <summary>
    /// Whether the bottom panel (Debug/Errors) is open.
    /// </summary>
    public bool IsBottomPanelOpen { get; set; } = false;

    /// <summary>
    /// Remembers the height of the bottom panel.
    /// </summary>
    public double BottomPanelHeight { get; set; } = 200;

    /// <summary>
    /// Remembers which outer bottom-panel tab was last active: "Debug" or "Errors".
    /// </summary>
    public string ActiveBottomPanelTab { get; set; } = "Debug";

    /// <summary>
    /// Remembers which debug-panel tab was last active: "Variables", "Breakpoints", or "CallStack".
    /// </summary>
    public string ActiveDebugPanelTab { get; set; } = "Variables";

    /// <summary>
    /// Whether the editor flags duplicate line numbers, unterminated strings, invalid GOTO/GOSUB
    /// targets, and unmatched NEXT variables as squiggle diagnostics.
    /// </summary>
    public bool EnableLinting { get; set; } = true;

    /// <summary>
    /// Whether FOR/NEXT and multi-line REM statements can be collapsed via code folding, for
    /// a BASIC tab.
    /// </summary>
    public bool EnableCodeFolding { get; set; } = true;

    /// <summary>
    /// Whether runs of consecutive full-line ";" comments can be collapsed via code folding, for
    /// an assembly tab.
    /// </summary>
    public bool AsmEnableCodeFolding { get; set; } = true;

    /// <summary>
    /// Remembers the left position of the main window. Left and Top are
    /// nullable so they can be reset to default (centered) if needed.
    /// </summary>
    public double? MainWindowLeft   { get; set; } = null;

    /// <summary>
    /// Remembers the top position of the main window. Left and Top are
    /// nullable so they can be reset to default (centered) if needed.
    /// </summary>
    public double? MainWindowTop    { get; set; } = null;

    /// <summary>
    /// Remembers the width of the main window. This is used to restore the window
    /// to its previous size on launch, and can be reset to default if needed.
    /// </summary>
    public double  MainWindowWidth  { get; set; } = 1000;

    /// <summary>
    /// Remembers the height of the main window. This is used to restore the window
    /// to its previous size on launch, and can be reset to default if needed.
    /// </summary>
    public double  MainWindowHeight { get; set; } = 700;

    /// <summary>
    /// Remembers whether the main window was maximized when the application last closed.
    /// </summary>
    public bool IsMainWindowMaximized { get; set; } = false;

    /// <summary>
    /// Remembers whether the left panel in the main window is open or closed.
    /// </summary>
    public bool IsLeftPanelOpen { get; set; } = true;

    /// <summary>
    /// Remembers whether the right panel in the main window is open or closed.
    /// </summary>
    public bool IsRightPanelOpen { get; set; } = false;

    /// <summary>
    /// Remembers which right-panel tab was last active: "QuickKeys", "Petscii", or "BasicKeywords".
    /// </summary>
    public string ActiveRightPanel { get; set; } = "QuickKeys";

    /// <summary>
    /// Remembers which left-panel tab was last active: "Explorer", "C64U", "Search" or
    /// "SourceControl".
    /// </summary>
    public string ActiveLeftPanel { get; set; } = "Explorer";

    /// <summary>
    /// Remembers the last folder path used in Open/Save dialogs, to start
    /// from that location next time.
    /// </summary>
    public string LastFolderPath { get; set; } = "";

    /// <summary>
    /// When true, READYCode shows Git information for the open folder: the Source Control
    /// panel, the branch in the status bar, and change markers in the Explorer.
    /// </summary>
    public bool GitEnabled { get; set; } = true;

    /// <summary>
    /// The full path to git.exe, or empty to find it automatically (on PATH, then in the
    /// standard Git for Windows install folders).
    /// </summary>
    public string GitExecutablePath { get; set; } = "";

    /// <summary>
    /// When true, discarding changes in the Source Control panel asks for confirmation first.
    /// </summary>
    public bool GitConfirmDiscard { get; set; } = true;

    /// <summary>
    /// When true, committing first saves any open files in the repository that have unsaved
    /// changes, so what's committed matches what's in the editor.
    /// </summary>
    public bool GitSaveBeforeCommit { get; set; } = true;

    /// <summary>
    /// When true, committing with nothing staged offers to stage every change and commit them
    /// all, as VS Code's "smart commit" does.
    /// </summary>
    public bool GitSmartCommit { get; set; } = true;

    /// <summary>
    /// When true, the Explorer colors changed files and folders and shows a status letter
    /// ("M", "U", ...) next to them.
    /// </summary>
    public bool GitShowExplorerDecorations { get; set; } = true;

    /// <summary>
    /// When true, the editor shows a strip next to the text marking lines that are new, changed
    /// or removed since the version Git has, as VS Code does.
    /// </summary>
    public bool GitShowGutterChanges { get; set; } = true;

    /// <summary>
    /// Which commits the Source Control Graph shows: "Auto" (the current branch and its
    /// upstream), "All" (every branch) or "Branch" (<see cref="GitGraphBranch"/>).
    /// </summary>
    public string GitGraphScope { get; set; } = "Auto";

    /// <summary>
    /// The branch the Graph shows when <see cref="GitGraphScope"/> is "Branch".
    /// </summary>
    public string GitGraphBranch { get; set; } = "";

    /// <summary>
    /// The repository <see cref="GitGraphBranch"/> belongs to: another repository shows Auto.
    /// </summary>
    public string GitGraphBranchRepository { get; set; } = "";

    /// <summary>
    /// Whether the Graph section of the Source Control panel is collapsed.
    /// </summary>
    public bool GitGraphCollapsed { get; set; }

    /// <summary>
    /// The share of the Source Control panel's height (below the commit box) the Graph takes,
    /// from 0 to 1, as last set with the splitter above it.
    /// </summary>
    public double GitGraphHeightShare { get; set; } = 0.5;

    /// <summary>
    /// When true, the Explorer doesn't show ".git" folders (Git's own storage, which editing by
    /// hand can damage). Applies whether or not source control is turned on.
    /// </summary>
    public bool GitHideGitFolder { get; set; } = true;

    /// <summary>
    /// The folder the last clone went in, suggested for the next one. Empty until the first clone.
    /// </summary>
    public string GitCloneParentFolder { get; set; } = "";

    /// <summary>
    /// How Pull and Sync combine remote commits with local ones: "GitConfig" (the user's own
    /// pull.rebase / pull.ff settings), "Merge", "Rebase" or "FastForwardOnly".
    /// </summary>
    public string GitPullMode { get; set; } = "GitConfig";

    /// <summary>
    /// Which remotes READYCode fetches from in the background: "Off" (never), "Default" (the
    /// current branch's remote, else "origin") or "All". Off by default because fetching contacts
    /// the remote's server.
    /// </summary>
    public string GitAutoFetch { get; set; } = "Off";

    /// <summary>
    /// Seconds between automatic fetches when <see cref="GitAutoFetch"/> isn't "Off".
    /// </summary>
    public int GitAutoFetchPeriodSeconds { get; set; } = 180;

    /// <summary>
    /// URL of the READYCode GitHub repository, opened by Help &gt; Visit READYCode on GitHub.
    /// </summary>
    public string GitHubUrl { get; set; } = "https://github.com/jbramwell/READYCode";

    /// <summary>
    /// URL of the READYCode online documentation, opened by Help &gt; View Online Docs.
    /// </summary>
    public string DocsUrl { get; set; } = "https://github.com/jbramwell/READYCode/blob/main/docs/README.md";

    /// <summary>
    /// When true, code will be automatically minified (unnecessary whitespace
    /// removed, etc.) when transferred to the Commodore 64 Ultimate.
    /// </summary>
    public bool MinifyOnTransfer { get; set; } = false;

    /// <summary>
    /// When true, the minify operation will remove unnecessary whitespace
    /// (spaces, tabs, newlines).
    /// </summary>
    public bool MinifyRemoveWhitespace { get; set; } = true;

    /// <summary>
    /// When true, the minify operation will replace zeroes with dots where possible.
    /// </summary>
    public bool MinifyReplaceZeroWithDot { get; set; } = true;

    /// <summary>
    /// When true, the minify operation will convert long numbers to scientific notation
    /// (e.g. 1000 → 1E3).
    /// </summary>
    public bool MinifyUseScientificNotation { get; set; } = true;

    /// <summary>
    /// When true, the minify operation will remove comments (text after REM statements).
    /// </summary>
    public bool MinifyRemoveComments { get; set; } = true;

    /// <summary>
    /// When true, the minify operation will simplify NEXT statements.
    /// </summary>
    public bool MinifySimplifyNext { get; set; } = true;

    /// <summary>
    /// When true, the minify operation will renumber lines to be sequential starting from 1.
    /// </summary>
    public bool MinifyRenumberLines { get; set; } = true;

    /// <summary>
    /// Prettify dialog's own persisted selections (independent of the Settings window) to
    /// add extra whitespace for readability, even if MinifyOnTransfer is true and
    /// MinifyRemoveWhitespace is true.
    /// </summary>
    public bool PrettifyDialogAddWhitespace { get; set; } = true;

    /// <summary>
    /// Prettify dialog's own persisted selections (independent of the Settings window) to
    /// replace dots with zeroes where possible for readability, even if MinifyOnTransfer is
    /// true and MinifyReplaceZeroWithDot is true.
    /// </summary>
    public bool PrettifyDialogReplacePeriodWithZero { get; set; } = true;

    /// <summary>
    /// Prettify dialog's own persisted selections (independent of the Settings window) to
    /// convert numbers in scientific notation back to standard notation for readability, even
    /// if MinifyOnTransfer is true and MinifyUseScientificNotation is true.
    /// </summary>
    public bool PrettifyDialogUseStandardNotation { get; set; } = true;

    /// <summary>
    /// Prettify dialog's own persisted selections (independent of the Settings window) to
    /// add REM statements back to comments for readability, even if MinifyOnTransfer is true and
    /// MinifyRemoveComments is true.
    /// </summary>
    public bool PrettifyDialogAddNextVariables { get; set; } = true;

    /// <summary>
    /// Prettify dialog's own persisted selections (independent of the Settings window) to
    /// convert simplified NEXT statements back to their original form for readability, even if
    /// MinifyOnTransfer is true and MinifySimplifyNext is true.
    /// </summary>
    public bool PrettifyDialogRenumberLines { get; set; } = true;

    /// <summary>
    /// Minify dialog's own persisted selections (independent of the Settings window) to
    /// add extra whitespace for readability, even if MinifyOnTransfer is false and
    /// MinifyRemoveWhitespace is false.
    /// </summary>
    public bool MinifyDialogRemoveWhitespace { get; set; } = true;

    /// <summary>
    /// Minify dialog's own persisted selections (independent of the Settings window) to
    /// replace zeroes with dots where possible, even if MinifyOnTransfer is false and
    /// MinifyReplaceZeroWithDot is false.
    /// </summary>
    public bool MinifyDialogReplaceZeroWithDot { get; set; } = true;

    /// <summary>
    /// Minify dialog's own persisted selections (independent of the Settings window) to
    /// convert long numbers to scientific notation (e.g. 1000 → 1E3) for compactness,
    /// even if MinifyOnTransfer is false and MinifyUseScientificNotation is false.
    /// </summary>
    public bool MinifyDialogUseScientificNotation { get; set; } = false;

    /// <summary>
    /// Minify dialog's own persisted selections (independent of the Settings window) to
    /// remove comments (text after REM statements), even if MinifyOnTransfer is false and
    /// MinifyRemoveComments is false, for compactness.
    /// </summary>
    public bool MinifyDialogRemoveComments { get; set; } = true;

    /// <summary>
    /// Minify dialog's own persisted selections (independent of the Settings window) to
    /// simplify NEXT statements for compactness, even if MinifyOnTransfer is false and
    /// MinifySimplifyNext is false.
    /// </summary>
    public bool MinifyDialogSimplifyNext { get; set; } = false;

    /// <summary>
    /// Minify dialog's own persisted selections (independent of the Settings window) to
    /// renumber lines for compactness, even if MinifyOnTransfer is false and
    /// MinifyRenumberLines is false.
    /// </summary>
    public bool MinifyDialogRenumberLines { get; set; } = false;

    /// <summary>
    /// The keyboard shortcut profile in use: <see cref="ShortcutProfile.DefaultName"/> for the
    /// built-in defaults, or the name of one of <see cref="ShortcutProfiles"/>.
    /// </summary>
    public string ActiveShortcutProfile { get; set; } = ShortcutProfile.DefaultName;

    /// <summary>
    /// The user's own keyboard shortcut profiles (Settings › Keyboard Shortcuts). The built-in
    /// Default profile isn't in this list.
    /// </summary>
    public List<ShortcutProfile> ShortcutProfiles { get; set; } = [];

    /// <summary>
    /// Returns the active shortcut profile, or null when it's the Default profile (or names a
    /// profile that no longer exists).
    /// </summary>
    /// <returns>The active profile, or null for Default.</returns>
    public ShortcutProfile? GetActiveShortcutProfile() =>
        ShortcutProfiles.FirstOrDefault(p => string.Equals(p.Name, ActiveShortcutProfile, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Gets the per-user folder (under %AppData%) that holds the settings file, debug config, and
    /// error log - or the folder named by the <c>READYCODE_DATA_DIR</c> environment variable, if
    /// set, which the UI smoke tests (ReadyCode.UITests) use to run against throwaway settings
    /// instead of the developer's own. Static, so it is never serialized into the settings file.
    /// </summary>
    public static string DataDirectory =>
        Environment.GetEnvironmentVariable(DataDirectoryOverrideVariable) is { Length: > 0 } overrideDir
            ? overrideDir
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "READYCode");

    /// <summary>
    /// The environment variable that, when set, replaces <see cref="DataDirectory"/>'s location.
    /// </summary>
    public const string DataDirectoryOverrideVariable = "READYCODE_DATA_DIR";

    #endregion

    #region Public Methods

    /// <summary>
    /// Loads settings from disk - or from the previous save's backup if the settings file is
    /// damaged (see <see cref="JsonSettingsFile"/>) - falling back to defaults if neither exists
    /// or can be read.
    /// </summary>
    /// <returns>The loaded settings, or defaults if loading fails.</returns>
    public static AppSettings Load() =>
        JsonSettingsFile.Load<AppSettings>(SettingsFilePath, ErrorLog.Write) ?? new AppSettings();

    /// <summary>
    /// How many recent files, and how many recent folders, File › Open Recent remembers.
    /// </summary>
    public const int MaxRecentItems = 10;

    /// <summary>
    /// Adds a file path to the list of recent files, moving it to the front if it's already
    /// there (in any letter case), and keeping at most <see cref="MaxRecentItems"/>.
    /// </summary>
    /// <param name="path">The file path to add.</param>
    public void AddRecentFile(string path) => AddRecent(RecentFiles, path);

    /// <summary>
    /// Adds a folder path to the list of recent folders, moving it to the front if it's already
    /// there (in any letter case), and keeping at most <see cref="MaxRecentItems"/>.
    /// </summary>
    /// <param name="path">The folder path to add.</param>
    public void AddRecentFolder(string path) => AddRecent(RecentFolders, Path.TrimEndingDirectorySeparator(path));

    /// <summary>
    /// Forgets the recent files and folders (File › Open Recent › Clear Recently Opened).
    /// </summary>
    public void ClearRecent()
    {
        RecentFiles.Clear();
        RecentFolders.Clear();
    }

    private static void AddRecent(List<string> list, string path)
    {
        list.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        list.Insert(0, path);
        if (list.Count > MaxRecentItems)
            list.RemoveRange(MaxRecentItems, list.Count - MaxRecentItems);
    }

    /// <summary>
    /// Persists the application settings to disk, crash-safely (see <see cref="JsonSettingsFile"/>).
    /// </summary>
    public void Save() => JsonSettingsFile.Save(SettingsFilePath, this);

    #endregion

    #region Private Methods

    /// <summary>
    /// Gets the file path for the settings file.
    /// </summary>
    private static string SettingsFilePath => Path.Combine(DataDirectory, "settings.json");

    #endregion
}
