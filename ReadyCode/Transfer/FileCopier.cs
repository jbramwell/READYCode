// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.IO;

namespace ReadyCode.Transfer;

/// <summary>
/// Copies files and folders between two locations, such as this PC and the C64 Ultimate, with
/// progress, cancelling, and a question for each file that already exists. It has no user
/// interface of its own and can run on any thread.
/// </summary>
/// <param name="source">Where the files are.</param>
/// <param name="destination">Where they are going.</param>
/// <param name="report">Called as the copy progresses, on the copying thread.</param>
/// <param name="resolveConflict">Asks what to do about a file that already exists.</param>
public sealed class FileCopier(
    ICopyLocation source,
    ICopyLocation destination,
    Action<CopyProgress> report,
    Func<CopyConflict, Task<ConflictAnswer>> resolveConflict)
{
    #region Private Fields

    // One file or folder to create, with the folder it goes in.
    private sealed record PlannedItem(CopyEntry Entry, string TargetFolder, string TargetName);

    // Reports straight away on the calling thread, unlike Progress<T>, which queues.
    private sealed class DirectProgress(Action<long> action) : IProgress<long>
    {
        public void Report(long value) => action(value);
    }

    private readonly List<CopyFailure> _failures = [];
    private readonly Dictionary<string, Dictionary<string, CopyEntry>> _existing = new(StringComparer.OrdinalIgnoreCase);
    private ConflictChoice? _choiceForAll;
    private int _filesCopied;
    private int _filesSkipped;

    #endregion

    #region Public Methods

    /// <summary>
    /// Copies the given items, with everything inside any folders, into a folder. A folder that
    /// already exists is merged into. Copying something into the folder it's already in makes a
    /// second copy with a new name. One file failing doesn't stop the rest.
    /// </summary>
    /// <param name="items">What to copy.</param>
    /// <param name="targetFolder">The existing folder to copy into.</param>
    /// <param name="cancellationToken">Stops the copy.</param>
    public async Task<CopyResult> CopyAsync(IReadOnlyList<CopyEntry> items, string targetFolder, CancellationToken cancellationToken)
    {
        try
        {
            report(new CopyProgress(null, 0, 0, 0, 0));
            var plan = new List<PlannedItem>();
            foreach (var item in items)
                await PlanAsync(item, targetFolder, isTopLevel: true, plan, cancellationToken).ConfigureAwait(false);

            int filesTotal = plan.Count(p => !p.Entry.IsFolder);
            long bytesTotal = plan.Sum(p => p.Entry.Size);
            int filesDone = 0;
            long bytesDone = 0;
            var failedFolders = new List<string>();

            foreach (var item in plan)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (item.Entry.IsFolder)
                {
                    if (!IsInside(item.TargetFolder, failedFolders) && !await TryCreateFolderAsync(item, cancellationToken).ConfigureAwait(false))
                        failedFolders.Add(destination.Combine(item.TargetFolder, item.TargetName));
                    continue;
                }

                void ReportFile(long fileBytes) => report(new CopyProgress(item.Entry.Name, filesDone, filesTotal,
                    bytesDone + Math.Min(fileBytes, item.Entry.Size), bytesTotal));

                ReportFile(0);
                if (!IsInside(item.TargetFolder, failedFolders))
                    await CopyFileAsync(item, ReportFile, cancellationToken).ConfigureAwait(false);
                filesDone++;
                bytesDone += item.Entry.Size;
                report(new CopyProgress(item.Entry.Name, filesDone, filesTotal, bytesDone, bytesTotal));
            }
            return new CopyResult(_filesCopied, _filesSkipped, _failures, WasCancelled: false);
        }
        catch (OperationCanceledException)
        {
            return new CopyResult(_filesCopied, _filesSkipped, _failures, WasCancelled: true);
        }
    }

    #endregion

    #region Private Methods

    // Whether the user stopped the copy, rather than one file failing.
    private static bool IsCancelled(Exception ex, CancellationToken cancellationToken)
        => ex is OperationCanceledException && cancellationToken.IsCancellationRequested;

    // The FTP library wraps the server's own reason, such as "disk full", in a vaguer one.
    private static string Explain(Exception ex)
    {
        while (ex.InnerException is { } inner) ex = inner;
        return ex.Message;
    }

    private static bool IsInside(string folder, List<string> parents)
        => parents.Any(p => folder.Equals(p, StringComparison.OrdinalIgnoreCase)
            || folder.StartsWith(p + "/", StringComparison.OrdinalIgnoreCase)
            || folder.StartsWith(p + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));

    private async Task PlanAsync(CopyEntry item, string targetFolder, bool isTopLevel, List<PlannedItem> plan, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string name = destination.MakeValidName(item.Name);
        bool sameLocation = source.GetType() == destination.GetType();

        try
        {
            if (isTopLevel && sameLocation)
            {
                if (item.IsFolder && IsInside(targetFolder, [item.Path]))
                {
                    _failures.Add(new CopyFailure(item.Name, "A folder can't be copied into itself."));
                    return;
                }
                if (string.Equals(source.ParentOf(item.Path).TrimEnd('/', '\\'), targetFolder.TrimEnd('/', '\\'), StringComparison.OrdinalIgnoreCase))
                    name = await FindCopyNameAsync(name, item.IsFolder, targetFolder, cancellationToken).ConfigureAwait(false);
            }

            // A folder's contents are listed before it's added, so one that can't be read isn't
            // created empty.
            IReadOnlyList<CopyEntry> children = item.IsFolder
                ? await source.ListAsync(item.Path, cancellationToken).ConfigureAwait(false) : [];
            plan.Add(new PlannedItem(item, targetFolder, name));
            foreach (var child in children)
                await PlanAsync(child, destination.Combine(targetFolder, name), isTopLevel: false, plan, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (!IsCancelled(ex, cancellationToken))
        {
            _failures.Add(new CopyFailure(item.Name, Explain(ex)));
        }
    }

    // "game.prg" becomes "game - Copy.prg", then "game - Copy (2).prg", as in Windows.
    private async Task<string> FindCopyNameAsync(string name, bool isFolder, string folder, CancellationToken cancellationToken)
    {
        var existing = await ListTargetAsync(folder, cancellationToken).ConfigureAwait(false);
        string extension = isFolder ? "" : Path.GetExtension(name);
        string stem = name[..^extension.Length];
        for (int n = 1; ; n++)
        {
            string candidate = n == 1 ? $"{stem} - Copy{extension}" : $"{stem} - Copy ({n}){extension}";
            if (!existing.ContainsKey(candidate)) return candidate;
        }
    }

    // What's in a destination folder. Listed once, then kept up to date as files are copied.
    private async Task<Dictionary<string, CopyEntry>> ListTargetAsync(string folder, CancellationToken cancellationToken)
    {
        if (_existing.TryGetValue(folder, out var known)) return known;
        var found = new Dictionary<string, CopyEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in await destination.ListAsync(folder, cancellationToken).ConfigureAwait(false))
            found[entry.Name] = entry;
        return _existing[folder] = found;
    }

    private async Task<bool> TryCreateFolderAsync(PlannedItem item, CancellationToken cancellationToken)
    {
        try
        {
            var existing = await ListTargetAsync(item.TargetFolder, cancellationToken).ConfigureAwait(false);
            if (existing.TryGetValue(item.TargetName, out var clash))
            {
                if (clash.IsFolder) return true;
                _failures.Add(new CopyFailure(item.Entry.Name, "There is already a file with the same name as this folder."));
                return false;
            }
            string path = destination.Combine(item.TargetFolder, item.TargetName);
            await destination.CreateFolderAsync(path, cancellationToken).ConfigureAwait(false);
            existing[item.TargetName] = new CopyEntry(path, item.TargetName, IsFolder: true, 0);
            _existing[path] = new Dictionary<string, CopyEntry>(StringComparer.OrdinalIgnoreCase);
            return true;
        }
        catch (Exception ex) when (!IsCancelled(ex, cancellationToken))
        {
            _failures.Add(new CopyFailure(item.Entry.Name, Explain(ex)));
            return false;
        }
    }

    private async Task CopyFileAsync(PlannedItem item, Action<long> reportFile, CancellationToken cancellationToken)
    {
        try
        {
            var existing = await ListTargetAsync(item.TargetFolder, cancellationToken).ConfigureAwait(false);
            if (existing.TryGetValue(item.TargetName, out var clash))
            {
                if (clash.IsFolder)
                {
                    _failures.Add(new CopyFailure(item.Entry.Name, "There is already a folder with the same name as this file."));
                    return;
                }
                switch (await ChooseAsync(new CopyConflict(item.Entry, clash)).ConfigureAwait(false))
                {
                    case ConflictChoice.Skip: _filesSkipped++; return;
                    case ConflictChoice.Cancel: throw new OperationCanceledException();
                }
                cancellationToken.ThrowIfCancellationRequested();
            }

            // Only the network side takes noticeable time, so progress follows that side, or both
            // equally when a file is downloaded and uploaded again.
            bool bothRemote = source.IsRemote && destination.IsRemote;
            long half = item.Entry.Size / 2;
            var reading = new DirectProgress(n => { if (source.IsRemote) reportFile(bothRemote ? n / 2 : n); });
            var writing = new DirectProgress(n => { if (destination.IsRemote || !source.IsRemote) reportFile(bothRemote ? half + n / 2 : n); });

            string path = destination.Combine(item.TargetFolder, item.TargetName);
            await using (var contents = await source.OpenReadAsync(item.Entry.Path, reading, cancellationToken).ConfigureAwait(false))
                await destination.WriteAsync(path, contents, item.Entry.Modified, writing, cancellationToken).ConfigureAwait(false);

            existing[item.TargetName] = new CopyEntry(path, item.TargetName, IsFolder: false, item.Entry.Size);
            _filesCopied++;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _failures.Add(new CopyFailure(item.Entry.Name, Explain(ex)));
        }
    }

    private async Task<ConflictChoice> ChooseAsync(CopyConflict conflict)
    {
        if (_choiceForAll is { } decided) return decided;
        var answer = await resolveConflict(conflict).ConfigureAwait(false);
        if (answer.ApplyToAll) _choiceForAll = answer.Choice;
        return answer.Choice;
    }

    #endregion
}
