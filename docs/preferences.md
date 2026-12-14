# Preferences

![The Preferences window](../images/READYCode-Preferences.png)

READYCode's settings live in one place: **Preferences > Settings...** (Ctrl+,), organized as a tree of categories on the left of the Settings window. This page walks through what each category controls.

## Application > General

- **Restore previous session** - whether previously open tabs (and which ones were in Hex Editor mode) are reopened automatically the next time you launch READYCode.
- **Theme** - Light, Dark, or a Commodore-64-palette theme, switchable at any time without restarting.

## Application > Keyboard Shortcuts

Change the keyboard shortcut for any menu command, and keep sets of shortcuts as named **profiles**.

- **Profile** - **Default** has READYCode's own shortcuts (listed in [Keyboard Shortcuts](keyboard-shortcuts.md)). It can't be changed, so you can always switch back to it. **New...** creates a profile that starts with the selected profile's shortcuts; **Rename...**, **Delete** and **Reset All** (every command back to its default) work on the selected profile. Changing a shortcut while Default is selected asks for a name and creates a new profile for the change.
- **Shortcuts** - every command, grouped by menu. Shortcuts that differ from Default are highlighted. **Search** matches a command's name or its shortcut (try `Ctrl+Shift`).
- **Changing a shortcut** - select a command, click in the box below the list and press the keys, then click **Assign**. For a two-step shortcut such as Ctrl+K Ctrl+O, press the second keys within two seconds of the first. **Remove** leaves the command with no shortcut, and **Reset** gives it its default again.
- If the keys are already another command's shortcut, READYCode asks before moving them. Some keys can't be used: letters, numbers and other typing keys without Ctrl or Alt (function keys and Delete are fine), keys the editor uses for moving around and editing (arrows, Home, End, Page Up/Down, Backspace, Tab, Space, Enter, Insert), Windows-key combinations, Cut/Copy/Paste, Select All (Ctrl+A), the Quick Keys, Ctrl+Tab, and Alt with a menu's underlined letter (Alt+F opens the File menu).

Your changes take effect when you click **OK**.

## Text Editor > General

- **Editor font size** - adjustable from 6 to 72, shared by the BASIC/Assembly editor, the Disassembler, and the Hex Editor.

## BASIC > Formatting

- **Line number zero-padding** - keeps line numbers a consistent width.
- **Auto-number lines** - automatically inserts the next line number when you press Enter, plus the increment to use.
- **Column guide** - a vertical guide marking a chosen column in BASIC tabs, useful for keeping lines within a target width (40 for the C64, 22 for the VIC-20).

## BASIC > Code Analysis

- **Linting** - toggles the inline diagnostics that flag duplicate line numbers, bad `GOTO`/`GOSUB` targets, unmatched `NEXT`, and unterminated strings.
- **Code folding** - toggles the ability to collapse `REM` blocks and `FOR`/`NEXT` loops in a BASIC tab.

## BASIC > Minify

- **Minify code when transferring to/running on the C64U** - automatically applies Minify's transformations to a copy of your program before sending it to the C64 Ultimate, leaving your working copy untouched. The same six options available in the [Minify dialog](minify-and-prettify.md) are configured here for this automatic pass.

## Assembly > Formatting

- **Mnemonic indent column** - column mnemonics (`LDA`, `STA`, `JMP`, etc.) and `.byte` lines are indented to, in the Disassembler's output and via Auto-indent below.
- **Comment alignment column** - column inline `;` comments are aligned to, in the Disassembler's output and via Auto-indent below.
- **Column guide** - a vertical guide marking a chosen column in assembly tabs, independent of BASIC's own column guide setting.
- **Auto-indent** - when enabled, pressing Enter normalizes the line you're leaving: a bare mnemonic line (not preceded by a label) is indented to the Mnemonic indent column and its mnemonic is upper-cased, and the new line is indented to match; any line with an inline `;` comment has that comment realigned to the Comment alignment column, regardless of whether it's a mnemonic, label, or directive line. A whole-line comment, a label-only line (e.g. `loop:`), or a blank line is left untouched.

## Assembly > Code Analysis

- **Code folding** - toggles the ability to collapse runs of consecutive full-line `;` comments in an assembly tab, independent of BASIC's own code folding setting.

## Assembly > Assembler

- **Output** - whether assembled code is packaged as a runnable program with an auto-generated BASIC loader stub ("Auto"), or as a standalone `.prg` with no loader ("Standalone"). Applies whenever a tab is transferred or run on the C64 Ultimate or VICE, and to the Code Statistics and Symbol Explorer's assembled-byte/address figures. An explicit `.org` directive in the source always wins over this setting.
- **Default origin address** - the memory address standalone output starts at (e.g. `$C000`), used when the source has no `.org` directive of its own.

## Commodore > Commodore 64 Ultimate

- **Show C64U Menu** - hides the C64U menu entirely if you do not use one.
- **C64U REST API base URL** - the address of your C64 Ultimate on your local network.

## Commodore > VICE Emulator

- **Show VICE Menu** - hides the VICE menu entirely if you do not use it.
- **Bring VICE to the foreground** - automatically switches to the VICE window whenever you load or run a program.
- **Emulator executable path** - the location of your VICE executable (for example `x64sc.exe`), with a Browse button to locate it.
- **Binary monitor host and port** - where READYCode connects to control VICE, defaulting to `127.0.0.1:6502`.

See [Transferring to Hardware and Emulators](c64-ultimate-and-vice.md) for what these two integrations actually do.

## Source Control > Git

- **Enable source control** - turns on the Source Control panel, the branch name in the status bar and the Explorer's change markers. On by default.
- **Git path** - the location of `git.exe`, with a Browse button. Leave it blank to find Git automatically: on your `PATH`, then in the usual Git for Windows install folders.
- **Ask before discarding changes** - asks for confirmation before discarding changes. On by default.
- **Save open files before committing** - saves open files in the repository that have unsaved changes before committing, so the commit includes them. On by default.
- **When nothing is staged, offer to stage and commit all changes** - committing with nothing staged offers to stage everything first. When this is off, the commit stops and explains instead. On by default.
- **Show changes in the Explorer** - colors changed files in the Explorer and shows their status letter. On by default.
- **Show changed lines in the editor gutter** - marks new (green), changed (blue) and removed (red) lines next to the text as you edit. On by default.
- **Pull** - how Pull and Sync combine new commits from the remote with your own when both have changed. **Use my Git settings** (the default) follows your own Git `pull.rebase` and `pull.ff` settings, so READYCode behaves as Git does in a terminal. **Merge** makes a merge commit, **Rebase** replays your commits on top of the remote's, and **Fast-forward only** stops instead of combining them.
- **Auto fetch** - fetches new commits in the background, so the status bar shows when there's something to pull. Choose **Off** (the default), **From the current branch's remote** or **From all remotes**, and how many seconds to wait between fetches (30 to 86,400; the default is 180). Auto fetch contacts the remote's server, runs only while READYCode is the active window, and never asks you to sign in.
- **Hide .git folders in the Explorer** - keeps Git's own `.git` folder, where it stores the repository's history, out of the Explorer, so it isn't edited by accident. On by default, and applies even when source control is turned off.

See [Source Control (Git)](source-control.md) for how these are used.

## Other things READYCode remembers

Beyond the settings above, READYCode also quietly remembers window position and size, panel widths and open/closed state, which reference panel tab was last active, the last folder used in Open/Save dialogs, and up to ten recently opened files, none of which require a Preferences entry of their own.

---

[Back to Documentation Home](README.md)
