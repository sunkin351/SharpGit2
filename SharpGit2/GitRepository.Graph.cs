namespace SharpGit2.Managed;

// Graph queries (public API)
public sealed partial class GitRepository
{
    /// <summary>
    /// Whether <paramref name="commit"/> is a descendant of <paramref name="ancestor"/>. A commit is not its own
    /// descendant.
    /// </summary>
    public bool IsDescendantOf(in GitObjectID commit, in GitObjectID ancestor)
    {
        return GitGraph.IsDescendantOf(this, in commit, in ancestor);
    }

    /// <summary>
    /// Whether <paramref name="commit"/> is reachable from (an ancestor of, or one of) any of
    /// <paramref name="descendants"/>.
    /// </summary>
    public bool IsReachableFromAny(in GitObjectID commit, ReadOnlySpan<GitObjectID> descendants)
    {
        return GitGraph.IsReachableFromAny(this, in commit, descendants);
    }

    /// <summary>
    /// The number of commits <paramref name="local"/> has that <paramref name="upstream"/> doesn't
    /// (<paramref name="ahead"/>), and the other way around (<paramref name="behind"/>).
    /// </summary>
    public void GetAheadBehind(in GitObjectID local, in GitObjectID upstream, out int ahead, out int behind)
    {
        GitGraph.GetAheadBehind(this, in local, in upstream, out ahead, out behind);
    }
}
