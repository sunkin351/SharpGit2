namespace SharpGit2.Managed.Tests.RevWalk;

/// <summary>
/// Pathspec filtering of a walk isn't available here, so these tests skip.
/// </summary>
public sealed class PathspecTests
{
    [Fact(Skip = "Revwalk pathspec filtering (git_revwalk_pathspec) isn't ported")]
    public void ExactFile()
    {
    }

    [Fact(Skip = "Revwalk pathspec filtering (git_revwalk_pathspec) isn't ported")]
    public void Wildcard()
    {
    }
}
