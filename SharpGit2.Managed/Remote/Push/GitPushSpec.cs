using SharpGit2.Managed.RefSpec;

namespace SharpGit2.Managed.Remote.Push;

public struct GitPushSpec
{
    public GitRefSpec RefSpec;
    public GitObjectID LeftOid;
    public GitObjectID RightOid;
}