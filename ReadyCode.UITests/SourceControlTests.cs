// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Diagnostics;
using System.IO;
using System.Windows.Automation;
using Xunit;

namespace ReadyCode.UITests;

/// <summary>
/// Smoke tests for the Source Control panel: it opens with Ctrl+Shift+G, the status bar shows the
/// branch and notices outside changes, Ctrl+Enter commits, a folder without a repository offers
/// Initialize Repository, and a missing git.exe is explained rather than logged as an error. Each
/// test needs git.exe on PATH, and is skipped (by failing fast with a clear message) without it.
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

        app.Get("SourceControlPanel");
        app.Get("GitCommitMessageBox");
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
    public void FolderWithoutRepository_InitializeRepository_CreatesIt()
    {
        using var folder = TestRepository.CreateFolderOnly();
        using var app = Launch(folder.Path);
        app.SendKeys("^+g");

        Invoke(app.Get("GitInitButton"));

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

    private static void Invoke(AutomationElement element) =>
        ((InvokePattern)element.GetCurrentPattern(InvokePattern.Pattern)).Invoke();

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
            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ReadyCodeUITests_Git_" + Guid.NewGuid());
            Directory.CreateDirectory(path);
            File.WriteAllText(System.IO.Path.Combine(path, "HELLO.BAS"), "10 PRINT \"HELLO\"\n");
            return new TestRepository(path);
        }

        public static TestRepository Create(bool withCommit)
        {
            var repo = CreateFolderOnly();
            repo.Git("init", "--quiet", "--initial-branch=main");
            repo.Git("config", "user.name", "UI Test");
            repo.Git("config", "user.email", "uitest@example.invalid");
            repo.Git("config", "commit.gpgsign", "false");
            if (withCommit)
            {
                repo.Git("add", "--all");
                repo.Git("commit", "--quiet", "-m", "Initial commit");
            }
            return repo;
        }

        public string Git(params string[] args)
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
            string output = process.StandardOutput.ReadToEnd();
            string error = process.StandardError.ReadToEnd();
            process.WaitForExit();
            if (process.ExitCode != 0)
                throw new InvalidOperationException($"git {string.Join(' ', args)} failed: {error}");
            return output;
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
