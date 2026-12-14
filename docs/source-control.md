# Source Control (Git)

If your project folder is a Git repository, READYCode can show what you've changed, stage files and commit them without leaving the editor. It works much like the Source Control view in VS Code.

## Requirements

READYCode uses the Git you already have installed. It doesn't include Git itself. Install [Git for Windows](https://git-scm.com/download/win), then restart READYCode. READYCode looks for `git.exe` in three places, in this order:

1. the path set in **Preferences > Source Control > Git**
2. your `PATH`
3. the usual Git for Windows install folders

If Git isn't found, the Source Control panel says so and offers a link to download it.

READYCode uses your normal Git configuration: your name and email, `.gitignore` files, line-ending settings and credential helpers all apply.

## Opening the Source Control panel

Click the branch icon in the left activity bar, or press **Ctrl+Shift+G**. A number on the icon shows how many files have changed. You can also use **Git > Commit or Stash...**.

The panel follows the folder open in the Explorer:

- **No folder open:** the panel offers **Open Folder** and **Clone Repository**.
- **The folder isn't in a repository:** the panel offers **Initialize Repository**, which runs `git init` in the folder, and **Clone Repository**.
- **The folder is inside a repository:** the panel shows the repository's changes. The folder can be a subfolder of the repository. Changes anywhere in the repository are listed.

## The status bar

When a repository is open, the left end of the status bar shows the current branch. A `*` after the name means there are uncommitted changes. Click the branch name to switch branches (see [Branches](#branches)).

Next to the branch is the **Synchronize Changes** button (two circling arrows). Click it to pull and then push, as **Git > Sync** does. For a branch that isn't on a remote yet, it shows a cloud with an arrow instead and publishes the branch (see [Publishing a branch](#publishing-a-branch)). If the branch differs from its remote branch, the button also shows how many commits there are to pull (`↓`) and push (`↑`), for example `2↓ 1↑`. The arrows spin while a fetch, pull, push or sync is running.

When `HEAD` is detached, the status bar shows the short commit ID instead of a branch name.

## Changes, Staged Changes and Merge Changes

Changed files are listed in up to three sections:

- **Merge Changes** - files with unresolved merge conflicts. Open the file, fix the conflict markers, save, and then stage it to mark it resolved.
- **Staged Changes** - changes that the next commit will include.
- **Changes** - changes in your files that aren't staged yet, including new files Git isn't tracking.

Each file shows its name, its folder, and a status letter:

| Letter | Meaning |
| --- | --- |
| M | Modified |
| A | Added (new file staged for the first time) |
| U | Untracked (new file Git doesn't know about yet) |
| D | Deleted |
| R | Renamed |
| C | Copied |
| ! | Conflict |

Each section heading shows how many files it holds. Point at a heading to show buttons that act on the whole section:

- **Stash Unstaged Changes** (Changes only) - sets the unstaged changes aside, including new files, and leaves the staged ones ready to commit. See [Stashing](#stashing).
- **Open Changes** - opens the diff of every file in the section, each in its own tab. READYCode checks first if that's more than 10 tabs.
- **Discard All Changes** (Changes only)
- **Stage All Changes**, or **Unstage All Changes** on Staged Changes

Point at a file to show buttons that stage it (**+**), unstage it (**−**) or discard its changes. Right-click a file for more options:

- **Open Changes**
- **Open File**
- **Stage Changes**, **Unstage Changes** or **Discard Changes**
- **Add to .gitignore**
- **Reveal in File Explorer**

To open a file's diff, click it (or select it and press Enter). To open the file itself, double-click it.

### Viewing changes

The diff opens in a compare tab, the same view as [comparing files](file-management.md):

- For a file under **Changes**, it compares the staged version (or the last commit) with the file on disk.
- For a file under **Staged Changes**, it compares the last commit with the staged version.

Tokenized BASIC `.prg` files are compared as readable BASIC listings, and machine-language files are compared as disassembly, so you can see what really changed in a binary program. Opening the diff for the same file again reuses its tab. Other binary files, such as disk images, can't be compared.

### Discarding changes

Discarding a change can't be undone, so READYCode asks first. You can turn the question off in Preferences. When you discard a file Git isn't tracking yet, READYCode moves the file to the Recycle Bin instead of deleting it. Open tabs for the files are reloaded from disk.

### Stashing

A stash sets changes aside without committing them and puts the files back as they were, so you can work on something else and bring the changes back later. Stash commands are in **Git > Stash** and in the panel's **...** menu:

- **Stash All Changes...** - stashes everything, staged and unstaged, including new files.
- **Stash Staged Changes...** - stashes only what's staged. Unstaged changes and new files stay. Needs Git 2.35 or later.
- **Stash Unstaged Changes...** - stashes the unstaged changes and new files, and leaves what's staged ready to commit. This lets you commit part of your work while the rest is put away. The **Changes** heading has a button for it too.
- **Apply Latest Stash** - brings back the most recent stash's changes and keeps the stash.
- **Pop Latest Stash** - brings back the most recent stash's changes and removes the stash.
- **Drop All Stashes...** - deletes every stash, after asking.

Each stash command asks for an optional message, so you can tell your stashes apart. Leave it blank to use Git's own description, such as "WIP on main: 1a2b3c4 Add title screen".

#### The Stashes section

When the repository has stashes, a **Stashes** section appears at the bottom of the Source Control panel, newest first. Each row shows the stash's message, its name (such as `stash@{0}`) and how old it is. Hover over a stash for its buttons:

- **Apply Stash** - brings back its changes and keeps the stash.
- **Pop Stash** - brings back its changes and removes the stash.
- **Drop Stash** - deletes the stash, after asking. Its changes can't be brought back.

Right-click a stash for the same actions, plus **Open Changes**, which shows every file's diff. Expand a stash to see the files it changes, and click a file to see what the stash changes in it: the file as it was when you stashed it, compared with the commit it was stashed on. Tokenized programs show as BASIC, as in other diffs.

Open tabs are brought up to date as described in [Files changed on disk](file-management.md#files-changed-on-disk). If a stash's changes conflict with changes you've made since, Git keeps the stash, READYCode shows Git's message, and the conflicting files are listed under **Merge Changes**.

## Committing

Type a message in the box at the top of the panel, then press **Ctrl+Enter** or click **Commit**. The first line of the message is its summary.

Before committing, READYCode does three things:

- **Saves your work.** Git commits what's on disk, so READYCode first saves any open files in the repository that have unsaved changes. You can turn this off in Preferences.
- **Checks what's staged.** If nothing is staged, READYCode offers to stage all your changes and commit them together. You can turn this off in Preferences.
- **Checks for conflicts.** If a file still has merge conflicts, the commit stops until you resolve them.

If Git doesn't know your name and email yet, READYCode asks for them. It saves them either for every repository on this computer or just for this one. Git records them in each commit you make.

### Other ways to commit

The arrow beside **Commit** opens a menu:

- **Commit** - the same as the Commit button.
- **Commit (Amend)** - replaces the last commit with one that also includes what's staged. If you've typed a message, it replaces the last commit's message; if the box is empty, the message is kept. If the last commit has already been pushed, READYCode warns you first: amending it means the next push is refused until you force-push from a terminal.
- **Commit & Push** - commits, then pushes.
- **Commit & Sync** - commits, then pulls and pushes.
- **Commit & Create Pull Request** - commits, pushes, then opens GitHub's page for creating a pull request from your branch. This works for repositories on github.com. READYCode checks before committing, and stops if you're on the repository's default branch (such as `main`), because a pull request needs its changes on a separate branch.

## Pushing, pulling and syncing

These are in the **Git** menu and the panel's **...** menu:

- **Fetch** - downloads new commits from the remotes without changing your files. The status bar then shows how far behind you are.
- **Pull** - brings your branch up to date with its remote branch. If your branch and the remote branch have both changed, the **Pull** setting in [Preferences > Source Control](preferences.md#source-control--git) decides whether they're merged, rebased, or not combined at all. By default it follows your own Git `pull.rebase` setting; if that isn't set either, Git explains how to choose.
- **Push** - uploads your commits. If the branch isn't on a remote yet, it publishes the branch instead.
- **Sync** - pulls, then pushes. For a branch that isn't on a remote yet, it publishes the branch.
- **Publish Branch...** - see below.

When there's nothing to commit but your branch is ahead of or behind its remote branch, the Commit button becomes **Sync Changes**, with the number of commits to pull (↓) and push (↑).

After a pull, open tabs are brought up to date as described in [Files changed on disk](file-management.md#files-changed-on-disk).

While a fetch, pull, push or sync is running, a **Cancel** button appears in the status bar. Use it if the command is taking too long, for example when a server isn't responding. A command that can't continue also stops on its own after 5 minutes. If a cancelled pull leaves Git reporting that `index.lock` exists, make sure no other Git program is running, then delete `.git\index.lock`.

### Publishing a branch

A new branch exists only on your PC until you publish it. When there's nothing to commit and the current branch isn't on a remote yet, the Commit button becomes **Publish Branch**. Click it (or use **Git > Publish Branch...**, the status bar's cloud button, Push or Sync) to push the branch to a remote under the same name and make it track the pushed branch, so later pulls and pushes know where to go.

- With one remote, the branch is published there.
- With several, READYCode asks which remote to publish to.
- With none, READYCode offers to add one first (see [Remotes](#remotes)). On GitHub, create an empty repository, then copy its URL from the **Code** button.

### Auto fetch

To have READYCode fetch for you, turn on **Auto fetch** in [Preferences > Source Control](preferences.md#source-control--git). It fetches from the current branch's remote (or from all remotes, if you choose that) a few seconds after you open a folder, then every 3 minutes by default. The status bar's sync arrows spin while it runs, and the ↓ count shows any new commits to pull. Auto fetch never changes your files.

Auto fetch runs only while READYCode is the active window. If a fetch falls due while you're in another program, it runs when you switch back. It steps aside for any Git command you start, and a Fetch, Pull, Push or Sync you run restarts its clock.

Auto fetch never asks you to sign in or for an SSH key's passphrase. If the remote needs either, the fetch fails and the status bar says so once. Run **Fetch** yourself to sign in, and auto fetch uses the saved sign-in from then on.

Signing in to GitHub and other HTTPS servers is handled by Git Credential Manager, which comes with Git for Windows and shows its own sign-in window the first time.

## Branches

### Switching branches

Click the branch name in the status bar, or use **Git > Switch Branch...**. A list of branches opens at the top of the window, with local branches first and then remote branches. Type to filter it, use the arrow keys to choose, and press **Enter**. Press **Esc** or click elsewhere to close it.

Choosing a remote branch, such as `origin/feature`, creates a local branch `feature` that tracks it and switches to that, unless you already have a local `feature`. Uncommitted changes come with you when you switch. If they'd be overwritten by the other branch's version of a file, Git stops and explains; commit or stash them first.

The top of the list also offers **Create new branch...** and **Create new branch from...**. If you've typed a name, it's filled in for you.

### Creating, renaming and deleting branches

**Git > New Branch...** asks for a name and the branch to base it on (the current branch, unless you choose another), and whether to switch to it. Names can't contain spaces; READYCode explains if a name can't be used.

In the panel's **...** menu, **Branch** also has:

- **Rename Branch...** - renames the current branch.
- **Delete Branch...** - deletes a local branch, after asking. If the branch has commits that aren't in any other branch, READYCode warns that they'll be lost and asks again.
- **Delete Remote Branch...** - deletes a branch from its remote, such as GitHub, after asking. This affects everyone who uses that remote.

### Merging

**Git > Merge Branch...** merges another branch into the current one. If the changes don't overlap, Git makes a merge commit and you're done.

If they conflict, the merge stops. The conflicting files are listed under **Merge Changes**, and the commit message box is filled in with Git's merge message. Open each file, edit it to resolve the conflict markers (`<<<<<<<`, `=======`, `>>>>>>>`), and stage it. Then commit to finish the merge. To give up instead, use **Git > Abort Merge**, which puts everything back as it was before the merge.

### Manage Branches

**Git > Manage Branches...** lists every local and remote branch, with buttons to **Switch To**, create a **New Branch...**, **Rename...**, **Merge into Current** and **Delete...** (or **Delete from Remote...** for a remote branch). Type in the box at the top to filter the list. Double-click a branch to switch to it.

## The Graph

The **Graph** section at the bottom of the Source Control panel shows the commit history as a graph, as VS Code does. Each row is a commit: its message and author, with a dot in a colored lane. Lines between the dots show where branches split off and merge back. Labels on the right show the branches and tags pointing at a commit: the current branch in blue, remote branches (such as `origin/main`) with a cloud, and tags with a tag icon. The checked-out commit has a hollow dot and its message is in bold. Hover over a commit to see its author, date and ID.

- **Click a commit** to list the files it changed beneath it; click it again to hide them. For a merge, those are the files the merge brought in. The keyboard works too: Right and Left arrows show and hide the files, and Enter toggles them.
- **Click a file** (or press Enter on it) to open a tab comparing the file before and after the commit. As elsewhere, `.prg` files compare as BASIC listings and `.ml` files as disassembly.
- **Right-click a commit** to **Copy Commit ID**, **Copy Commit Message**, or **Create Branch...** starting at that commit.
- **Load More Commits...** at the bottom reads older commits, 50 at a time.

The buttons on the Graph heading:

| Button | What it does |
| --- | --- |
| Branch (shows **Auto**) | Chooses which commits the graph shows: **Auto** (the current branch and its upstream), **All Branches**, or one branch you choose |
| Go to Current History Item | Scrolls to and selects the checked-out commit |
| Fetch, Pull, Push | The same as in the Git menu. See [Pushing, pulling and syncing](#pushing-pulling-and-syncing) |
| Refresh | Reads the graph again |

The graph updates by itself after you commit, switch branches, pull, push or fetch. Click the **Graph** heading to collapse or expand the section, and drag the bar above it to share the panel's height between the changes and the graph. READYCode remembers the branch choice, whether the section is collapsed, and its height for next time. A branch you chose is remembered for its own repository; other repositories show **Auto**.

## Cloning a repository

To get a copy of a repository from GitHub or another server, use **Git > Clone Repository...**, or the **Clone Repository** button in the Source Control panel when no repository is open.

Enter the repository's URL. On GitHub, it's under the green **Code** button. If you copied it first, it's filled in for you. Then choose the folder to clone into. The new folder's name follows the URL (for example, `READYCode` for `https://github.com/jbramwell/READYCode.git`), and you can change it. READYCode suggests the folder you cloned into last time. The first time, it suggests `source\repos` in your user folder if you have one, otherwise Documents.

The clone runs in the background, with the status bar's sync arrows spinning and a **Cancel** button. A private repository on GitHub may show the Git Credential Manager's sign-in window. When the clone is done, READYCode opens the new folder. If a folder is already open, it asks first. If the clone fails or you cancel it, nothing is left behind.

## Remotes

A remote is a server your repository pushes to and pulls from. It's usually `origin`, the repository you cloned from or published to. **Git > Manage Remotes...** (also in the **...** menu) lists the repository's remotes with their URLs:

- **Add...** adds a remote: enter a name and its URL (from the **Code** button on the repository's GitHub page). The first remote is named `origin` for you, and a repository URL on the clipboard fills itself in. READYCode fetches from the new remote straight away unless you clear **Fetch from the remote after adding it**.
- **Edit...** (or double-click) renames a remote or changes its URL - for example after the repository moves, or to switch between HTTPS and SSH. Branches tracking a renamed remote keep tracking it.
- **Fetch** fetches from the selected remote only.
- **Remove...** removes a remote after asking. Its remote branches disappear from READYCode and any branches tracking it stop tracking anything; nothing on the server is deleted.

## GitHub

For a repository on github.com, **Git > GitHub** opens GitHub's pages for it in your browser. READYCode works out the addresses from the repository's remote (the one your branch tracks, otherwise `origin`), so you don't need to sign in to anything. The commands are unavailable when the remote isn't on GitHub.

| Command | What it does |
| --- | --- |
| Open Repository on GitHub | Opens the repository, showing your current branch if it's been pushed |
| Open File on GitHub | Opens the active file on GitHub, with the selected lines (or the cursor's line) highlighted. If your branch hasn't been pushed yet, it shows the file on the default branch instead |
| Copy Permalink | Copies a permanent link to the active file and lines at the current commit, which keeps pointing at the same code after the file changes. The link works once the commit is pushed |
| View Pull Requests | Opens the repository's pull requests |
| Create Pull Request | Pushes your branch, then opens GitHub's page for creating a pull request from it. As with **Commit & Create Pull Request**, it stops if you're on the default branch |
| View Issues | Opens the repository's issues |

**Open on GitHub** and **Copy GitHub Permalink** are also on the right-click menu of an editor tab. Tokenized `.prg` files are stored as binary, so GitHub can't show them as text; links to them don't highlight lines.

## The Git menu

| Command | What it does |
| --- | --- |
| Clone Repository... | Copies a repository from a URL into a new folder and opens it. See [Cloning a repository](#cloning-a-repository) |
| Local Repositories | Reopens a repository from your [recently opened folders](file-management.md#open-recent), newest first, with the folder it opens shown beside it. The open repository is checked. **Open Local Repository...** opens any other folder |
| Commit or Stash... | Opens the Source Control panel, ready to type a commit message |
| Stash | Stash all, staged or unstaged changes; apply or pop the latest stash; drop all stashes. See [Stashing](#stashing) |
| Fetch, Pull, Push, Sync, Publish Branch... | See [Pushing, pulling and syncing](#pushing-pulling-and-syncing) |
| New Branch..., Switch Branch..., Merge Branch..., Abort Merge, Manage Branches... | See [Branches](#branches) |
| GitHub | Opens the repository, a file, pull requests or issues on GitHub, or copies a link to a file. See [GitHub](#github) |
| Refresh | Re-reads the repository status |
| Open in File Explorer | Opens the repository's top folder in Windows File Explorer |
| Open in Terminal | Opens Windows Terminal (or Command Prompt) in the repository's top folder |
| Initialize Repository | Creates a new repository in the open folder (shown only when the folder isn't in one) |
| Manage Remotes... | Lists, adds, edits, fetches from and removes remotes. See [Remotes](#remotes) |
| Settings... | Opens Preferences > Source Control |

READYCode doesn't switch or create branches, or list older stashes, yet. Use Git from a terminal for those. **Open in Terminal** opens one in the right folder. READYCode notices the changes Git makes and updates the panel.

## Changes in the editor

While you edit a file in a repository, a narrow strip between the line numbers and the text marks what has changed, as in VS Code:

- a **green bar** beside new lines
- a **blue bar** beside changed lines (including a line replaced by several)
- a **red triangle** between two lines where lines were removed

The markers update as you type, before you save. They compare your text with the version Git has staged, which is the last commit's version until you stage the file. Staging the file clears them. Tokenized `.prg` files are compared as BASIC, line by line. Files Git doesn't track yet show no markers.

Click a marker to open the file's diff, as clicking it in the Source Control panel does. The diff shows the saved file, so save first to include your latest edits.

To turn the markers off, clear **Show changed lines in the editor gutter** in [Preferences > Source Control](preferences.md#source-control--git).

## Explorer decorations

The Explorer colors changed files and shows their status letter, as the Source Control panel does. A folder containing changes shows a dot, colored by the most important change inside it (a conflict outranks a modification, which outranks a new file). You can turn this off in Preferences.

The Explorer doesn't show the `.git` folder, where Git keeps the repository's history and settings, because editing files in it can damage the repository. To show it, turn off **Hide .git folders in the Explorer** in Preferences.

## Keeping up to date

READYCode watches the repository and updates the panel when files change, whether you save in READYCode, edit in another program or run Git yourself. It also updates when you switch back to READYCode from another window.

## Folders that belong to another Windows account

Git won't open a repository in a folder that belongs to a different Windows account, for example a folder created by another user, copied from another computer, or on an external drive. This protects you from a repository someone else set up, because Git can run programs named in a repository's settings. In this case the panel explains the problem and offers **Trust Folder**. Clicking it adds the folder to the `safe.directory` list in your global Git configuration, which is what Git's own message suggests.

Trust the folder only if you know where its contents came from. If the folder is really yours, you can instead take ownership of it in its Windows **Properties > Security > Advanced**.

## Limitations

- READYCode works with the repository that contains the open folder. A repository nested inside it isn't shown separately.
- When a repository has more than 5,000 changes in one section, only the first 5,000 are listed. That many changes usually means a `.gitignore` is missing.
- SSH keys protected by a passphrase can't be unlocked from READYCode. Use an SSH agent such as the OpenSSH Authentication Agent service. If READYCode would need a passphrase, use **Cancel** in the status bar.

---

[Back to Documentation Home](README.md)
