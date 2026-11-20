using System.Collections.Immutable;

using CommunityToolkit.HighPerformance.Buffers;

using SharpGit2.Managed.ObjectDB;

namespace SharpGit2.Managed.Tests.ObjectDB;

/// <summary>
/// Tests of the loose object backend.
/// </summary>
public class LooseBackendTests : SharpGit2RepositoryTestBase
{
    private readonly GitObjectDatabase odb;

    public LooseBackendTests()
    {
        this.InitSandbox(nameof(LooseBackendTests), null, "testrepo.git");

        var looseBackend = GitObjectDatabase.LooseBackend(
            Path.Combine(this.SandboxPath, "objects"),
            new GitObjectDatabaseLooseBackendOptions()
            {
                ObjectIdType = GitObjectIDType.SHA1
            });

        this.odb = new GitObjectDatabase(GitObjectIDType.SHA1);

        this.odb.AddBackend(looseBackend, 0);

        this.Repository?.Dispose();
        this.Repository = GitRepository.WrapObjectDatabase(this.odb, repositoryOwns: true);
    }

    [Fact(DisplayName = "Read From Object Database")]
    public void ReadFromOdb()
    {
        using var destination = new ArrayPoolBufferWriter<byte>();

        var id = GitObjectID.Parse("1385f264afb75a56a5bec74243be9b367ba4ca08", GitObjectIDType.SHA1);
        Assert.True(this.odb.TryRead(in id, destination, out var type));

        destination.FastClear();

        id = GitObjectID.Parse("fd093bff70906175335656e6ce6ae05783708765", GitObjectIDType.SHA1);
        Assert.True(this.odb.TryRead(in id, destination, out type));
    }


    [Fact(DisplayName = "Read From Repository")]
    public void ReadFromRepository()
    {
        var id = GitObjectID.Parse("1385f264afb75a56a5bec74243be9b367ba4ca08", GitObjectIDType.SHA1);
        Assert.NotNull(this.Repository!.Objects.LookupBlob(in id));

        id = GitObjectID.Parse("fd093bff70906175335656e6ce6ae05783708765", GitObjectIDType.SHA1);
        Assert.NotNull(this.Repository!.Objects.LookupTree(in id));
    }

    public static readonly ImmutableArray<string> LooseObjects = [
        "45b983be36b73c0788dc9cbcb76cbb80fc7bb057",
        "a8233120f6ad708f843d861ce2b7228ec4e3dec6",
        "fd093bff70906175335656e6ce6ae05783708765",
        "c47800c7266a2be04c571c04d5a6614691ea99bd",
        "a71586c1dfe8a71c6cbf6c129f404c5642ff31bd",
        "8496071c1b46c854b31185ea97743be6a8774479",
        "e69de29bb2d1d6434b8b29ae775ad8c2e48c5391",
        "814889a078c031f61ed08ab5fa863aea9314344d",
        "5b5b025afb0b4c913b4c338a42934a3863bf3644",
        "1385f264afb75a56a5bec74243be9b367ba4ca08",
        "f60079018b664e4e79329a7ef9559c8d9e0378d1",
        "be3563ae3f795b2b4353bcce3a527ad0a4f7f644",
        "75057dd4114e74cca1d750d0aee1647c903cb60a",
        "fa49b077972391ad58037050f2a75f74e3671e92",
        "9fd738e8f7967c078dceed8190330fc8648ee56a",
        "1810dff58d8a660512d4832e740f692884338ccd",
        "181037049a54a1eb5fab404658a3a250b44335d7",
        "a4a7dce85cf63874e984719f4fdd239f5145052f",
        "4a202b346bb0fb0db7eff3cffeb3c70babbd2045"
    ];

    public static readonly TheoryData<string> Objects = new(LooseObjects.Select(x => new TheoryDataRow<string>(x)));
}