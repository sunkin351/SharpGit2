using System.Collections.Immutable;

namespace SharpGit2.Managed.Remote;

public struct GitFetchNegotiation
{
    public ImmutableArray<GitRemoteHead> Refs { get; set; }

    public GitObjectID[] ShallowRoots { get; set; }

    public int Depth { get; set; }
}