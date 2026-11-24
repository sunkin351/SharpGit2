using CommunityToolkit.HighPerformance.Buffers;

using SharpGit2.Attributes;

namespace SharpGit2.Filter;

internal sealed class GitFilterSession
{
    public GitFilterOptions Options;
    public GitAttributeSession AttributeSession;
    public ArrayPoolBufferWriter<byte> TempBuffer;
}