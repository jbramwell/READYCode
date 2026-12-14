// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.IO;
using System.Text.RegularExpressions;

namespace ReadyCode.Git;

/// <summary>
/// A Git repository on disk and the Git operations READYCode runs against it. Every path passed
/// in or returned is relative to <see cref="Root"/> and uses forward slashes, as Git does.
/// </summary>
public sealed class GitRepository
{
    #region Public Fields

    /// <summary>
    /// How long fetch, pull and push may take. Longer than other commands: they talk to a server,
    /// and may wait while the user signs in through Git Credential Manager.
    /// </summary>
    public static readonly TimeSpan NetworkTimeout = TimeSpan.FromMinutes(5);

    #endregion

    #region Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="GitRepository"/> class.
    /// </summary>
    /// <param name="runner">Runs git.exe.</param>
    /// <param name="root">The repository's top-level folder.</param>
    /// <param name="gitDirectory">The repository's .git folder.</param>
    public GitRepository(GitRunner runner, string root, string gitDirectory)
    {
        Runner       = runner;
        Root         = root;
        GitDirectory = gitDirectory;
    }

    #endregion

    #region Public Properties

    /// <summary>Gets the runner used for every command.</summary>
    public GitRunner Runner { get; }

    /// <summary>Gets the repository's top-level folder (the one containing .git).</summary>
    public string Root { get; }

    /// <summary>Gets the repository's .git folder.</summary>
    public string GitDirectory { get; }

    #endregion

    #region Public Methods

    /// <summary>
    /// Quickly finds the top-level folder of the repository containing <paramref name="folder"/>,
    /// by looking for a <c>.git</c> folder (or, in a worktree or submodule, a <c>.git</c> file) in
    /// it and the folders above it. Doesn't run Git, so it suits building a menu; use
    /// <see cref="DiscoverAsync"/> to open the repository.
    /// </summary>
    /// <param name="folder">The folder to look from.</param>
    /// <returns>The top-level folder, or null if <paramref name="folder"/> doesn't exist or isn't in a repository.</returns>
    public static string? FindWorkTreeRoot(string folder)
    {
        try
        {
            for (var dir = new DirectoryInfo(folder); dir is { Exists: true }; dir = dir.Parent)
            {
                string dotGit = Path.Combine(dir.FullName, ".git");
                if (Directory.Exists(dotGit) || File.Exists(dotGit))
                    return Path.TrimEndingDirectorySeparator(dir.FullName);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException)
        {
            // An unreadable or malformed path isn't a repository we can offer.
        }
        return null;
    }

    /// <summary>
    /// Finds the repository that contains <paramref name="folder"/>, which may be the repository's
    /// top-level folder or any folder inside it.
    /// </summary>
    /// <param name="runner">Runs git.exe.</param>
    /// <param name="folder">The folder to look from.</param>
    /// <param name="cancellationToken">Stops the lookup when cancelled.</param>
    /// <returns>The repository, or null if <paramref name="folder"/> isn't inside one.</returns>
    public static async Task<GitRepository?> DiscoverAsync(GitRunner runner, string folder, CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(folder)) return null;

        var result = await runner.RunAsync(folder, ["rev-parse", "--show-toplevel", "--absolute-git-dir"],
            cancellationToken: cancellationToken);
        if (!result.Success)
        {
            // "Not a git repository" is an answer; "dubious ownership" means there is one, but
            // Git won't open it until the user trusts the folder.
            string? unsafePath = ParseUnsafeRepositoryPath(result.StdErr);
            if (unsafePath != null) throw new GitUnsafeRepositoryException(unsafePath);
            return null;
        }

        string[] lines = result.StdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length < 2) return null; // e.g. inside a .git folder, which has no work tree

        return new GitRepository(runner, Path.GetFullPath(lines[0]), Path.GetFullPath(lines[1]));
    }

    /// <summary>
    /// Creates a new, empty repository in <paramref name="folder"/>.
    /// </summary>
    /// <param name="runner">Runs git.exe.</param>
    /// <param name="folder">The folder to turn into a repository.</param>
    /// <param name="cancellationToken">Stops the command when cancelled.</param>
    /// <returns>The new repository.</returns>
    /// <exception cref="GitCommandException">Git couldn't create the repository.</exception>
    /// <exception cref="GitUnsafeRepositoryException">The repository was created, but Git won't
    /// open it because the folder belongs to a different Windows account.</exception>
    public static async Task<GitRepository> InitAsync(GitRunner runner, string folder, CancellationToken cancellationToken = default)
    {
        var result = await runner.RunAsync(folder, ["init"], cancellationToken: cancellationToken);
        ThrowIfFailed("init", result);
        return await DiscoverAsync(runner, folder, cancellationToken)
            ?? throw new GitCommandException("init", 0, "The repository was created but couldn't be opened.");
    }

    /// <summary>
    /// Tells Git to open repositories in a folder that belongs to a different Windows account, by
    /// adding it to the user's global <c>safe.directory</c> list.
    /// </summary>
    /// <param name="runner">Runs git.exe.</param>
    /// <param name="repositoryPath">The folder, as <see cref="GitUnsafeRepositoryException.RepositoryPath"/> gives it.</param>
    /// <param name="cancellationToken">Stops the command when cancelled.</param>
    /// <exception cref="GitCommandException">Git couldn't update its configuration.</exception>
    public static async Task TrustFolderAsync(GitRunner runner, string repositoryPath, CancellationToken cancellationToken = default)
    {
        // Run outside the folder: it doesn't need to be a repository Git will open for this.
        var result = await runner.RunAsync(Path.GetTempPath(),
            ["config", "--global", "--add", "safe.directory", repositoryPath], cancellationToken: cancellationToken);
        ThrowIfFailed("config", result);
    }

    /// <summary>
    /// Gets the repository folder from Git's "detected dubious ownership in repository at '...'"
    /// error, or null if <paramref name="stdErr"/> is some other error.
    /// </summary>
    /// <param name="stdErr">What git.exe wrote to standard error.</param>
    public static string? ParseUnsafeRepositoryPath(string stdErr)
    {
        var match = Regex.Match(stdErr, @"dubious ownership in repository at '(?<path>[^'\r\n]+)'");
        return match.Success ? match.Groups["path"].Value : null;
    }

    /// <summary>
    /// Converts a path Git reports into a full Windows path.
    /// </summary>
    /// <param name="relativePath">A path relative to <see cref="Root"/>, with forward slashes.</param>
    public string ToFullPath(string relativePath) =>
        Path.GetFullPath(Path.Combine(Root, relativePath.Replace('/', Path.DirectorySeparatorChar)));

    /// <summary>
    /// Converts a full Windows path into the form Git uses, or null if it's outside the repository.
    /// </summary>
    /// <param name="fullPath">A full path to a file or folder.</param>
    public string? ToRelativePath(string fullPath)
    {
        string relative = Path.GetRelativePath(Root, Path.GetFullPath(fullPath));
        if (relative == "." || relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative))
            return null;
        return relative.Replace(Path.DirectorySeparatorChar, '/');
    }

    /// <summary>
    /// Gets the current branch and every changed, untracked or conflicted file.
    /// </summary>
    /// <param name="cancellationToken">Stops the command when cancelled.</param>
    /// <exception cref="GitCommandException">Git couldn't read the status.</exception>
    public async Task<GitStatusSnapshot> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        var result = await Runner.RunAsync(Root,
            ["status", "--porcelain=v2", "--branch", "-z", "--untracked-files=all"],
            cancellationToken: cancellationToken);
        ThrowIfFailed("status", result);
        return GitStatusParser.Parse(result.StdOut);
    }

    /// <summary>
    /// Stages files for the next commit, including deletions and new files.
    /// </summary>
    /// <param name="paths">The files to stage.</param>
    /// <param name="cancellationToken">Stops the command when cancelled.</param>
    /// <exception cref="GitCommandException">Git couldn't stage the files.</exception>
    public Task StageAsync(IEnumerable<string> paths, CancellationToken cancellationToken = default) =>
        RunWithPathsAsync("add", ["add", "--all"], paths, cancellationToken);

    /// <summary>
    /// Removes files from the next commit, keeping the changes in the working tree.
    /// </summary>
    /// <param name="paths">The files to unstage. For a rename, pass both the old and new paths.</param>
    /// <param name="isUnbornBranch">
    /// Whether the branch has no commits yet - there's no HEAD to restore from then, so the files
    /// are removed from the index instead.
    /// </param>
    /// <param name="cancellationToken">Stops the command when cancelled.</param>
    /// <exception cref="GitCommandException">Git couldn't unstage the files.</exception>
    public Task UnstageAsync(IEnumerable<string> paths, bool isUnbornBranch, CancellationToken cancellationToken = default) =>
        isUnbornBranch
            ? RunWithPathsAsync("rm", ["rm", "--cached", "--quiet", "-r", "--ignore-unmatch"], paths, cancellationToken)
            : RunWithPathsAsync("restore", ["restore", "--staged"], paths, cancellationToken);

    /// <summary>
    /// Throws away the unstaged changes to tracked files, putting back what's staged (or, if
    /// nothing is staged, what was last committed). Untracked files aren't touched - the caller
    /// deletes those itself.
    /// </summary>
    /// <param name="paths">The tracked files to restore.</param>
    /// <param name="cancellationToken">Stops the command when cancelled.</param>
    /// <exception cref="GitCommandException">Git couldn't restore the files.</exception>
    public Task DiscardAsync(IEnumerable<string> paths, CancellationToken cancellationToken = default) =>
        RunWithPathsAsync("restore", ["restore", "--worktree"], paths, cancellationToken);

    /// <summary>
    /// How long a clone may run. Much longer than <see cref="NetworkTimeout"/>: a big repository
    /// on a slow connection takes a while, and the user can cancel it.
    /// </summary>
    public static readonly TimeSpan CloneTimeout = TimeSpan.FromMinutes(60);

    /// <summary>
    /// Clones a repository into a new folder.
    /// </summary>
    /// <param name="runner">Runs git.exe.</param>
    /// <param name="url">The repository's URL (HTTPS or SSH) or a local path.</param>
    /// <param name="folder">The folder to clone into: it mustn't exist, or must be empty.</param>
    /// <param name="cancellationToken">Stops the clone when cancelled.</param>
    /// <exception cref="GitCommandException">
    /// Git couldn't reach the repository, it doesn't exist, access was refused, or the folder isn't empty.
    /// </exception>
    public static async Task CloneAsync(GitRunner runner, string url, string folder, CancellationToken cancellationToken = default)
    {
        string parent = Path.GetDirectoryName(Path.GetFullPath(folder)) ?? folder;
        Directory.CreateDirectory(parent);
        var result = await runner.RunAsync(parent, ["clone", "--quiet", "--", url.Trim(), folder],
            timeout: CloneTimeout, cancellationToken: cancellationToken);
        if (!result.Success)
            throw new GitCommandException("clone", result.ExitCode, result.StdErr);
    }

    /// <summary>
    /// Gets the folder name a clone of <paramref name="url"/> gets by default, as Git chooses it:
    /// the last part of the URL without ".git" - "READYCode" for
    /// <c>https://github.com/jbramwell/READYCode.git</c> or <c>git@github.com:jbramwell/READYCode.git</c>.
    /// </summary>
    /// <param name="url">The repository's URL or path.</param>
    /// <returns>The name, or an empty string if the URL has none.</returns>
    public static string GetCloneFolderName(string url)
    {
        string name = url.Trim().TrimEnd('/', '\\');
        if (name.EndsWith(".git", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        name = name.TrimEnd('/', '\\');
        int cut = name.LastIndexOfAny(['/', '\\', ':']);
        name = cut >= 0 ? name[(cut + 1)..] : name;
        // Drop characters Windows doesn't allow in folder names.
        name = string.Concat(name.Where(c => !Path.GetInvalidFileNameChars().Contains(c)));
        return name is "." or ".." ? string.Empty : name;
    }

    /// <summary>
    /// Gets a page of history for the Graph: the commits reachable from the revisions given,
    /// children always before their parents (<c>--topo-order</c>), so a graph can be drawn row by row.
    /// </summary>
    /// <param name="revisions">What to list: branches or other revisions such as <c>HEAD</c>, or
    /// options such as <c>--branches</c>. <c>HEAD</c> on a branch with no commits yet is left out.</param>
    /// <param name="skip">How many commits to skip - those already shown.</param>
    /// <param name="count">How many commits to return at most.</param>
    /// <param name="cancellationToken">Stops the command when cancelled.</param>
    /// <returns>The commits; empty when there are none.</returns>
    /// <exception cref="GitCommandException">Git couldn't read the history - for example there's no such branch.</exception>
    public async Task<IReadOnlyList<GitCommit>> GetLogAsync(IReadOnlyList<string> revisions, int skip, int count,
        CancellationToken cancellationToken = default)
    {
        if (revisions.Contains("HEAD") && await GetHeadCommitAsync(cancellationToken) == null)
            revisions = revisions.Where(r => r != "HEAD").ToList();   // no commits yet
        if (revisions.Count == 0) return [];

        var result = await Runner.RunAsync(Root,
            ["log", "--topo-order", "--decorate=short", $"--skip={skip}", $"--max-count={count}",
             "--format=%H%x1f%h%x1f%P%x1f%an%x1f%ae%x1f%at%x1f%D%x1f%s%x1e", .. revisions, "--"],
            cancellationToken: cancellationToken);
        ThrowIfFailed("log", result);
        return ParseLog(result.StdOut);
    }

    /// <summary>
    /// Parses the <c>git log</c> output <see cref="GetLogAsync"/> asks for.
    /// </summary>
    /// <param name="output">Git's output.</param>
    public static IReadOnlyList<GitCommit> ParseLog(string output)
    {
        var commits = new List<GitCommit>();
        foreach (string entry in output.Split('\x1e', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] f = entry.Trim('\r', '\n').Split('\x1f', 8);
            if (f.Length < 8 || f[0].Length == 0) continue;

            var authored = long.TryParse(f[5], out long seconds) ? DateTimeOffset.FromUnixTimeSeconds(seconds) : DateTimeOffset.MinValue;
            var parents = f[2].Split(' ', StringSplitOptions.RemoveEmptyEntries);

            // %D: "HEAD -> main, origin/main, tag: v1.0" - or "HEAD, ..." when detached here.
            string? head = null;
            var refs = new List<string>();
            foreach (string decoration in f[6].Split(", ", StringSplitOptions.RemoveEmptyEntries))
            {
                if (decoration.StartsWith("HEAD -> ", StringComparison.Ordinal))
                {
                    head = decoration["HEAD -> ".Length..];
                    refs.Add(head);
                }
                else if (decoration == "HEAD")
                {
                    head = "HEAD";
                }
                else if (!decoration.EndsWith("/HEAD", StringComparison.Ordinal))
                {
                    refs.Add(decoration);
                }
            }

            commits.Add(new GitCommit(f[0], f[1], parents, f[3], f[4], authored, refs, head, f[7]));
        }
        return commits;
    }

    /// <summary>
    /// Gets a commit's full message.
    /// </summary>
    /// <param name="commitId">The commit.</param>
    /// <param name="cancellationToken">Stops the command when cancelled.</param>
    /// <exception cref="GitCommandException">There's no such commit.</exception>
    public async Task<string> GetCommitMessageAsync(string commitId, CancellationToken cancellationToken = default)
    {
        var result = await Runner.RunAsync(Root, ["show", "--no-patch", "--format=%B", commitId], cancellationToken: cancellationToken);
        ThrowIfFailed("show", result);
        return result.StdOut.TrimEnd();
    }

    /// <summary>
    /// Gets the files a commit changes, compared with its first parent (for a merge, that's
    /// what the merge brought in) - or, for the first commit, every file in it.
    /// </summary>
    /// <param name="commit">The commit.</param>
    /// <param name="cancellationToken">Stops the command when cancelled.</param>
    /// <exception cref="GitCommandException">Git couldn't compare the commit.</exception>
    public async Task<IReadOnlyList<GitCommitFile>> GetCommitFilesAsync(GitCommit commit, CancellationToken cancellationToken = default)
    {
        IReadOnlyList<string> args = commit.ParentIds.Count == 0
            ? ["diff-tree", "--root", "-r", "--no-commit-id", "--name-status", "-z", "--no-renames", commit.Id]
            : ["diff", "--name-status", "-z", "--no-renames", commit.ParentIds[0], commit.Id];
        var result = await Runner.RunAsync(Root, args, cancellationToken: cancellationToken);
        ThrowIfFailed("diff", result);

        var files = new List<GitCommitFile>();
        string[] parts = result.StdOut.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i + 1 < parts.Length; i += 2)
        {
            var status = parts[i] switch
            {
                "A" => GitDisplayStatus.Added,
                "D" => GitDisplayStatus.Deleted,
                _   => GitDisplayStatus.Modified,
            };
            files.Add(new GitCommitFile(parts[i + 1], status));
        }
        files.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Path, b.Path));
        return files;
    }

    /// <summary>
    /// Gets a file's contents before and after a commit, for a diff.
    /// </summary>
    /// <param name="commit">The commit.</param>
    /// <param name="file">One of its files, from <see cref="GetCommitFilesAsync"/>.</param>
    /// <param name="cancellationToken">Stops the command when cancelled.</param>
    /// <returns>The two versions; null for a side where the file doesn't exist.</returns>
    public async Task<(byte[]? Before, byte[]? After)> GetCommitFileVersionsAsync(GitCommit commit, GitCommitFile file,
        CancellationToken cancellationToken = default)
    {
        byte[]? before = file.Status == GitDisplayStatus.Added || commit.ParentIds.Count == 0
            ? null
            : await GetFileBytesAsync(commit.ParentIds[0], file.Path, cancellationToken);
        byte[]? after = file.Status == GitDisplayStatus.Deleted ? null : await GetFileBytesAsync(commit.Id, file.Path, cancellationToken);
        return (before, after);
    }

    /// <summary>
    /// Gets the local and remote-tracking branches: local ones first, each group by name.
    /// Remotes' <c>HEAD</c> pointers (<c>origin/HEAD</c>) aren't included.
    /// </summary>
    /// <param name="cancellationToken">Stops the command when cancelled.</param>
    /// <exception cref="GitCommandException">Git couldn't list the branches.</exception>
    public async Task<IReadOnlyList<GitBranch>> GetBranchesAsync(CancellationToken cancellationToken = default)
    {
        var result = await Runner.RunAsync(Root,
            ["for-each-ref", "--sort=refname",
             "--format=%(refname)%1f%(refname:short)%1f%(objectname:short)%1f%(committerdate:unix)%1f%(upstream:short)%1f%(HEAD)%1f%(contents:subject)",
             "refs/heads", "refs/remotes"],
            cancellationToken: cancellationToken);
        ThrowIfFailed("branch", result);
        return ParseBranchList(result.StdOut);
    }

    /// <summary>
    /// Parses the <c>git for-each-ref</c> output <see cref="GetBranchesAsync"/> asks for.
    /// </summary>
    /// <param name="output">Git's output.</param>
    public static IReadOnlyList<GitBranch> ParseBranchList(string output)
    {
        var local = new List<GitBranch>();
        var remote = new List<GitBranch>();
        foreach (string line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] f = line.TrimEnd('\r').Split('\x1f', 7);
            if (f.Length < 7) continue;

            bool isRemote = f[0].StartsWith("refs/remotes/", StringComparison.Ordinal);
            if (isRemote && f[0].EndsWith("/HEAD", StringComparison.Ordinal)) continue;
            // A remote named like a branch makes Git qualify the short name; strip back to what
            // the ref itself says.
            string name = f[0][(isRemote ? "refs/remotes/".Length : "refs/heads/".Length)..];

            var committed = long.TryParse(f[3], out long seconds) ? DateTimeOffset.FromUnixTimeSeconds(seconds) : DateTimeOffset.MinValue;
            var branch = new GitBranch(name, isRemote, f[2], f[6], committed,
                f[4].Length > 0 ? f[4] : null, IsCurrent: f[5] == "*");
            (isRemote ? remote : local).Add(branch);
        }
        return [.. local, .. remote];
    }

    /// <summary>
    /// Checks whether a name can be used for a new branch.
    /// </summary>
    /// <param name="name">The proposed name.</param>
    /// <param name="cancellationToken">Stops the command when cancelled.</param>
    /// <returns>Null if it's fine, otherwise why not.</returns>
    public async Task<string?> ValidateBranchNameAsync(string name, CancellationToken cancellationToken = default)
    {
        name = name.Trim();
        if (name.Length == 0) return "Enter a name for the branch.";
        if (name.Any(char.IsWhiteSpace)) return "Branch names can't contain spaces. Try a hyphen instead, such as \"new-title-screen\".";

        var check = await Runner.RunAsync(Root, ["check-ref-format", "--branch", name], cancellationToken: cancellationToken);
        if (!check.Success)
            return $"\"{name}\" isn't a valid branch name. Names can't start with \"-\" or contain \"..\", \"~\", \"^\", \":\", \"?\", \"*\", \"[\" or \"\\\".";

        var exists = await Runner.RunAsync(Root, ["show-ref", "--verify", "--quiet", $"refs/heads/{name}"], cancellationToken: cancellationToken);
        return exists.Success ? $"A branch named \"{name}\" already exists." : null;
    }

    /// <summary>
    /// Switches to a branch. A remote branch with no local branch of the same name yet gets one,
    /// set to track it - as checking out <c>origin/feature</c> does in VS Code.
    /// </summary>
    /// <param name="branch">The branch, from <see cref="GetBranchesAsync"/>.</param>
    /// <param name="cancellationToken">Stops the command when cancelled.</param>
    /// <returns>The local branch now checked out.</returns>
    /// <exception cref="GitCommandException">
    /// Uncommitted changes would be overwritten, or (for a remote branch) a local branch of that
    /// name already exists and tracks something else.
    /// </exception>
    public async Task<string> SwitchBranchAsync(GitBranch branch, CancellationToken cancellationToken = default)
    {
        List<string> args = ["switch", "--quiet"];
        string target = branch.LocalName;
        if (branch.IsRemote)
        {
            var exists = await Runner.RunAsync(Root, ["show-ref", "--verify", "--quiet", $"refs/heads/{target}"], cancellationToken: cancellationToken);
            if (exists.Success) args.Add(target);
            else args.AddRange(["--create", target, "--track", branch.Name]);
        }
        else
        {
            args.Add(target);
        }

        ThrowIfFailed("switch", await Runner.RunAsync(Root, args, cancellationToken: cancellationToken));
        return target;
    }

    /// <summary>
    /// Creates a branch.
    /// </summary>
    /// <param name="name">The new branch's name (see <see cref="ValidateBranchNameAsync"/>).</param>
    /// <param name="startPoint">The branch or commit it starts from, or null for the current commit.</param>
    /// <param name="switchTo">Whether to switch to it. Uncommitted changes come along.</param>
    /// <param name="cancellationToken">Stops the command when cancelled.</param>
    /// <exception cref="GitCommandException">The name is taken or invalid, or there's no commit to start from.</exception>
    public async Task CreateBranchAsync(string name, string? startPoint, bool switchTo, CancellationToken cancellationToken = default)
    {
        // --no-track: a branch made from origin/main is new work, not a copy of main - publishing
        // it later sets its own upstream.
        List<string> args = switchTo ? ["switch", "--quiet", "--no-track", "--create", name.Trim()] : ["branch", "--no-track", name.Trim()];
        if (!string.IsNullOrEmpty(startPoint)) args.Add(startPoint);
        ThrowIfFailed(switchTo ? "switch" : "branch", await Runner.RunAsync(Root, args, cancellationToken: cancellationToken));
    }

    /// <summary>
    /// Renames a local branch. If it's the current branch, HEAD follows it.
    /// </summary>
    /// <param name="oldName">The branch's current name.</param>
    /// <param name="newName">Its new name (see <see cref="ValidateBranchNameAsync"/>).</param>
    /// <param name="cancellationToken">Stops the command when cancelled.</param>
    /// <exception cref="GitCommandException">The new name is taken or invalid.</exception>
    public async Task RenameBranchAsync(string oldName, string newName, CancellationToken cancellationToken = default) =>
        ThrowIfFailed("branch", await Runner.RunAsync(Root, ["branch", "--move", oldName, newName.Trim()], cancellationToken: cancellationToken));

    /// <summary>
    /// Deletes a local branch.
    /// </summary>
    /// <param name="name">The branch.</param>
    /// <param name="force">
    /// Whether to delete it even if its commits aren't merged anywhere - they're then only
    /// reachable through Git's reflog.
    /// </param>
    /// <param name="cancellationToken">Stops the command when cancelled.</param>
    /// <exception cref="GitCommandException">
    /// It's the current branch, or (without <paramref name="force"/>) it isn't fully merged - see
    /// <see cref="IsNotFullyMerged"/>.
    /// </exception>
    public async Task DeleteBranchAsync(string name, bool force, CancellationToken cancellationToken = default) =>
        ThrowIfFailed("branch", await Runner.RunAsync(Root, ["branch", force ? "-D" : "-d", name], cancellationToken: cancellationToken));

    /// <summary>
    /// Gets whether a failed <see cref="DeleteBranchAsync"/> failed only because the branch has
    /// commits that aren't merged, so deleting it with force would work.
    /// </summary>
    /// <param name="ex">The failure.</param>
    public static bool IsNotFullyMerged(GitCommandException ex) =>
        ex.Message.Contains("not fully merged", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Deletes a branch from its remote, such as GitHub. Other clones keep their copies.
    /// </summary>
    /// <param name="branch">A remote branch, such as <c>origin/feature</c>.</param>
    /// <param name="cancellationToken">Stops the command when cancelled.</param>
    /// <exception cref="GitCommandException">Git couldn't reach the remote, or was refused.</exception>
    public async Task DeleteRemoteBranchAsync(GitBranch branch, CancellationToken cancellationToken = default)
    {
        if (!branch.IsRemote || branch.RemoteName is not { } remote)
            throw new GitCommandException("push", 0, $"\"{branch.Name}\" isn't a remote branch.");
        ThrowIfFailed("push", await Runner.RunAsync(Root, ["push", "--quiet", remote, "--delete", branch.LocalName],
            timeout: NetworkTimeout, cancellationToken: cancellationToken));
    }

    /// <summary>
    /// Merges a branch into the current one. A merge commit takes Git's default message.
    /// </summary>
    /// <param name="branch">The branch to merge in, local or remote.</param>
    /// <param name="cancellationToken">Stops the command when cancelled.</param>
    /// <returns>
    /// Whether it merged, had nothing to merge, or stopped with conflicts to resolve (they're
    /// listed under Merge Changes; finish with a commit, or <see cref="AbortMergeAsync"/>).
    /// </returns>
    /// <exception cref="GitCommandException">
    /// Uncommitted changes would be overwritten, or the branches share no history.
    /// </exception>
    public async Task<GitMergeOutcome> MergeBranchAsync(string branch, CancellationToken cancellationToken = default)
    {
        string? before = await GetHeadCommitAsync(cancellationToken);
        var result = await Runner.RunAsync(Root, ["merge", "--no-edit", branch], cancellationToken: cancellationToken);
        if (!result.Success && IsMergeInProgress)
            return GitMergeOutcome.Conflicts;
        ThrowIfFailed("merge", result);

        // A merge that did anything moved HEAD (fast-forward or merge commit). Comparing commits
        // rather than reading "Already up to date." works whatever language Git speaks.
        return await GetHeadCommitAsync(cancellationToken) == before ? GitMergeOutcome.AlreadyUpToDate : GitMergeOutcome.Merged;
    }

    private async Task<string?> GetHeadCommitAsync(CancellationToken cancellationToken)
    {
        var result = await Runner.RunAsync(Root, ["rev-parse", "--quiet", "--verify", "HEAD"], cancellationToken: cancellationToken);
        return result.Success ? result.StdOut.Trim() : null;
    }

    /// <summary>
    /// Gets whether a merge has stopped with conflicts and is waiting to be committed or aborted.
    /// </summary>
    public bool IsMergeInProgress => File.Exists(Path.Combine(GitDirectory, "MERGE_HEAD"));

    /// <summary>
    /// Gets the message Git prepared for the merge commit in progress, or null if there's none.
    /// </summary>
    public string? GetMergeMessage()
    {
        string path = Path.Combine(GitDirectory, "MERGE_MSG");
        try
        {
            if (!IsMergeInProgress || !File.Exists(path)) return null;
            // Lines starting with # are Git's instructions, which commit --cleanup would keep.
            var lines = File.ReadAllLines(path).Where(l => !l.StartsWith('#'));
            string message = string.Join("\n", lines).Trim();
            return message.Length > 0 ? message : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>
    /// Abandons the merge in progress and puts the files back as they were before it.
    /// </summary>
    /// <param name="cancellationToken">Stops the command when cancelled.</param>
    /// <exception cref="GitCommandException">There's no merge in progress.</exception>
    public async Task AbortMergeAsync(CancellationToken cancellationToken = default) =>
        ThrowIfFailed("merge", await Runner.RunAsync(Root, ["merge", "--abort"], cancellationToken: cancellationToken));

    /// <summary>
    /// Sets changes aside in a new stash, which becomes the latest (<c>stash@{0}</c>).
    /// </summary>
    /// <param name="mode">Which changes to stash. Untracked files go with All and Unstaged.</param>
    /// <param name="message">The stash's message, or null or blank for Git's "WIP on ..." one.</param>
    /// <param name="cancellationToken">Stops the command when cancelled.</param>
    /// <returns>False if there was nothing to stash.</returns>
    /// <exception cref="GitCommandException">
    /// Git couldn't stash - for example the branch has no commits yet, or (for
    /// <see cref="GitStashMode.Staged"/>) Git is older than 2.35.
    /// </exception>
    public async Task<bool> StashAsync(GitStashMode mode, string? message = null, CancellationToken cancellationToken = default)
    {
        string? before = await GetLatestStashCommitAsync(cancellationToken);

        // Stash passes Git its own ":/" pathspec, which the runner's literal-pathspec setting
        // would break.
        List<string> args = ["--no-literal-pathspecs", "stash", "push", "--quiet"];
        args.AddRange(mode switch
        {
            GitStashMode.Staged   => ["--staged"],
            // --keep-index stashes everything but puts the staged changes straight back, so only
            // the unstaged ones go away.
            GitStashMode.Unstaged => ["--keep-index", "--include-untracked"],
            _                     => ["--include-untracked"],
        });
        if (!string.IsNullOrWhiteSpace(message))
            args.AddRange(["--message", message.Trim()]);

        var result = await Runner.RunAsync(Root, args, cancellationToken: cancellationToken);
        if (!result.Success && mode == GitStashMode.Staged && result.StdErr.Contains("unknown option", StringComparison.OrdinalIgnoreCase))
            throw new GitCommandException("stash", result.ExitCode,
                "Stashing only the staged changes needs Git 2.35 or later. Update Git for Windows, or use Stash All Changes.");
        ThrowIfFailed("stash", result);

        // "No local changes to save" isn't an error to Git; a new stash on top is the only sign.
        return await GetLatestStashCommitAsync(cancellationToken) != before;
    }

    /// <summary>
    /// Sets the unstaged changes, including untracked files, aside and leaves what's staged in
    /// place, ready to commit.
    /// </summary>
    /// <param name="cancellationToken">Stops the command when cancelled.</param>
    /// <exception cref="GitCommandException">Git couldn't stash - for example the branch has no commits yet.</exception>
    public Task<bool> StashUnstagedAsync(CancellationToken cancellationToken = default) =>
        StashAsync(GitStashMode.Unstaged, null, cancellationToken);

    /// <summary>
    /// Gets the stash list, most recent first.
    /// </summary>
    /// <param name="cancellationToken">Stops the command when cancelled.</param>
    /// <exception cref="GitCommandException">Git couldn't read the stash list.</exception>
    public async Task<IReadOnlyList<GitStash>> GetStashesAsync(CancellationToken cancellationToken = default)
    {
        var result = await Runner.RunAsync(Root, ["stash", "list", "-z", "--format=%H%x1f%ct%x1f%gs"],
            cancellationToken: cancellationToken);
        ThrowIfFailed("stash", result);
        return ParseStashList(result.StdOut);
    }

    /// <summary>
    /// Parses <c>git stash list -z --format=%H%x1f%ct%x1f%gs</c> output.
    /// </summary>
    /// <param name="output">Git's output.</param>
    public static IReadOnlyList<GitStash> ParseStashList(string output)
    {
        var stashes = new List<GitStash>();
        foreach (string entry in output.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] fields = entry.Trim('\n').Split('\x1f', 3);
            if (fields.Length < 3 || fields[0].Length == 0) continue;

            var created = long.TryParse(fields[1], out long seconds)
                ? DateTimeOffset.FromUnixTimeSeconds(seconds)
                : DateTimeOffset.MinValue;

            // "On main: my message" when a message was given, "WIP on main: 1a2b3c4 Last commit"
            // when not. A branch name can't contain ':', so the first one ends it.
            string subject = fields[2];
            string? branch = null;
            string message = subject;
            foreach (string prefix in (string[])["On ", "WIP on "])
            {
                int colon = subject.IndexOf(": ", StringComparison.Ordinal);
                if (subject.StartsWith(prefix, StringComparison.Ordinal) && colon > prefix.Length)
                {
                    branch = subject[prefix.Length..colon];
                    if (prefix == "On ") message = subject[(colon + 2)..];
                    break;
                }
            }
            if (branch == "(no branch)") branch = null;

            stashes.Add(new GitStash(stashes.Count, fields[0], branch, message, created));
        }
        return stashes;
    }

    /// <summary>
    /// Gets the files a stash changes, including the untracked files it holds.
    /// </summary>
    /// <param name="stash">The stash, from <see cref="GetStashesAsync"/>.</param>
    /// <param name="cancellationToken">Stops the command when cancelled.</param>
    /// <exception cref="GitCommandException">Git couldn't read the stash.</exception>
    public async Task<IReadOnlyList<GitStashFile>> GetStashFilesAsync(GitStash stash, CancellationToken cancellationToken = default)
    {
        string commit = stash.CommitId;
        var diff = await Runner.RunAsync(Root, ["diff", "--name-status", "-z", "--no-renames", $"{commit}^1", commit],
            cancellationToken: cancellationToken);
        ThrowIfFailed("stash", diff);

        var files = new List<GitStashFile>();
        string[] parts = diff.StdOut.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i + 1 < parts.Length; i += 2)
        {
            var status = parts[i] switch
            {
                "A" => GitDisplayStatus.Added,
                "D" => GitDisplayStatus.Deleted,
                _   => GitDisplayStatus.Modified,
            };
            files.Add(new GitStashFile(parts[i + 1], status));
        }

        // Untracked files are kept in a third parent commit, when there are any.
        if (await HasUntrackedCommitAsync(commit, cancellationToken))
        {
            var untracked = await Runner.RunAsync(Root, ["ls-tree", "-r", "--name-only", "-z", $"{commit}^3"],
                cancellationToken: cancellationToken);
            ThrowIfFailed("stash", untracked);
            files.AddRange(untracked.StdOut.Split('\0', StringSplitOptions.RemoveEmptyEntries)
                .Select(path => new GitStashFile(path, GitDisplayStatus.Untracked)));
        }

        files.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Path, b.Path));
        return files;
    }

    /// <summary>
    /// Gets a file's contents before and after a stash's changes, for a diff.
    /// </summary>
    /// <param name="stash">The stash, from <see cref="GetStashesAsync"/>.</param>
    /// <param name="file">One of its files, from <see cref="GetStashFilesAsync"/>.</param>
    /// <param name="cancellationToken">Stops the command when cancelled.</param>
    /// <returns>The two versions; null for a side where the file doesn't exist.</returns>
    public async Task<(byte[]? Before, byte[]? After)> GetStashFileVersionsAsync(GitStash stash, GitStashFile file,
        CancellationToken cancellationToken = default)
    {
        string commit = stash.CommitId;
        if (file.Status == GitDisplayStatus.Untracked)
            return (null, await GetFileBytesAsync($"{commit}^3", file.Path, cancellationToken));

        byte[]? before = file.Status == GitDisplayStatus.Added ? null : await GetFileBytesAsync($"{commit}^1", file.Path, cancellationToken);
        byte[]? after  = file.Status == GitDisplayStatus.Deleted ? null : await GetFileBytesAsync(commit, file.Path, cancellationToken);
        return (before, after);
    }

    /// <summary>
    /// Gets the files the most recent stash changes, including untracked files it holds, as
    /// paths relative to the repository root - or an empty list if there is no stash.
    /// </summary>
    /// <param name="cancellationToken">Stops the command when cancelled.</param>
    public async Task<IReadOnlyList<string>> GetLatestStashPathsAsync(CancellationToken cancellationToken = default)
    {
        var stashes = await GetStashesAsync(cancellationToken);
        return stashes.Count == 0
            ? []
            : (await GetStashFilesAsync(stashes[0], cancellationToken)).Select(f => f.Path).ToList();
    }

    /// <summary>
    /// Applies a stash's changes to the work tree and keeps the stash. If they conflict with the
    /// work tree, Git leaves conflict markers and reports the conflict.
    /// </summary>
    /// <param name="stash">The stash, or null for the latest.</param>
    /// <param name="cancellationToken">Stops the command when cancelled.</param>
    /// <exception cref="GitCommandException">
    /// There's no such stash (any more), or applying it conflicts with changes in the work tree.
    /// </exception>
    public async Task ApplyStashAsync(GitStash? stash = null, CancellationToken cancellationToken = default)
    {
        string reference = await ResolveStashReferenceAsync(stash, cancellationToken);
        ThrowIfFailed("stash", await Runner.RunAsync(Root, ["--no-literal-pathspecs", "stash", "apply", "--quiet", reference],
            cancellationToken: cancellationToken));
    }

    /// <summary>
    /// Applies a stash's changes to the work tree and removes it from the stash list. If they
    /// conflict with the work tree, Git keeps the stash and reports the conflict.
    /// </summary>
    /// <param name="stash">The stash, or null for the latest.</param>
    /// <param name="cancellationToken">Stops the command when cancelled.</param>
    /// <exception cref="GitCommandException">
    /// There's no such stash (any more), or applying it conflicts with changes in the work tree.
    /// </exception>
    public async Task PopStashAsync(GitStash? stash = null, CancellationToken cancellationToken = default)
    {
        string reference = await ResolveStashReferenceAsync(stash, cancellationToken);
        ThrowIfFailed("stash", await Runner.RunAsync(Root, ["--no-literal-pathspecs", "stash", "pop", "--quiet", reference],
            cancellationToken: cancellationToken));
    }

    /// <summary>
    /// Deletes a stash without applying it.
    /// </summary>
    /// <param name="stash">The stash.</param>
    /// <param name="cancellationToken">Stops the command when cancelled.</param>
    /// <exception cref="GitCommandException">There's no such stash any more.</exception>
    public async Task DropStashAsync(GitStash stash, CancellationToken cancellationToken = default)
    {
        string reference = await ResolveStashReferenceAsync(stash, cancellationToken);
        ThrowIfFailed("stash", await Runner.RunAsync(Root, ["stash", "drop", "--quiet", reference],
            cancellationToken: cancellationToken));
    }

    /// <summary>
    /// Deletes every stash.
    /// </summary>
    /// <param name="cancellationToken">Stops the command when cancelled.</param>
    /// <exception cref="GitCommandException">Git couldn't clear the stash list.</exception>
    public async Task ClearStashesAsync(CancellationToken cancellationToken = default) =>
        ThrowIfFailed("stash", await Runner.RunAsync(Root, ["stash", "clear"], cancellationToken: cancellationToken));

    /// <summary>
    /// Commits what's staged.
    /// </summary>
    /// <param name="message">The commit message. Lines starting with # are kept.</param>
    /// <param name="cancellationToken">Stops the command when cancelled.</param>
    /// <exception cref="GitCommandException">
    /// Git refused - for example nothing is staged, or no name and email are set up (see
    /// <see cref="GitCommandException.IsMissingIdentity"/>).
    /// </exception>
    public Task CommitAsync(string message, CancellationToken cancellationToken = default) =>
        CommitAsync(message, amend: false, cancellationToken);

    /// <summary>
    /// Commits what's staged, or replaces the last commit with one that also includes it.
    /// </summary>
    /// <param name="message">
    /// The commit message. When amending, an empty message keeps the last commit's message.
    /// </param>
    /// <param name="amend">Whether to replace the last commit instead of adding a new one.</param>
    /// <param name="cancellationToken">Stops the command when cancelled.</param>
    /// <exception cref="GitCommandException">
    /// Git refused - for example nothing is staged, there's no commit to amend, or no name and
    /// email are set up (see <see cref="GitCommandException.IsMissingIdentity"/>).
    /// </exception>
    public async Task CommitAsync(string message, bool amend, CancellationToken cancellationToken = default)
    {
        List<string> args = ["commit", "--quiet", "--cleanup=whitespace"];
        if (amend) args.Add("--amend");
        bool keepMessage = amend && string.IsNullOrWhiteSpace(message);
        if (keepMessage) args.Add("--no-edit");
        else args.AddRange(["--file", "-"]);

        var result = await Runner.RunAsync(Root, args, stdin: keepMessage ? null : message, cancellationToken: cancellationToken);
        ThrowIfFailed("commit", result);
    }

    /// <summary>
    /// Gets the names of the repository's remotes, such as <c>origin</c>.
    /// </summary>
    /// <param name="cancellationToken">Stops the command when cancelled.</param>
    /// <exception cref="GitCommandException">Git couldn't list the remotes.</exception>
    public async Task<IReadOnlyList<string>> GetRemotesAsync(CancellationToken cancellationToken = default)
    {
        var result = await Runner.RunAsync(Root, ["remote"], cancellationToken: cancellationToken);
        ThrowIfFailed("remote", result);
        return result.StdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    /// <summary>
    /// Gets the repository's remotes with their URLs, by name.
    /// </summary>
    /// <param name="cancellationToken">Stops the command when cancelled.</param>
    /// <exception cref="GitCommandException">Git couldn't list the remotes.</exception>
    public async Task<IReadOnlyList<GitRemote>> GetRemoteDetailsAsync(CancellationToken cancellationToken = default)
    {
        var result = await Runner.RunAsync(Root, ["remote", "--verbose"], cancellationToken: cancellationToken);
        ThrowIfFailed("remote", result);
        return ParseRemoteList(result.StdOut);
    }

    /// <summary>
    /// Parses <c>git remote --verbose</c>: a "name URL (fetch)" and a "name URL (push)" line per remote.
    /// </summary>
    /// <param name="output">Git's output.</param>
    public static IReadOnlyList<GitRemote> ParseRemoteList(string output)
    {
        var fetch = new Dictionary<string, string>(StringComparer.Ordinal);
        var push = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string raw in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int tab = raw.IndexOf('\t');
            int kind = raw.LastIndexOf(" (", StringComparison.Ordinal);
            if (tab <= 0 || kind <= tab) continue;
            string name = raw[..tab];
            string url = raw[(tab + 1)..kind].Trim();
            if (raw.EndsWith("(push)", StringComparison.Ordinal)) push[name] = url;
            else fetch.TryAdd(name, url);
        }

        return fetch.Keys.Union(push.Keys)
            .Order(StringComparer.OrdinalIgnoreCase)
            .Select(name =>
            {
                string fetchUrl = fetch.GetValueOrDefault(name) ?? push[name];
                return new GitRemote(name, fetchUrl, push.GetValueOrDefault(name) ?? fetchUrl);
            })
            .ToList();
    }

    /// <summary>
    /// Checks a name for a new remote (or a new name for one), the way <c>git remote add</c> would.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <param name="currentName">When renaming, the remote's name now, which the new name may match; otherwise null.</param>
    /// <param name="cancellationToken">Stops the command when cancelled.</param>
    /// <returns>Why the name can't be used, or null if it can.</returns>
    public async Task<string?> ValidateRemoteNameAsync(string name, string? currentName = null, CancellationToken cancellationToken = default)
    {
        name = name.Trim();
        if (name.Length == 0) return "Enter a name for the remote, such as \"origin\" or \"upstream\".";
        if (string.Equals(name, currentName, StringComparison.Ordinal)) return null;
        if (name.Any(char.IsWhiteSpace)) return "Remote names can't contain spaces. Try a hyphen instead.";

        var check = await Runner.RunAsync(Root, ["check-ref-format", $"refs/remotes/{name}/test"], cancellationToken: cancellationToken);
        if (!check.Success || name.Contains('/'))
            return $"\"{name}\" isn't a valid remote name. Names can't contain \"/\", \"..\", \"~\", \"^\", \":\", \"?\", \"*\", \"[\" or \"\\\".";

        var remotes = await GetRemotesAsync(cancellationToken);
        return remotes.Any(r => string.Equals(r, name, StringComparison.OrdinalIgnoreCase) && !string.Equals(r, currentName, StringComparison.Ordinal))
            ? $"A remote named \"{name}\" already exists." : null;
    }

    /// <summary>
    /// Adds a remote.
    /// </summary>
    /// <param name="name">Its name.</param>
    /// <param name="url">Its URL.</param>
    /// <param name="cancellationToken">Stops the command when cancelled.</param>
    /// <exception cref="GitCommandException">Git refused, for example because the name is taken.</exception>
    public async Task AddRemoteAsync(string name, string url, CancellationToken cancellationToken = default)
    {
        var result = await Runner.RunAsync(Root, ["remote", "add", "--", name, url.Trim()], cancellationToken: cancellationToken);
        ThrowIfFailed("remote add", result);
    }

    /// <summary>
    /// Renames a remote. Git moves its remote-tracking branches and keeps the local branches
    /// that track it pointing at it.
    /// </summary>
    /// <param name="name">Its name now.</param>
    /// <param name="newName">Its new name.</param>
    /// <param name="cancellationToken">Stops the command when cancelled.</param>
    /// <exception cref="GitCommandException">Git refused, for example because the new name is taken.</exception>
    public async Task RenameRemoteAsync(string name, string newName, CancellationToken cancellationToken = default)
    {
        var result = await Runner.RunAsync(Root, ["remote", "rename", "--", name, newName], cancellationToken: cancellationToken);
        ThrowIfFailed("remote rename", result);
    }

    /// <summary>
    /// Changes the URL a remote fetches from (and pushes to, unless it has a separate push URL).
    /// </summary>
    /// <param name="name">The remote.</param>
    /// <param name="url">The new URL.</param>
    /// <param name="cancellationToken">Stops the command when cancelled.</param>
    /// <exception cref="GitCommandException">There's no such remote.</exception>
    public async Task SetRemoteUrlAsync(string name, string url, CancellationToken cancellationToken = default)
    {
        var result = await Runner.RunAsync(Root, ["remote", "set-url", "--", name, url.Trim()], cancellationToken: cancellationToken);
        ThrowIfFailed("remote set-url", result);
    }

    /// <summary>
    /// Removes a remote, with its remote-tracking branches; local branches that tracked it stop
    /// tracking anything. Nothing on the server changes.
    /// </summary>
    /// <param name="name">The remote.</param>
    /// <param name="cancellationToken">Stops the command when cancelled.</param>
    /// <exception cref="GitCommandException">There's no such remote.</exception>
    public async Task RemoveRemoteAsync(string name, CancellationToken cancellationToken = default)
    {
        var result = await Runner.RunAsync(Root, ["remote", "remove", "--", name], cancellationToken: cancellationToken);
        ThrowIfFailed("remote remove", result);
    }

    /// <summary>
    /// Fetches from one remote, removing remote-tracking branches deleted there.
    /// </summary>
    /// <param name="name">The remote.</param>
    /// <param name="cancellationToken">Stops the command when cancelled.</param>
    /// <exception cref="GitCommandException">The fetch failed - the URL is wrong, or signing in failed.</exception>
    public async Task FetchRemoteAsync(string name, CancellationToken cancellationToken = default)
    {
        var result = await Runner.RunAsync(Root, ["fetch", "--quiet", "--prune", "--", name],
            timeout: NetworkTimeout, cancellationToken: cancellationToken);
        ThrowIfFailed("fetch", result);
    }

    /// <summary>
    /// Gets the remote the current branch belongs to: the one its upstream is on, otherwise
    /// <c>origin</c>, otherwise the only remote. Null when there's no remote, or several and the
    /// branch tracks none of them.
    /// </summary>
    /// <param name="upstream">The branch's upstream, such as <c>origin/main</c>, or null.</param>
    /// <param name="cancellationToken">Stops the command when cancelled.</param>
    /// <exception cref="GitCommandException">Git couldn't list the remotes.</exception>
    public async Task<string?> GetPreferredRemoteAsync(string? upstream, CancellationToken cancellationToken = default)
    {
        var remotes = await GetRemotesAsync(cancellationToken);
        return remotes.FirstOrDefault(r => upstream?.StartsWith(r + "/", StringComparison.Ordinal) == true)
            ?? (remotes.Contains("origin") ? "origin" : remotes.Count == 1 ? remotes[0] : null);
    }

    /// <summary>
    /// Gets a remote's URL, or null if there's no such remote.
    /// </summary>
    /// <param name="remote">The remote's name, such as <c>origin</c>.</param>
    /// <param name="cancellationToken">Stops the command when cancelled.</param>
    public async Task<string?> GetRemoteUrlAsync(string remote, CancellationToken cancellationToken = default)
    {
        var result = await Runner.RunAsync(Root, ["remote", "get-url", remote], cancellationToken: cancellationToken);
        return result.Success ? result.StdOut.Trim() : null;
    }

    /// <summary>
    /// Gets the branch a remote's HEAD points to - normally its default branch, such as
    /// <c>main</c> - or null if Git doesn't know it (the clone didn't record it).
    /// </summary>
    /// <param name="remote">The remote's name, such as <c>origin</c>.</param>
    /// <param name="cancellationToken">Stops the command when cancelled.</param>
    public async Task<string?> GetRemoteDefaultBranchAsync(string remote, CancellationToken cancellationToken = default)
    {
        var result = await Runner.RunAsync(Root, ["symbolic-ref", "--quiet", "--short", $"refs/remotes/{remote}/HEAD"],
            cancellationToken: cancellationToken);
        string reference = result.StdOut.Trim();
        return result.Success && reference.StartsWith(remote + "/", StringComparison.Ordinal)
            ? reference[(remote.Length + 1)..]
            : null;
    }

    /// <summary>
    /// Gets the files that differ between two commits, as full paths.
    /// </summary>
    /// <param name="fromCommit">The older commit.</param>
    /// <param name="toCommit">The newer commit.</param>
    /// <param name="cancellationToken">Stops the command when cancelled.</param>
    public async Task<IReadOnlyList<string>> GetChangedFilesAsync(string fromCommit, string toCommit, CancellationToken cancellationToken = default)
    {
        var result = await Runner.RunAsync(Root, ["diff", "--name-only", "-z", "--no-renames", fromCommit, toCommit],
            cancellationToken: cancellationToken);
        return result.Success
            ? result.StdOut.Split('\0', StringSplitOptions.RemoveEmptyEntries).Select(ToFullPath).ToList()
            : [];
    }

    /// <summary>
    /// Downloads new commits and branches from the remotes without changing local files.
    /// </summary>
    /// <param name="cancellationToken">Stops the command when cancelled.</param>
    /// <exception cref="GitCommandException">Git couldn't reach the remote, or was refused.</exception>
    public async Task FetchAsync(CancellationToken cancellationToken = default)
    {
        var result = await Runner.RunAsync(Root, ["fetch", "--quiet", "--all", "--prune"],
            timeout: NetworkTimeout, cancellationToken: cancellationToken);
        ThrowIfFailed("fetch", result);
    }

    /// <summary>
    /// How long a background fetch may run before it's stopped. Shorter than
    /// <see cref="NetworkTimeout"/>: nobody is waiting on it, and a stuck one blocks the next.
    /// </summary>
    public static readonly TimeSpan BackgroundFetchTimeout = TimeSpan.FromSeconds(90);

    /// <summary>
    /// Fetches in the background without ever asking for input: Git Credential Manager is told
    /// not to show its sign-in window, and SSH not to ask for a passphrase. If a remote needs
    /// either, the fetch fails instead.
    /// </summary>
    /// <param name="allRemotes">
    /// True to fetch every remote; false to fetch only the default one - the current branch's
    /// remote, else <c>origin</c>, else the only remote.
    /// </param>
    /// <param name="head">The current branch, or null when HEAD isn't on one.</param>
    /// <param name="cancellationToken">Stops the command when cancelled.</param>
    /// <returns>False if there was no remote to fetch from.</returns>
    /// <exception cref="GitCommandException">Git couldn't reach the remote, or was refused.</exception>
    public async Task<bool> FetchInBackgroundAsync(bool allRemotes, string? head, CancellationToken cancellationToken = default)
    {
        var remotes = await GetRemotesAsync(cancellationToken);
        if (remotes.Count == 0)
            return false;

        List<string> args = ["-c", "credential.interactive=never"];

        // BatchMode stops SSH from prompting for a passphrase or a new host key. Only when the
        // user hasn't chosen their own SSH program, which this would replace.
        bool customSsh = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("GIT_SSH_COMMAND"))
            || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("GIT_SSH"))
            || (await Runner.RunAsync(Root, ["config", "--get", "core.sshCommand"], cancellationToken: cancellationToken)).Success;
        if (!customSsh)
            args.AddRange(["-c", "core.sshCommand=ssh -o BatchMode=yes"]);

        args.AddRange(["fetch", "--quiet", "--prune"]);
        if (allRemotes)
        {
            args.Add("--all");
        }
        else
        {
            string? remote = null;
            if (head != null)
            {
                var configured = await Runner.RunAsync(Root, ["config", "--get", $"branch.{head}.remote"], cancellationToken: cancellationToken);
                string name = configured.StdOut.Trim();
                if (configured.Success && remotes.Contains(name))
                    remote = name;
            }
            remote ??= remotes.Contains("origin") ? "origin" : remotes.Count == 1 ? remotes[0] : null;
            if (remote == null)
                return false;
            args.Add(remote);
        }

        var result = await Runner.RunAsync(Root, args, timeout: BackgroundFetchTimeout, cancellationToken: cancellationToken);
        ThrowIfFailed("fetch", result);
        return true;
    }

    /// <summary>
    /// Brings the current branch up to date with its upstream branch.
    /// </summary>
    /// <param name="mode">
    /// Whether to merge, rebase or only fast-forward; <see cref="GitPullMode.GitConfig"/> leaves it
    /// to the user's own <c>pull.rebase</c> and <c>pull.ff</c> settings.
    /// </param>
    /// <param name="cancellationToken">Stops the command when cancelled.</param>
    /// <exception cref="GitCommandException">
    /// Git couldn't reach the remote, the branch has no upstream, the changes conflict, or the
    /// branches have diverged and couldn't be reconciled the way <paramref name="mode"/> asks.
    /// </exception>
    public async Task PullAsync(GitPullMode mode = GitPullMode.GitConfig, CancellationToken cancellationToken = default)
    {
        // --no-edit: a merge commit takes Git's default message instead of waiting for an editor.
        List<string> args = ["pull", "--quiet", "--no-edit"];
        switch (mode)
        {
            case GitPullMode.Merge:           args.Add("--no-rebase"); break;
            case GitPullMode.Rebase:          args.Add("--rebase"); break;
            case GitPullMode.FastForwardOnly: args.Add("--ff-only"); break;
        }

        var result = await Runner.RunAsync(Root, args, timeout: NetworkTimeout, cancellationToken: cancellationToken);
        if (!result.Success && mode == GitPullMode.FastForwardOnly
            && result.StdErr.Contains("Not possible to fast-forward", StringComparison.OrdinalIgnoreCase))
        {
            throw new GitCommandException("pull", result.ExitCode,
                "Your branch and its remote branch both have new commits, so it can't simply be moved forward. "
                + "To combine them, change Pull in Preferences › Source Control to Merge or Rebase, then pull again.");
        }
        ThrowIfFailed("pull", result);
    }

    /// <summary>
    /// Uploads the current branch's commits. A branch with no upstream yet is published: pushed
    /// to <c>origin</c> (or the only remote) and set to track the new remote branch.
    /// </summary>
    /// <param name="branch">The current branch, from <see cref="GetStatusAsync"/>.</param>
    /// <param name="cancellationToken">Stops the command when cancelled.</param>
    /// <returns>The remote branch pushed to, such as <c>origin/main</c>.</returns>
    /// <exception cref="GitCommandException">
    /// There's no branch to push (detached HEAD, or no commits yet), no remote to push to, Git
    /// couldn't reach the remote, or the remote has commits that need pulling first.
    /// </exception>
    public async Task<string> PushAsync(GitBranchInfo branch, CancellationToken cancellationToken = default)
    {
        if (branch.IsUnborn)
            throw new GitCommandException("push", 0, "There's nothing to push yet. Make a commit first.");
        if (branch.Head is not { } head)
            throw new GitCommandException("push", 0, "HEAD isn't on a branch, so there's no branch to push. Switch to a branch first.");

        if (branch.Upstream is { } upstream)
        {
            ThrowIfFailed("push", await Runner.RunAsync(Root, ["push", "--quiet"],
                timeout: NetworkTimeout, cancellationToken: cancellationToken));
            return upstream;
        }

        var remotes = await GetRemotesAsync(cancellationToken);
        string remote = remotes.Contains("origin") ? "origin"
            : remotes.Count == 1 ? remotes[0]
            : throw new GitCommandException("push", 0, remotes.Count == 0
                ? "This repository has no remote to push to. Add one with Git > Manage Remotes, or use Publish Branch."
                : $"The branch \"{head}\" isn't tracking a remote branch, and there are several remotes to choose from. Use Publish Branch to choose one.");

        return await PublishBranchAsync(remote, head, cancellationToken);
    }

    /// <summary>
    /// Publishes a branch: pushes it to a remote under the same name and makes the pushed
    /// branch its upstream, so later pulls and pushes know where to go.
    /// </summary>
    /// <param name="remote">The remote, such as <c>origin</c>.</param>
    /// <param name="branch">The local branch.</param>
    /// <param name="cancellationToken">Stops the command when cancelled.</param>
    /// <returns>The upstream it now tracks, such as <c>origin/feature</c>.</returns>
    /// <exception cref="GitCommandException">The push failed - signing in failed, or the server refused it.</exception>
    public async Task<string> PublishBranchAsync(string remote, string branch, CancellationToken cancellationToken = default)
    {
        ThrowIfFailed("push", await Runner.RunAsync(Root, ["push", "--quiet", "--set-upstream", remote, branch],
            timeout: NetworkTimeout, cancellationToken: cancellationToken));
        return $"{remote}/{branch}";
    }

    /// <summary>
    /// Gets a file's contents as of a commit, or as staged.
    /// </summary>
    /// <param name="revision">A commit such as <c>HEAD</c>, or an empty string for the staged version.</param>
    /// <param name="path">The file's path relative to the repository root.</param>
    /// <param name="cancellationToken">Stops the command when cancelled.</param>
    /// <returns>The file's bytes, or null if it doesn't exist in that version.</returns>
    public async Task<byte[]?> GetFileBytesAsync(string revision, string path, CancellationToken cancellationToken = default)
    {
        var (exitCode, stdOut, _) = await Runner.RunForBytesAsync(Root, ["show", $"{revision}:{path}"],
            cancellationToken: cancellationToken);
        return exitCode == 0 ? stdOut : null;
    }

    /// <summary>
    /// Sets the name and email Git records as the author of new commits.
    /// </summary>
    /// <param name="name">The author name.</param>
    /// <param name="email">The author email address.</param>
    /// <param name="global">True to set them for every repository on this computer; false for this one only.</param>
    /// <param name="cancellationToken">Stops the command when cancelled.</param>
    /// <exception cref="GitCommandException">Git couldn't save the setting.</exception>
    public async Task SetIdentityAsync(string name, string email, bool global, CancellationToken cancellationToken = default)
    {
        string scope = global ? "--global" : "--local";
        ThrowIfFailed("config", await Runner.RunAsync(Root, ["config", scope, "user.name", name], cancellationToken: cancellationToken));
        ThrowIfFailed("config", await Runner.RunAsync(Root, ["config", scope, "user.email", email], cancellationToken: cancellationToken));
    }

    #endregion

    #region Private Methods

    // Passes paths on standard input rather than the command line, so a long list can't hit the
    // Windows command-line length limit. The runner turns on literal pathspecs, so a file named
    // with * or [ isn't treated as a pattern.
    private async Task RunWithPathsAsync(string command, string[] args, IEnumerable<string> paths, CancellationToken cancellationToken)
    {
        var list = paths.Distinct(StringComparer.Ordinal).ToList();
        if (list.Count == 0) return;

        var result = await Runner.RunAsync(Root,
            [.. args, "--pathspec-from-file=-", "--pathspec-file-nul"],
            stdin: string.Join('\0', list),
            cancellationToken: cancellationToken);
        ThrowIfFailed(command, result);
    }

    private async Task<string?> GetLatestStashCommitAsync(CancellationToken cancellationToken)
    {
        var result = await Runner.RunAsync(Root, ["rev-parse", "--quiet", "--verify", "refs/stash"], cancellationToken: cancellationToken);
        return result.Success ? result.StdOut.Trim() : null;
    }

    // Stash commits made with untracked files have a third parent holding them.
    private async Task<bool> HasUntrackedCommitAsync(string commit, CancellationToken cancellationToken)
    {
        var result = await Runner.RunAsync(Root, ["rev-list", "--parents", "--max-count=1", commit], cancellationToken: cancellationToken);
        return result.Success && result.StdOut.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Length >= 4;
    }

    // A stash's index shifts when one above it is dropped, so find it again by its commit: the
    // list in the panel may be a moment old, or changed by Git in a terminal.
    private async Task<string> ResolveStashReferenceAsync(GitStash? stash, CancellationToken cancellationToken)
    {
        var stashes = await GetStashesAsync(cancellationToken);
        if (stashes.Count == 0)
            throw new GitCommandException("stash", 0, "There are no stashes.");
        if (stash == null)
            return stashes[0].Reference;
        return stashes.FirstOrDefault(s => s.CommitId == stash.CommitId)?.Reference
            ?? throw new GitCommandException("stash", 0, $"The stash \"{stash.Message}\" no longer exists. It may have been dropped or popped outside READYCode.");
    }

    private static void ThrowIfFailed(string command, GitResult result)
    {
        if (!result.Success)
            throw new GitCommandException(command, result.ExitCode, result.StdErr);
    }

    #endregion
}
