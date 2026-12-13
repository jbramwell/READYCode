// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.ComponentModel;
using System.IO;
using System.Windows.Threading;
using ReadyCode.Git;
using ReadyCode.Logging;
using ReadyCode.ViewModels;

namespace ReadyCode.Views;

// Auto fetch (Preferences › Source Control): fetches from the remote every few minutes so the
// status bar's ↓ count shows commits waiting to be pulled, as VS Code's git.autofetch does.
//
// It runs only while READYCode is the active window - a fetch that falls due in the background
// waits until the user comes back - and never shows a sign-in window. It doesn't mark the panel
// busy, but steps aside for any command the user starts.
public partial class MainWindow
{
    // The first fetch after a repository opens: soon, but after the first status refresh.
    private static readonly TimeSpan AutoFetchInitialDelay = TimeSpan.FromSeconds(5);

    private DispatcherTimer? _autoFetchTimer;
    private CancellationTokenSource? _autoFetchCts;
    private Task? _autoFetchTask;

    // A fetch fell due while the window was inactive or a command was running.
    private bool _autoFetchDue;

    // A failure has been reported for this repository; later ones stay quiet until one succeeds.
    private bool _autoFetchFailureReported;

    private void InitializeAutoFetch()
    {
        _autoFetchTimer = new DispatcherTimer(DispatcherPriority.Background);
        _autoFetchTimer.Tick += (_, _) =>
        {
            _autoFetchTimer.Interval = AutoFetchPeriod;
            _autoFetchDue = true;
            TryStartAutoFetch();
        };
        Activated += (_, _) => TryStartAutoFetch();
        Closed += (_, _) => { _autoFetchTimer.Stop(); _autoFetchCts?.Cancel(); };
    }

    private TimeSpan AutoFetchPeriod =>
        TimeSpan.FromSeconds(Math.Max(30, ViewModel.Settings.GitAutoFetchPeriodSeconds));

    private bool IsAutoFetchOn => ViewModel.Settings.GitAutoFetch is "Default" or "All";

    // Called when the repository changes (opened, closed, or settings reloaded): stops any fetch
    // for the old one and starts the clock for the new one.
    private void RestartAutoFetch()
    {
        if (_autoFetchTimer == null) return;

        _autoFetchTimer.Stop();
        _autoFetchCts?.Cancel();
        _autoFetchDue = false;
        _autoFetchFailureReported = false;

        if (_gitRepository == null || !IsAutoFetchOn) return;
        _autoFetchTimer.Interval = AutoFetchInitialDelay;
        _autoFetchTimer.Start();
    }

    // A fetch, pull, push or sync the user ran has just brought the remote branches up to date,
    // so the next automatic one can wait a full period.
    private void ResetAutoFetchClock()
    {
        if (_autoFetchTimer == null || !_autoFetchTimer.IsEnabled) return;
        _autoFetchDue = false;
        _autoFetchTimer.Stop();
        _autoFetchTimer.Interval = AutoFetchPeriod;
        _autoFetchTimer.Start();
    }

    private void TryStartAutoFetch()
    {
        if (!_autoFetchDue || _autoFetchTask != null) return;
        if (_gitRepository == null || !IsAutoFetchOn) { _autoFetchDue = false; return; }
        if (!IsActive || ViewModel.IsGitBusy) return;   // still due; tried again on Activated or the next tick

        _autoFetchDue = false;
        _autoFetchTask = AutoFetchAsync(_gitRepository);
    }

    private async Task AutoFetchAsync(GitRepository repository)
    {
        int generation = _gitRepositoryGeneration;
        bool allRemotes = ViewModel.Settings.GitAutoFetch == "All";
        string? head = _gitBranchHead;

        using var cts = new CancellationTokenSource();
        _autoFetchCts = cts;
        ViewModel.IsGitFetchingInBackground = true;
        try
        {
            bool fetched = await Task.Run(() => repository.FetchInBackgroundAsync(allRemotes, head, cts.Token));
            if (generation != _gitRepositoryGeneration) return;
            if (fetched)
            {
                _autoFetchFailureReported = false;
                RequestGitRefresh();
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            // A command the user started, a closed folder, or a settings change - not a failure.
        }
        catch (Exception ex) when (ex is GitCommandException or TimeoutException or IOException or Win32Exception or InvalidOperationException)
        {
            if (generation != _gitRepositoryGeneration || _autoFetchFailureReported) return;
            _autoFetchFailureReported = true;
            if (ex is not GitCommandException) ErrorLog.Write(ex, "Source Control: auto fetch");
            ViewModel.SetStatus($"Auto fetch couldn't update from the remote: {FirstLine(ex.Message)} Use Git › Fetch to try it yourself.",
                StatusType.Warning);
        }
        finally
        {
            if (_autoFetchCts == cts) _autoFetchCts = null;
            ViewModel.IsGitFetchingInBackground = false;
            _autoFetchTask = null;
        }
    }

    // Before a command the user started: a background fetch would compete with it for Git's
    // locks, so it's stopped and waited for. The command fetches anyway if it needs to.
    private async Task StopAutoFetchAsync()
    {
        if (_autoFetchTask is not { } task) return;
        _autoFetchCts?.Cancel();
        await task;
    }
}
