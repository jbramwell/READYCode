// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.IO;

namespace ReadyCode.Git;

/// <summary>
/// Answers "how should this explorer item be decorated?" for every file and folder, from one
/// <c>git status</c> snapshot. A folder takes the most important status of anything inside it, so
/// a change deep in the tree is visible from the top.
/// </summary>
public sealed class GitDecorationMap
{
    #region Private Fields

    private readonly Dictionary<string, GitDisplayStatus> _files;
    private readonly Dictionary<string, GitDisplayStatus> _folders;

    #endregion

    #region Constructors

    private GitDecorationMap(Dictionary<string, GitDisplayStatus> files, Dictionary<string, GitDisplayStatus> folders)
    {
        _files   = files;
        _folders = folders;
    }

    #endregion

    #region Public Properties

    /// <summary>Gets a map with no decorations, used when no repository is open.</summary>
    public static GitDecorationMap Empty { get; } = new(new(StringComparer.OrdinalIgnoreCase), new(StringComparer.OrdinalIgnoreCase));

    #endregion

    #region Public Methods

    /// <summary>
    /// Builds the map for a repository.
    /// </summary>
    /// <param name="repositoryRoot">The repository's top-level folder.</param>
    /// <param name="changes">The changes from <c>git status</c>. Ignored files are skipped.</param>
    public static GitDecorationMap Build(string repositoryRoot, IEnumerable<GitFileChange> changes)
    {
        var files   = new Dictionary<string, GitDisplayStatus>(StringComparer.OrdinalIgnoreCase);
        var folders = new Dictionary<string, GitDisplayStatus>(StringComparer.OrdinalIgnoreCase);
        string root = Normalize(repositoryRoot);

        foreach (var change in changes)
        {
            if (change.IsIgnored) continue;
            var status = change.OverallStatus;
            if (status == GitDisplayStatus.None) continue;

            string fullPath = Normalize(Path.Combine(root, change.Path.Replace('/', Path.DirectorySeparatorChar)));
            files[fullPath] = MostImportant(files.GetValueOrDefault(fullPath), status);

            // Mark every folder between the file and the repository root.
            for (string? dir = Path.GetDirectoryName(fullPath);
                 dir != null && dir.Length > root.Length && dir.StartsWith(root, StringComparison.OrdinalIgnoreCase);
                 dir = Path.GetDirectoryName(dir))
            {
                folders[dir] = MostImportant(folders.GetValueOrDefault(dir), status);
            }
        }

        return new GitDecorationMap(files, folders);
    }

    /// <summary>
    /// Gets the decoration for a file or folder.
    /// </summary>
    /// <param name="fullPath">The item's full path.</param>
    /// <param name="isFolder">Whether the item is a folder.</param>
    public GitDisplayStatus Get(string fullPath, bool isFolder)
    {
        if (string.IsNullOrEmpty(fullPath)) return GitDisplayStatus.None;
        var map = isFolder ? _folders : _files;
        return map.TryGetValue(Normalize(fullPath), out var status) ? status : GitDisplayStatus.None;
    }

    #endregion

    #region Private Methods

    private static string Normalize(string path) => Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar);

    private static GitDisplayStatus MostImportant(GitDisplayStatus a, GitDisplayStatus b)
    {
        if (a == GitDisplayStatus.None) return b;
        if (b == GitDisplayStatus.None) return a;
        return (GitDisplayStatus)Math.Min((int)a, (int)b);
    }

    #endregion
}
