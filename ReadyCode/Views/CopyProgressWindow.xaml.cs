// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using ReadyCode.Transfer;

namespace ReadyCode.Views;

/// <summary>
/// Shows how a copy is going, with a Cancel button, like the one in Windows. It doesn't block the
/// main window, and stays open until <see cref="FinishAsync"/> is called.
/// </summary>
public partial class CopyProgressWindow : Window
{
    #region Private Fields

    // Long enough to see what happened when a copy is almost instant.
    private static readonly TimeSpan _minimumTime = TimeSpan.FromMilliseconds(700);

    private readonly CancellationTokenSource _cancellation = new();
    private readonly DispatcherTimer _timer;
    private readonly Stopwatch _elapsed = Stopwatch.StartNew();
    private readonly Action<string> _statusChanged;
    private volatile CopyProgress? _latest;
    private bool _isFinished;

    #endregion

    #region Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="CopyProgressWindow"/> class.
    /// </summary>
    /// <param name="from">Where the files are coming from, such as "the C64 Ultimate".</param>
    /// <param name="to">Where they are going.</param>
    /// <param name="statusChanged">Receives a one-line version of the progress, for the status bar.</param>
    public CopyProgressWindow(string from, string to, Action<string> statusChanged)
    {
        InitializeComponent();
        _statusChanged = statusChanged;
        RouteText.Text = $"Copying from {from} to {to}";
        _timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(100) };
        _timer.Tick += (_, _) => ShowLatest();
        _timer.Start();
        _statusChanged("Getting ready to copy...");
    }

    #endregion

    #region Public Properties

    /// <summary>Gets the token that is cancelled when the user chooses Cancel.</summary>
    public CancellationToken Token => _cancellation.Token;

    #endregion

    #region Public Methods

    /// <summary>Records how far the copy has got. Can be called from any thread, as often as needed.</summary>
    /// <param name="progress">The progress.</param>
    public void Report(CopyProgress progress) => _latest = progress;

    /// <summary>Shows the final state, then closes the window.</summary>
    public async Task FinishAsync()
    {
        ShowLatest();
        _isFinished = true;
        _timer.Stop();
        CancelButton.IsEnabled = false;
        var remaining = _minimumTime - _elapsed.Elapsed;
        if (remaining > TimeSpan.Zero && !Token.IsCancellationRequested) await Task.Delay(remaining);
        Close();
    }

    #endregion

    #region Protected Methods

    /// <summary>Treats closing the window during a copy as Cancel, and waits for the copy to stop.</summary>
    /// <param name="e">The event data.</param>
    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_isFinished)
        {
            e.Cancel = true;
            CancelCopy();
        }
        base.OnClosing(e);
    }

    /// <summary>Stops the copy if the main window closed while it was running.</summary>
    /// <param name="e">The event data.</param>
    protected override void OnClosed(EventArgs e)
    {
        _timer.Stop();
        if (!_isFinished) _cancellation.Cancel();
        base.OnClosed(e);
    }

    #endregion

    #region Private Methods

    private void Cancel_Click(object sender, RoutedEventArgs e) => CancelCopy();

    private void CancelCopy()
    {
        CancelButton.IsEnabled = false;
        PercentText.Text = "Cancelling…";
        _statusChanged("Cancelling the copy...");
        _cancellation.Cancel();
    }

    private void ShowLatest()
    {
        if (_latest is not { CurrentName: { } name } progress || Token.IsCancellationRequested) return;

        int percent = (int)progress.Percent;
        int number = Math.Min(progress.FilesDone + 1, progress.FilesTotal);
        Bar.IsIndeterminate = false;
        Bar.Value = progress.Percent;
        PercentText.Text = $"{percent}% complete";
        NameText.Text = $"Name: {name}";
        ItemsText.Text = $"File {number:N0} of {progress.FilesTotal:N0}  ({FormatSize(progress.BytesDone)} of {FormatSize(progress.BytesTotal)})";
        Title = $"{percent}% complete";
        _statusChanged($"Copying \"{name}\" ({number:N0} of {progress.FilesTotal:N0}, {percent}%)...");
    }

    private static string FormatSize(long bytes) => bytes switch
    {
        < 1024 => $"{bytes:N0} bytes",
        < 1024 * 1024 => $"{bytes / 1024.0:N1} KB",
        < 1024L * 1024 * 1024 => $"{bytes / (1024.0 * 1024):N1} MB",
        _ => $"{bytes / (1024.0 * 1024 * 1024):N2} GB",
    };

    #endregion
}
