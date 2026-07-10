using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.ObjectDB.Backends.Pack;

namespace SharpGit2.Managed.Tests.ObjectDB;

public class PackFileRepositoryTests : SharpGit2BasicTests
{
    [Fact]
    public void GeneralTestCase()
    {
        using var pack = GitPackFile.GetPack(
            Fixture("testrepo.git/objects/pack/pack-d85f5d483273108c9d8dd0e4728ccf0b2982423a.idx"),
            GitObjectIDType.SHA1);

        pack.Open();

        var id = GitObjectID.Parse(PackBackendRepositoryTests.PackedObjects[0]);

        Assert.Equal(GitOdbPrefixResult.Found, pack.FindEntry(in id, 40, out var entry));

        long currentPosition = entry.Offset;

        _ = pack.Unpack(ref currentPosition);
    }
}