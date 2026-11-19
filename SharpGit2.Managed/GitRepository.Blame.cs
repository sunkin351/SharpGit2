using SharpGit2.Managed.Blame;

namespace SharpGit2.Managed;

public partial class GitRepository
{
    /// <summary>
    /// Which commit last changed each line of a file, walking the history back from
    /// <see cref="GitBlameOptions.NewestCommit"/> (HEAD by default) and following renames.
    /// </summary>
    /// <param name="path">The path of the file, relative to the repository's root.</param>
    /// <param name="options">The options, or null for the defaults.</param>
    /// <exception cref="ArgumentOutOfRangeException">The line range is outside of the file.</exception>
    public GitBlame BlameFile(string path, GitBlameOptions? options = null) => GitBlame.File(this, path, options);
}
