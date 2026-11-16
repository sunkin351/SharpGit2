using SharpGit2.Managed.Index;
using SharpGit2.Managed.Status;

namespace SharpGit2.Managed;

// Status: the status of the files in the working directory, the index and HEAD.
public partial class GitRepository
{
    /// <summary>
    /// The status of the files: HEAD (or <see cref="GitStatusOptions.Baseline"/>) compared with the index, and the
    /// index compared with the working directory. Enumerate the list to visit its entries.
    /// </summary>
    /// <param name="options">
    /// How to compute the status; <see langword="null"/> for the defaults of <c>git status</c>
    /// (<see cref="GitStatusOptionFlags.Defaults"/>).
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException"><see cref="GitStatusOptions.Show"/> is unknown.</exception>
    /// <exception cref="ArgumentException">
    /// <see cref="GitStatusOptionFlags.UpdateIndex"/> is combined with <see cref="GitStatusOptionFlags.NoRefresh"/>.
    /// </exception>
    /// <exception cref="GitBareRepositoryException">The repository is bare.</exception>
    public GitStatusList GetStatus(GitStatusOptions? options = null) => GitStatusList.Create(this, options);

    /// <summary>
    /// Whether <see cref="GetStatus"/> with the same options would return any entry, but faster: it stops
    /// at the first change, compares HEAD with the index before looking at the working directory, and skips rename
    /// detection and sorting.
    /// </summary>
    /// <param name="options">
    /// Like <see cref="GetStatus"/>; <see langword="null"/> for <see cref="GitStatusOptionFlags.Defaults"/>, which
    /// include ignored files. To ask "is anything uncommitted?" like an empty <c>git status --porcelain</c>, pass
    /// <see cref="GitStatusOptionFlags.IncludeUntracked"/> alone (untracked directories that hold only ignored files
    /// aren't reported, so recursing into them changes nothing here).
    /// </param>
    /// <remarks>
    /// With <see cref="GitStatusOptionFlags.UpdateIndex"/>, the whole working directory is still compared, so the
    /// index is updated like with <see cref="GetStatus"/>.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException"><see cref="GitStatusOptions.Show"/> is unknown.</exception>
    /// <exception cref="ArgumentException">
    /// <see cref="GitStatusOptionFlags.UpdateIndex"/> is combined with <see cref="GitStatusOptionFlags.NoRefresh"/>.
    /// </exception>
    /// <exception cref="GitBareRepositoryException">The repository is bare.</exception>
    public bool HasStatusEntries(GitStatusOptions? options = null) => GitStatusList.HasEntries(this, options);

    /// <summary>
    /// The status of one file. Ignored and untracked files are included, inside ignored or untracked directories too.
    /// </summary>
    /// <param name="path">The path of the file, relative to the working directory.</param>
    /// <returns>
    /// The status flags; <see cref="GitStatusFlags.NotFound"/> when no file has the path, or
    /// <see cref="GitStatusFlags.Ambiguous"/> when it matches more than one (like a directory).
    /// </returns>
    /// <exception cref="GitBareRepositoryException">The repository is bare.</exception>
    public GitStatusFlags GetFileStatus(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        bool ignoreCase = this.Index.IgnoreCase;

        var options = new GitStatusOptions
        {
            Show = GitStatusShow.IndexAndWorkDir,
            Flags = GitStatusOptionFlags.IncludeIgnored
                | GitStatusOptionFlags.RecurseIgnoredDirectories
                | GitStatusOptionFlags.IncludeUntracked
                | GitStatusOptionFlags.RecurseUntrackedDirectories
                | GitStatusOptionFlags.IncludeUnmodified
                | GitStatusOptionFlags.DisablePathSpecMatch,
            Pathspec = [path]
        };

        var list = GitStatusList.Create(this, options);

        // The status of one path.
        int count = 0;
        var result = GitStatusFlags.NotFound;
        var wildMatchFlags = ignoreCase ? WildMatch.Flags.CaseFold : 0;

        foreach (var entry in list)
        {
            count++;
            result = entry.Status;

            if (count > 1
                || (GitIndexPath.Compare(path, entry.Path, ignoreCase) != 0
                    && WildMatch.Match(path, entry.Path, wildMatchFlags) != WildMatch.Result.Match))
            {
                return GitStatusFlags.Ambiguous;
            }
        }

        return result;
    }
}
