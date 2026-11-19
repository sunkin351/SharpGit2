namespace SharpGit2.Managed;

// The repository's mailmap.
public partial class GitRepository
{
    /// <summary>
    /// Loads the repository's mailmap: the <c>.mailmap</c> file of the working directory, then the blob named by
    /// <c>mailmap.blob</c> (<c>HEAD:.mailmap</c> by default in a bare repository), then the file named by
    /// <c>mailmap.file</c>, each replacing the entries of the ones before. Missing or unreadable sources are skipped.
    /// </summary>
    public GitMailmap GetMailmap() => GitMailmap.FromRepository(this);
}
