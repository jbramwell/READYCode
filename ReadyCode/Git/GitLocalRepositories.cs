// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.IO;

namespace ReadyCode.Git;

/// <summary>
/// A repository listed in Git › Local Repositories.
/// </summary>
/// <param name="Root">The repository's top-level folder.</param>
/// <param name="Folder">
/// The recent folder to open: the top-level folder itself, or a folder inside the repository
/// that was opened on its own.
/// </param>
public sealed record GitLocalRepository(string Root, string Folder)
{
    /// <summary>Gets the name shown for the repository: its top-level folder's name.</summary>
    public string Name => Path.GetFileName(Root) is { Length: > 0 } name ? name : Root;
}

/// <summary>
/// Builds Git › Local Repositories from the recently opened folders.
/// </summary>
public static class GitLocalRepositories
{
    /// <summary>
    /// Lists the repositories among <paramref name="recentFolders"/>, newest first. A folder
    /// that isn't in a repository (or no longer exists) is left out, and a repository reached
    /// through more than one recent folder is listed once, with the most recent of them.
    /// </summary>
    /// <param name="recentFolders">The recent folders, newest first.</param>
    /// <param name="findWorkTreeRoot">
    /// Finds a folder's repository top-level folder, or null - normally
    /// <see cref="GitRepository.FindWorkTreeRoot"/>.
    /// </param>
    public static IReadOnlyList<GitLocalRepository> FromRecentFolders(
        IEnumerable<string> recentFolders, Func<string, string?> findWorkTreeRoot)
    {
        var repositories = new List<GitLocalRepository>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string folder in recentFolders)
        {
            if (findWorkTreeRoot(folder) is { } root && seen.Add(Path.TrimEndingDirectorySeparator(root)))
                repositories.Add(new GitLocalRepository(Path.TrimEndingDirectorySeparator(root), folder));
        }
        return repositories;
    }
}
