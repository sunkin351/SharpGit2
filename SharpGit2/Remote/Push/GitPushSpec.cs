using SharpGit2.Managed.RefSpec;

namespace SharpGit2.Managed.Remote.Push;

/// <summary>
/// One reference to push: the refspec, plus the local and remote object IDs once they are known.
/// </summary>
public struct GitPushSpec : IComparable<GitPushSpec>
{
    /// <summary>The refspec: the local reference (source) and the remote reference (destination).</summary>
    public GitRefSpec RefSpec;

    /// <summary>
    /// What the remote reference will point to; zero to delete it. Formerly "loid" or "LeftOid".
    /// </summary>
    public GitObjectID NewOid;

    /// <summary>
    /// What the remote reference points to now; zero when it does not exist. Formerly "roid" or "RightOid".
    /// </summary>
    public GitObjectID OldOid;

    /// <summary>
    /// Orders by destination reference name, ordinally.
    /// </summary>
    public readonly int CompareTo(GitPushSpec other)
    {
        return string.CompareOrdinal(this.RefSpec.Destination, other.RefSpec.Destination);
    }
}
