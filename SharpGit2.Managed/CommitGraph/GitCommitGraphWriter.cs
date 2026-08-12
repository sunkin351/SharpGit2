using System.Buffers;

namespace SharpGit2.Managed.CommitGraph;

internal class GitCommitGraphWriter
{
    public string ObjectsInfoDirectory;
    public GitObjectIDType OidType;
    public List<object> Commits;

    public void Dump(IBufferWriter<byte> writer)
    {
        throw new NotImplementedException();
    }


}