// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.IO;

namespace ReadyCode.Git;

/// <summary>
/// Decides when the Source Control view needs refreshing. It watches the work tree and the parts
/// of the .git folder that change when a commit, checkout or stage happens, and folds a burst of
/// changes (a commit touches dozens of files) into a single <see cref="RefreshRequested"/> event
/// once things go quiet.
/// </summary>
public sealed class GitStatusMonitor : IDisposable
{
    #region Private Fields

    private readonly TimeSpan _debounce;
    private readonly ITimer _timer;
    private readonly List<FileSystemWatcher> _watchers = [];
    private string? _gitDirectory;
    private bool _disposed;

    #endregion

    #region Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="GitStatusMonitor"/> class.
    /// </summary>
    /// <param name="debounce">How long things must be quiet before <see cref="RefreshRequested"/> is raised.</param>
    /// <param name="timeProvider">The clock to use, or null for the system clock. Tests pass their own.</param>
    public GitStatusMonitor(TimeSpan debounce, TimeProvider? timeProvider = null)
    {
        _debounce = debounce;
        _timer    = (timeProvider ?? TimeProvider.System).CreateTimer(
            _ => RefreshRequested?.Invoke(this, EventArgs.Empty), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    #endregion

    #region Public Events

    /// <summary>
    /// Raised once after a burst of changes settles. Raised on a thread-pool thread.
    /// </summary>
    public event EventHandler? RefreshRequested;

    #endregion

    #region Public Methods

    /// <summary>
    /// Starts watching a repository, replacing whatever was watched before. Pass nulls to stop
    /// watching.
    /// </summary>
    /// <param name="workTreeRoot">The repository's top-level folder.</param>
    /// <param name="gitDirectory">The repository's .git folder, which may live outside the work tree.</param>
    public void Watch(string? workTreeRoot, string? gitDirectory)
    {
        StopWatching();
        _gitDirectory = gitDirectory;
        if (_disposed || workTreeRoot == null || !Directory.Exists(workTreeRoot)) return;

        AddWatcher(workTreeRoot);
        if (gitDirectory != null && Directory.Exists(gitDirectory) && !IsUnder(gitDirectory, workTreeRoot))
            AddWatcher(gitDirectory);
    }

    /// <summary>
    /// Asks for a refresh: <see cref="RefreshRequested"/> is raised once no further triggers have
    /// arrived for the debounce period.
    /// </summary>
    public void Trigger()
    {
        if (_disposed) return;
        _timer.Change(_debounce, Timeout.InfiniteTimeSpan);
    }

    /// <summary>
    /// Gets whether a change to <paramref name="fullPath"/> can affect <c>git status</c>. Changes
    /// inside .git only count for the files Git updates when the branch, staged files or commits
    /// change - not object storage, logs, or lock files that come and go during every command.
    /// </summary>
    /// <param name="fullPath">The full path of the file that changed.</param>
    /// <param name="gitDirectory">The repository's .git folder.</param>
    public static bool IsRelevantChange(string fullPath, string? gitDirectory)
    {
        if (string.IsNullOrEmpty(fullPath)) return false;
        if (fullPath.EndsWith(".lock", StringComparison.OrdinalIgnoreCase)) return false;
        if (gitDirectory == null || !IsUnder(fullPath, gitDirectory)) return true;

        string relative = Path.GetRelativePath(gitDirectory, fullPath).Replace('\\', '/');
        return relative is "HEAD" or "index" or "packed-refs" or "MERGE_HEAD" or "ORIG_HEAD"
            || relative.StartsWith("refs/", StringComparison.Ordinal)
            || relative == "refs";
    }

    /// <summary>
    /// Stops watching and releases the timer.
    /// </summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopWatching();
        _timer.Dispose();
    }

    #endregion

    #region Private Methods

    private void AddWatcher(string folder)
    {
        try
        {
            var watcher = new FileSystemWatcher(folder)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
                // A busy repository can produce thousands of events at once; a lost event still
                // leaves Error to trigger a refresh.
                InternalBufferSize = 64 * 1024,
            };
            watcher.Changed += OnChanged;
            watcher.Created += OnChanged;
            watcher.Deleted += OnChanged;
            watcher.Renamed += OnRenamed;
            watcher.Error   += (_, _) => Trigger();
            watcher.EnableRaisingEvents = true;
            _watchers.Add(watcher);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            // Can't watch (e.g. a network share that doesn't support it): the view still refreshes
            // on window activation, saves and Git commands.
        }
    }

    private void StopWatching()
    {
        foreach (var watcher in _watchers)
        {
            watcher.EnableRaisingEvents = false;
            watcher.Dispose();
        }
        _watchers.Clear();
    }

    private void OnChanged(object sender, FileSystemEventArgs e)
    {
        if (IsRelevantChange(e.FullPath, _gitDirectory)) Trigger();
    }

    private void OnRenamed(object sender, RenamedEventArgs e)
    {
        if (IsRelevantChange(e.FullPath, _gitDirectory) || IsRelevantChange(e.OldFullPath, _gitDirectory)) Trigger();
    }

    private static bool IsUnder(string path, string folder)
    {
        string full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar);
        string root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar);
        return full.Equals(root, StringComparison.OrdinalIgnoreCase)
            || full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    #endregion
}
