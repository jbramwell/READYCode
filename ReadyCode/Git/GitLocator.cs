// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.IO;

namespace ReadyCode.Git;

/// <summary>
/// Finds the user's installed git.exe. READYCode doesn't ship Git: it uses Git for Windows, the
/// same way VS Code does, so pushes and pulls reuse whatever sign-in (Git Credential Manager, SSH
/// keys) the user already has set up.
/// </summary>
public static class GitLocator
{
    #region Public Methods

    /// <summary>
    /// Finds git.exe using the current process's PATH and the standard Git for Windows install
    /// folders.
    /// </summary>
    /// <param name="configuredPath">
    /// The path from Preferences, if any. When set, it's the only place looked: a wrong path is
    /// reported as "not found" rather than silently ignored.
    /// </param>
    /// <returns>The full path to git.exe, or null if it can't be found.</returns>
    public static string? Find(string? configuredPath) =>
        Find(configuredPath, Environment.GetEnvironmentVariable("PATH"), StandardInstallLocations());

    /// <summary>
    /// Finds git.exe, looking first at <paramref name="configuredPath"/>, then each folder in
    /// <paramref name="pathVariable"/>, then <paramref name="standardLocations"/>.
    /// </summary>
    /// <param name="configuredPath">The path from Preferences, or null/empty to search.</param>
    /// <param name="pathVariable">A PATH-style list of folders separated by semicolons.</param>
    /// <param name="standardLocations">Full paths to git.exe to try after PATH.</param>
    /// <returns>The full path to git.exe, or null if it can't be found.</returns>
    public static string? Find(string? configuredPath, string? pathVariable, IEnumerable<string> standardLocations)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            string trimmed = configuredPath.Trim().Trim('"');
            return File.Exists(trimmed) ? Path.GetFullPath(trimmed) : null;
        }

        if (!string.IsNullOrEmpty(pathVariable))
        {
            foreach (string folder in pathVariable.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                string candidate;
                try { candidate = Path.Combine(folder.Trim('"'), "git.exe"); }
                catch (ArgumentException) { continue; } // a malformed PATH entry
                if (File.Exists(candidate)) return Path.GetFullPath(candidate);
            }
        }

        foreach (string candidate in standardLocations)
            if (File.Exists(candidate)) return candidate;

        return null;
    }

    /// <summary>
    /// Extracts the version from <c>git --version</c> output, for example
    /// <c>2.56.1.windows.1</c> from <c>git version 2.56.1.windows.1</c>.
    /// </summary>
    /// <param name="output">What <c>git --version</c> printed.</param>
    /// <returns>The version, or null if the output isn't recognized.</returns>
    public static string? ParseVersion(string? output)
    {
        const string prefix = "git version ";
        if (string.IsNullOrWhiteSpace(output)) return null;
        string line = output.Trim();
        if (!line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
        string version = line[prefix.Length..].Trim();
        return version.Length == 0 ? null : version;
    }

    #endregion

    #region Private Methods

    // Where Git for Windows installs itself: machine-wide (64-bit, ARM64 and 32-bit Program Files)
    // and the per-user install under %LOCALAPPDATA%.
    private static IEnumerable<string> StandardInstallLocations()
    {
        var roots = new[]
        {
            Environment.GetEnvironmentVariable("ProgramW6432"),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"),
        };

        foreach (string? root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (string.IsNullOrEmpty(root)) continue;
            yield return Path.Combine(root, "Git", "cmd", "git.exe");
            yield return Path.Combine(root, "Git", "bin", "git.exe");
        }
    }

    #endregion
}
