using System.Collections.Immutable;

namespace SharpGit2.Managed.Remote;

/// <summary>What a fetch asks the remote for, passed to <see cref="Transport.GitTransport.NegotiateFetchAsync"/>.</summary>
public struct GitFetchNegotiation
{
    /// <summary>The remote references whose objects are wanted.</summary>
    public ImmutableArray<GitRemoteHead> Refs { get; set; }

    /// <summary>The shallow commits the repository already has (from its "shallow" file).</summary>
    public GitObjectID[] ShallowRoots { get; set; }

    /// <summary>The depth of history to fetch, 0 for the full history, or <see cref="int.MaxValue"/> to make a shallow repository complete.</summary>
    public int Depth { get; set; }
}