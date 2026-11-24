using CommunityToolkit.HighPerformance.Buffers;

using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.ObjectDB.Backends.Pack;

namespace SharpGit2.Managed.Tests.ObjectDB;

public class PackFileRepositoryTests : SharpGit2BasicTests
{
    [Fact]
    public void GeneralTestCase()
    {
        using var pack = GitPackFile.GetPack(
            Fixture("testrepo.git/objects/pack/pack-a81e489679b7d3418f9ab594bda8ceb37dd4c695.idx"),
            GitObjectIDType.SHA1);

        pack.Open();

        using var destination = new ArrayPoolBufferWriter<byte>();

        foreach (var id in pack)
        {
            Assert.Equal(GitOdbPrefixResult.Found, pack.FindEntry(in id, 40, out var entry));

            _ = pack.Unpack(entry.Offset, destination);

            destination.FastClear();
        }
    }
}