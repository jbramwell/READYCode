// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Diagnostics;
using System.IO;
using System.Windows.Automation;
using Xunit;

namespace ReadyCode.UITests;

/// <summary>
/// Smoke tests for the Source Control panel: it opens with Ctrl+Shift+G, the status bar shows the
/// branch and notices outside changes, a row's Stage button stages the file, Discard asks first and
/// reloads an open tab, Ctrl+Enter commits, the Graph lists commits, Publish Branch pushes to the
/// only remote, a folder without a repository offers Initialize Repository, and a missing git.exe
/// is explained rather than logged as an error. Each test needs git.exe on PATH, and fails fast
/// with a clear message without it.
/// </summary>
public class SourceControlTests
{
    #region Public Methods

    [UIFact]
    public void CtrlShiftG_OpensPanel_AndStatusBarShowsBranch()
    {
        using var repo = TestRepository.Create(withCommit: true);
        using var app = Launch(repo.Path);

        app.SendKeys("^+g");

        // The panel itself is a Grid, which UI Automation doesn't expose, so check what
        // opening it does: the commit box appears and takes the keyboard focus.
        var messageBox = app.Get("GitCommitMessageBox");
        AppSession.WaitUntil(() => messageBox.Current.HasKeyboardFocus, TimeSpan.FromSeconds(5),
            "the commit message box to have the keyboard focus");
        app.WaitForText("GitBranchText", t => t == "main", "the branch name in the status bar");
        Assert.Null(app.ErrorLogText);
    }

    [UIFact]
    public void FileChangedOutsideApp_MarksBranchDirty()
    {
        using var repo = TestRepository.Create(withCommit: true);
        using var app = Launch(repo.Path);
        app.WaitForText("GitBranchText", t => t == "main", "the branch name in the status bar");

        File.AppendAllText(Path.Combine(repo.Path, "HELLO.BAS"), "20 GOTO 10\n");

        app.WaitForText("GitBranchText", t => t == "main*", "the status bar to show uncommitted changes");
        Assert.Null(app.ErrorLogText);
    }

    [UIFact]
    public void CtrlEnter_CommitsStagedChanges()
    {
        using var repo = TestRepository.Create(withCommit: true);
        File.WriteAllText(Path.Combine(repo.Path, "NEW.BAS"), "10 PRINT \"NEW\"\n");
        repo.Git("add", "NEW.BAS");
        using var app = Launch(repo.Path);
        app.SendKeys("^+g");
        app.WaitForText("GitBranchText", t => t == "main*", "the staged file to be noticed");

        app.SetText("GitCommitMessageBox", "Add NEW.BAS from the UI test");
        app.Get("GitCommitMessageBox").SetFocus();
        app.SendKeys("^{ENTER}");

        app.WaitForText("GitBranchText", t => t == "main", "the commit to leave the work tree clean");
        Assert.Equal("Add NEW.BAS from the UI test", repo.Git("log", "-1", "--format=%s").Trim());
        Assert.Equal("", app.GetValue("GitCommitMessageBox"));
        Assert.Null(app.ErrorLogText);
    }

    [UIFact]
    public void RowStageButton_MovesFileToStagedChanges()
    {
        using var repo = TestRepository.Create(withCommit: true);
        File.AppendAllText(Path.Combine(repo.Path, "HELLO.BAS"), "20 GOTO 10\n");
        using var app = Launch(repo.Path);
        app.SendKeys("^+g");

        ClickRowButton(WaitForChangeRow(app, "Changes", "HELLO.BAS"), "rowStage");

        WaitForChangeRow(app, "Staged Changes", "HELLO.BAS");
        Assert.Null(FindChangeRow(app, "Changes", "HELLO.BAS"));
        Assert.Equal("HELLO.BAS", repo.Git("diff", "--cached", "--name-only").Trim());
        Assert.Null(app.ErrorLogText);
    }

    [UIFact]
    public void Discard_AnsweredNo_LeavesFileChanged()
    {
        using var repo = TestRepository.Create(withCommit: true);
        string file = Path.Combine(repo.Path, "HELLO.BAS");
        File.AppendAllText(file, "20 GOTO 10\n");
        string changed = File.ReadAllText(file);
        using var app = Launch(repo.Path);
        app.SendKeys("^+g");

        ClickRowButton(WaitForChangeRow(app, "Changes", "HELLO.BAS"), "rowDiscard");
        app.AnswerDialog(app.WaitForDialog("Discard Changes"), "No");

        Assert.Equal(changed, File.ReadAllText(file));
        Assert.NotNull(FindChangeRow(app, "Changes", "HELLO.BAS"));
        Assert.Null(app.ErrorLogText);
    }

    [UIFact]
    public void Discard_AnsweredYes_RevertsFileAndReloadsItsOpenTab()
    {
        using var repo = TestRepository.Create(withCommit: true);
        string file = Path.Combine(repo.Path, "HELLO.BAS");
        string original = File.ReadAllText(file);
        File.AppendAllText(file, "20 GOTO 10\n");
        using var app = Launch(repo.Path);
        app.SendKeys("^+g");

        // Open the changed file from its row, so a tab shows the edit.
        ClickRowButton(WaitForChangeRow(app, "Changes", "HELLO.BAS"), "Open File");
        AppSession.WaitUntil(() => app.GetValue("Editor").Contains("GOTO", StringComparison.OrdinalIgnoreCase),
            TimeSpan.FromSeconds(10), "the changed file to open in the editor");

        ClickRowButton(WaitForChangeRow(app, "Changes", "HELLO.BAS"), "rowDiscard");
        app.AnswerDialog(app.WaitForDialog("Discard Changes"), "Yes");

        AppSession.WaitUntil(() => File.ReadAllText(file) == original, TimeSpan.FromSeconds(15), "the file to be reverted");
        AppSession.WaitUntil(() => !app.GetValue("Editor").Contains("GOTO", StringComparison.OrdinalIgnoreCase),
            TimeSpan.FromSeconds(10), "the open tab to reload the reverted file");
        app.WaitForText("GitBranchText", t => t == "main", "the work tree to be clean");
        Assert.Null(app.ErrorLogText);
    }

    [UIFact]
    public void Graph_ListsCommitsNewestFirst()
    {
        using var repo = TestRepository.Create(withCommit: true);
        File.WriteAllText(Path.Combine(repo.Path, "NEW.BAS"), "10 PRINT \"NEW\"\n");
        repo.Git("add", "NEW.BAS");
        repo.Git("commit", "--quiet", "-m", "Second commit");
        using var app = Launch(repo.Path);
        app.SendKeys("^+g");

        var list = app.Get("GitGraphList");
        string[] subjects = [];
        AppSession.WaitUntil(() => (subjects = GraphSubjects(list)).Length == 2, TimeSpan.FromSeconds(15),
            "the Graph to list both commits");

        // Each row reads "<subject>  <author>".
        Assert.StartsWith("Second commit", subjects[0]);
        Assert.StartsWith("Initial commit", subjects[1]);
        Assert.Null(app.ErrorLogText);
    }

    [UIFact]
    public void PublishBranch_PushesToOnlyRemote_AndTracksIt()
    {
        using var remote = TestRepository.CreateBare();
        using var repo = TestRepository.Create(withCommit: true);
        repo.Git("remote", "add", "origin", remote.Path);
        using var app = Launch(repo.Path);
        app.SendKeys("^+g");

        app.WaitForText("GitSyncButtonText", t => t == "Publish Branch", "the Publish Branch button");
        AppSession.Invoke(app.Get("GitSyncButton"));

        AppSession.WaitUntil(() => repo.TryGit("rev-parse", "--abbrev-ref", "--symbolic-full-name", "@{upstream}")?.Trim() == "origin/main",
            TimeSpan.FromSeconds(30), "main to track origin/main");
        Assert.Equal(repo.Git("rev-parse", "HEAD").Trim(), remote.Git("rev-parse", "main").Trim());
        AppSession.WaitUntil(() => app.Find("GitSyncButton") == null, TimeSpan.FromSeconds(15),
            "the Publish Branch button to go away once the branch is up to date");
        AppSession.WaitUntil(() => app.Get("GitStatusSyncButton").Current.Name == "Synchronize Changes",
            TimeSpan.FromSeconds(15), "the status bar button to offer Sync instead of Publish");
        Assert.Null(app.ErrorLogText);
    }

    [UIFact]
    public void FolderWithoutRepository_InitializeRepository_CreatesIt()
    {
        using var folder = TestRepository.CreateFolderOnly();
        using var app = Launch(folder.Path);
        app.SendKeys("^+g");

        AppSession.Invoke(app.Get("GitInitButton"));

        AppSession.WaitUntil(() => Directory.Exists(Path.Combine(folder.Path, ".git")),
            TimeSpan.FromSeconds(15), "the .git folder to be created");
        app.Get("GitCommitMessageBox");
        Assert.Null(app.ErrorLogText);
    }

    [UIFact]
    public void GitNotFound_ExplainsAndDisablesCommit()
    {
        using var repo = TestRepository.Create(withCommit: true);
        string missing = Path.Combine(repo.Path, "no-such-git.exe");
        using var app = AppSession.Launch(new Dictionary<string, object?>
        {
            ["LastFolderPath"]    = repo.Path,
            ["GitExecutablePath"] = missing,
        });
        app.SendKeys("^+g");

        string message = app.WaitForText("GitPanelMessageText", t => t.Length > 0, "the Git-not-found message");
        Assert.Contains("Git wasn't found", message);
        app.Get("GitOpenSettingsButton");
        Assert.Null(app.Find("GitBranchText")); // collapsed (no repository) controls are absent from UI Automation
        Assert.Null(app.ErrorLogText);
    }

    #endregion

    #region Private Methods

    private static AppSession Launch(string folder) =>
        AppSession.Launch(new Dictionary<string, object?> { ["LastFolderPath"] = folder });

    // The row for a file in one of the panel's sections ("Staged Changes", "Changes", ...), or
    // null. Rows have no useful automation name of their own, so this finds the file name's text
    // and walks up to its tree item, then up again to the section's.
    private static AutomationElement? FindChangeRow(AppSession app, string section, string fileName)
    {
        var walker = TreeWalker.RawViewWalker;
        foreach (AutomationElement text in InRawView(() => app.Get("GitChangesTree").FindAll(TreeScope.Descendants, new AndCondition(
                     new PropertyCondition(AutomationElement.AutomationIdProperty, "fileName"),
                     new PropertyCondition(AutomationElement.NameProperty, fileName)))))
        {
            var row = AncestorTreeItem(walker, text);
            var group = row == null ? null : AncestorTreeItem(walker, row);
            if (group != null && InRawView(() => group.FindFirst(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.NameProperty, section))) != null)
                return row;
        }
        return null;
    }

    private static AutomationElement WaitForChangeRow(AppSession app, string section, string fileName)
    {
        AutomationElement? row = null;
        AppSession.WaitUntil(() => (row = FindChangeRow(app, section, fileName)) != null, TimeSpan.FromSeconds(15),
            $"{fileName} to be listed under {section}");
        return row!;
    }

    // A row's action buttons only show while it's selected or pointed at, so select it first.
    // The button is found by its x:Name, or by its automation name when it has none ("Open File").
    private static void ClickRowButton(AutomationElement row, string button)
    {
        ((SelectionItemPattern)row.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
        var condition = new OrCondition(
            new PropertyCondition(AutomationElement.AutomationIdProperty, button),
            new PropertyCondition(AutomationElement.NameProperty, button));
        AutomationElement? element = null;
        AppSession.WaitUntil(() => (element = InRawView(() => row.FindFirst(TreeScope.Descendants, condition))) != null,
            TimeSpan.FromSeconds(5), $"the row's {button} button to show");
        AppSession.Invoke(element!);
    }

    private static string[] GraphSubjects(AutomationElement list) =>
        InRawView(() => list.FindAll(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.AutomationIdProperty, "graphSubject")))
            .Cast<AutomationElement>()
            .Select(e => e.Current.Name)
            .ToArray();

    private static AutomationElement? AncestorTreeItem(TreeWalker walker, AutomationElement element)
    {
        for (var parent = walker.GetParent(element); parent != null; parent = walker.GetParent(parent))
            if (parent.Current.ControlType == ControlType.TreeItem) return parent;
        return null;
    }

    // Searches the raw view: text inside item templates isn't always in the default control view.
    private static T InRawView<T>(Func<T> search)
    {
        var request = new CacheRequest { TreeFilter = Automation.RawViewCondition };
        using (request.Activate())
            return search();
    }

    #endregion

    #region Private Classes

    // A throwaway folder, optionally a Git repository on branch "main" with its own identity
    // (so commits never depend on the machine's global Git config).
    private sealed class TestRepository : IDisposable
    {
        private TestRepository(string path) => Path = path;

        public string Path { get; }

        public static TestRepository CreateFolderOnly()
        {
            var folder = CreateEmpty();
            File.WriteAllText(System.IO.Path.Combine(folder.Path, "HELLO.BAS"), "10 PRINT \"HELLO\"\n");
            return folder;
        }

        // An empty bare repository, to stand in for a server to push to.
        public static TestRepository CreateBare()
        {
            var repo = CreateEmpty();
            repo.Git("init", "--quiet", "--bare", "--initial-branch=main");
            return repo;
        }

        public static TestRepository Create(bool withCommit)
        {
            var repo = CreateFolderOnly();
            repo.Git("init", "--quiet", "--initial-branch=main");
            repo.Git("config", "user.name", "UI Test");
            repo.Git("config", "user.email", "uitest@example.invalid");
            repo.Git("config", "commit.gpgsign", "false");
            // Git for Windows turns autocrlf on system-wide, which would make files Git writes
            // back (by Discard, for one) differ from what the test wrote.
            repo.Git("config", "core.autocrlf", "false");
            if (withCommit)
            {
                repo.Git("add", "--all");
                repo.Git("commit", "--quiet", "-m", "Initial commit");
            }
            return repo;
        }

        public string Git(params string[] args) =>
            TryGit(args, out string output, out string error)
                ? output
                : throw new InvalidOperationException($"git {string.Join(' ', args)} failed: {error}");

        // The command's output, or null if it failed.
        public string? TryGit(params string[] args) => TryGit(args, out string output, out _) ? output : null;

        private static TestRepository CreateEmpty()
        {
            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ReadyCodeUITests_Git_" + Guid.NewGuid());
            Directory.CreateDirectory(path);
            return new TestRepository(path);
        }

        private bool TryGit(string[] args, out string output, out string error)
        {
            var info = new ProcessStartInfo("git")
            {
                WorkingDirectory = Path,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            foreach (string arg in args) info.ArgumentList.Add(arg);
            using var process = Process.Start(info) ?? throw new InvalidOperationException("git.exe couldn't be started - is Git for Windows installed?");
            var errorRead = process.StandardError.ReadToEndAsync();
            output = process.StandardOutput.ReadToEnd();
            error = errorRead.Result;
            process.WaitForExit();
            return process.ExitCode == 0;
        }

        public void Dispose()
        {
            try
            {
                foreach (string file in Directory.EnumerateFiles(Path, "*", SearchOption.AllDirectories))
                    File.SetAttributes(file, FileAttributes.Normal);
                Directory.Delete(Path, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    #endregion
}
