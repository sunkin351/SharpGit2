using SharpGit2.Managed.RefSpec;

namespace SharpGit2.Managed.Remote.Push;

public struct GitPushSpec : IComparable<GitPushSpec>
{
    public GitRefSpec RefSpec;
    /// <summary>
    /// Formerly "loid" or "LeftOid"
    /// </summary>
    public GitObjectID NewOid;
    /// <summary>
    /// Formerly "roid" or "RightOid"
    /// </summary>
    public GitObjectID OldOid;

    public int CompareTo(GitPushSpec other)
    {
        return string.Compare(this.RefSpec.Destination, other.RefSpec.Destination, StringComparison.InvariantCulture);
    }
}