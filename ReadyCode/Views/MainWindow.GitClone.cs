// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Input;
using ReadyCode.Git;
using ReadyCode.Logging;
using ReadyCode.ViewModels;

namespace ReadyCode.Views;

// Git › Clone Repository: copies a repository from a URL into a new folder, then opens it.
public partial class MainWindow
{
    #region Clone Commands

    /// <summary>Gets the command that clones a repository and opens it.</summary>
    public ICommand GitCloneCommand { get; private set; } = null!;

    #endregion

    #region Clone

    private void InitializeCloneCommand()
    {
        // Needs Git, but not an open repository - or any folder at all.
        GitCloneCommand = new RelayCommand(async _ => await CloneRepositoryAsync(), _ => _gitRunner != null && !ViewModel.IsGitBusy);
    }

    private async Task CloneRepositoryAsync()
    {
        if (_gitRunner is not { } runner || ViewModel.IsGitBusy) return;

        string clipboard = string.Empty;
        try { clipboard = Clipboard.ContainsText() ? Clipboard.GetText() : string.Empty; }
        catch (System.Runtime.InteropServices.ExternalException) { }   // another program has the clipboard open

        var dialog = new GitCloneDialog(GitCloneDialog.LooksLikeRepositoryUrl(clipboard) ? clipboard.Trim() : string.Empty,
            DefaultCloneParentFolder()) { Owner = this };
        if (dialog.ShowDialog() != true) return;

        string url = dialog.Url;
        string target = dialog.TargetFolder;
        ViewModel.Settings.GitCloneParentFolder = dialog.ParentFolder;
        ViewModel.Settings.Save();

        bool existedBefore = Directory.Exists(target);
        bool cloned = false;
        using var cts = new CancellationTokenSource();
        _gitOperationCts = cts;
        ViewModel.CanCancelGitOperation = true;
        ViewModel.IsGitBusy = true;
        try
        {
            await StopAutoFetchAsync();
            ViewModel.SetStatus($"Cloning {url}...");
            await Task.Run(() => GitRepository.CloneAsync(runner, url, target, cts.Token));
            cloned = true;
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            ViewModel.SetStatus("Clone cancelled.", StatusType.Warning);
        }
        catch (GitCommandException ex)
        {
            ViewModel.SetStatus("Clone didn't complete.", StatusType.Warning);
            MessageBox.Show(this, ex.Message, "Git - Clone Repository", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or Win32Exception or UnauthorizedAccessException or InvalidOperationException)
        {
            ViewModel.SetStatus("Clone didn't complete.", StatusType.Warning);
            ErrorLog.Write(ex, "Source Control: Clone Repository");
            MessageBox.Show(this, $"Couldn't clone the repository: {ex.Message}", "Git",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _gitOperationCts = null;
            ViewModel.CanCancelGitOperation = false;
            ViewModel.IsGitBusy = false;
        }

        if (!cloned)
        {
            RemovePartialClone(target, existedBefore);
            return;
        }

        ViewModel.SetStatus($"Cloned into {target}.");
        if (ViewModel.Project.IsOpen
            && MessageBox.Show(this, $"Cloned into \"{target}\".\n\nOpen it now? The folder that's open now will be closed.",
                "Clone Repository", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes) != MessageBoxResult.Yes)
            return;

        OpenFolderPath(target);
    }

    // Where the Clone dialog suggests putting a clone: where the last one went, else the folder
    // Visual Studio uses (source\repos), else Documents.
    private string DefaultCloneParentFolder()
    {
        string last = ViewModel.Settings.GitCloneParentFolder;
        if (!string.IsNullOrWhiteSpace(last) && Directory.Exists(last)) return last;

        string repos = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "source", "repos");
        return Directory.Exists(repos) ? repos : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    }

    // A failed or cancelled clone can leave a half-written folder behind (Git tidies up after
    // itself when it fails, but not when it's stopped). Remove what this clone made, nothing more.
    private static void RemovePartialClone(string target, bool existedBefore)
    {
        try
        {
            if (!Directory.Exists(target)) return;
            foreach (string file in Directory.EnumerateFiles(target, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, FileAttributes.Normal);   // Git makes its object files read-only

            if (existedBefore)
            {
                foreach (string dir in Directory.EnumerateDirectories(target)) Directory.Delete(dir, recursive: true);
                foreach (string file in Directory.EnumerateFiles(target)) File.Delete(file);
            }
            else
            {
                Directory.Delete(target, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ErrorLog.Write(ex, "Source Control: removing a partial clone");
        }
    }

    #endregion
}
