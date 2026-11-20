using System.Text;

using Mono.Unix.Native;

using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.Tests.ObjectDB;

/// <summary>
/// Alternates: object databases that share another repository's objects.
/// </summary>
public sealed class OdbAlternatesTests : SharpGit2RepositoryTestBase
{
    private static readonly string[] Paths = ["A.git", "B.git", "C.git", "D.git", "E.git", "F.git", "G.git"];
    private static readonly GitObjectID Commit = GitObjectID.Parse("a65fedf39aefe402d3bb6e24df4d4f5fe4547750", GitObjectIDType.SHA1);

    public OdbAlternatesTests()
    {
        this.CreateSandbox(nameof(OdbAlternatesTests), null);
    }

    private string P(string relative) => Path.Combine(this.SandboxPath, relative);

    private void InitLinkedRepo(string path, string alternate)
    {
        using var repo = GitRepository.InitRepository(P(path), true);

        string info = Path.Combine(repo.RepositoryPath!, "objects/info");
        Directory.CreateDirectory(info);
        File.WriteAllText(Path.Combine(info, "alternates"), Path.Combine(Path.GetFullPath(alternate, this.SandboxPath), "objects") + "\n");
    }

    [Fact]
    public void Chained()
    {
        this.InitLinkedRepo(Paths[0], Fixture("testrepo.git"));
        this.InitLinkedRepo(Paths[1], P(Paths[0]));

        // an object of testrepo.git can be found from B
        using var repo = GitRepository.Open(P(Paths[1]));
        Assert.IsType<GitCommit>(repo.Objects.Lookup(in Commit));
    }

    [Fact]
    public void LongChain()
    {
        this.InitLinkedRepo(Paths[0], Fixture("testrepo.git"));

        for (int i = 1; i < Paths.Length; i++)
        {
            this.InitLinkedRepo(Paths[i], P(Paths[i - 1]));
        }

        // the chain is too long to reach testrepo.git
        using var repo = GitRepository.Open(P(Paths[^1]));
        Assert.ThrowsAny<GitException>(() => repo.Objects.Lookup(in Commit));
    }

    [Fact]
    public void Relative()
    {
        this.InitLinkedRepo(Paths[0], Fixture("testrepo.git"));
        this.InitLinkedRepo(Paths[1], P(Paths[0]));
        this.InitLinkedRepo(Paths[2], P(Paths[1]));

        // a relative alternate path for B -> A
        File.WriteAllText(P($"{Paths[1]}/objects/info/alternates"), $"../../{Paths[0]}/objects\n");

        using (var repo = GitRepository.Open(P(Paths[1])))
        {
            Assert.IsType<GitCommit>(repo.Objects.Lookup(in Commit));
        }

        using (var repo = GitRepository.Open(P(Paths[2])))
        {
            Assert.IsType<GitCommit>(repo.Objects.Lookup(in Commit));
        }
    }
}

/// <summary>
/// Empty objects.
/// </summary>
public sealed class OdbEmptyObjectsTests : SharpGit2RepositoryTestBase
{
    private static readonly GitObjectID EmptyTree = GitObjectID.Parse("4b825dc642cb6eb9a060e54bf8d69288fbee4904", GitObjectIDType.SHA1);

    public OdbEmptyObjectsTests()
    {
        this.InitSandbox(nameof(OdbEmptyObjectsTests), null, "redundant.git");
    }

    private GitRepository Repo => this.Repository!;

    [Fact]
    public void BlobNotFound()
    {
        var id = GitObjectID.Parse("e69de29bb2d1d6434b8b29ae775ad8c2e48c5391", GitObjectIDType.SHA1);

        // the empty blob isn't built in, unlike the empty tree
        Assert.Throws<GitObjectNotFoundException>(() => this.Repo.Objects.LookupBlob(in id));

        this.Repo.ObjectDatabase.Write([], GitObjectType.Blob);
        Assert.True(File.Exists(Path.Combine(this.SandboxPath, "objects/e6/9de29bb2d1d6434b8b29ae775ad8c2e48c5391")));
    }

    [Fact]
    public void ReadTree()
    {
        var tree = this.Repo.Objects.LookupTree(in EmptyTree);

        Assert.Equal(0, tree.EntryCount);
        Assert.Null(tree.GetByName("foo"));
    }

    [Fact]
    public void ReadTreeOdb()
    {
        var obj = this.Repo.ObjectDatabase.Read(in EmptyTree);

        Assert.NotNull(obj);
        Assert.Equal(GitObjectType.Tree, obj.ObjectType);
        Assert.Equal(0, obj.ObjectData.Length);
    }
}

/// <summary>
/// Enumerating the object database (<see cref="GitObjectDatabase.Enumerate"/>). An enumeration is stopped by not asking
/// for more, so the interrupt test checks that only what was asked for is produced.
/// </summary>
public sealed class OdbForeachTests : SharpGit2RepositoryTestBase
{
    // Loose objects in testrepo.git: 61; objects in packs: 1640 (git count-objects --verbose)
    private const int TestRepoObjects = 61 + 1640;

    [Fact]
    public void Foreach()
    {
        using var repo = GitRepository.Open(Fixture("testrepo.git"));

        Assert.Equal(TestRepoObjects, repo.ObjectDatabase.Enumerate().Count());
    }

    [Fact]
    public void OnePack()
    {
        using var odb = new GitObjectDatabase(GitObjectIDType.SHA1);
        odb.AddBackend(
            GitObjectDatabase.OnePackBackend(
                Fixture("testrepo.git/objects/pack/pack-a81e489679b7d3418f9ab594bda8ceb37dd4c695.idx"),
                new GitObjectDatabasePackBackendOptions(GitObjectIDType.SHA1)),
            1);

        Assert.Equal(1628, odb.Enumerate().Count());
    }

    [Fact]
    public void InterruptForeach()
    {
        using (var repo = GitRepository.Open(Fixture("testrepo.git")))
        {
            Assert.Equal(1000, repo.ObjectDatabase.Enumerate().Take(1000).Count());
        }

        this.CreateSandbox(nameof(OdbForeachTests), null);

        using var loose = GitRepository.InitRepository(Path.Combine(this.SandboxPath, "onlyloose.git"), true);
        loose.ObjectDatabase.Write([], GitObjectType.Blob);

        Assert.Single(loose.ObjectDatabase.Enumerate().Take(1));
    }

    [Fact]
    public void FilesInObjectsDir()
    {
        // The plain fixture in either ref format (the reftable seed lacks a corrupt loose object)
        this.CreateSandbox(nameof(OdbForeachTests), null);
        this.FixtureSandbox("testrepo.git");

        File.WriteAllText(Path.Combine(this.SandboxPath, "objects/somefile"), "");

        using var repo = GitRepository.Open(this.SandboxPath);
        Assert.Equal(TestRepoObjects, repo.ObjectDatabase.Enumerate().Count());
    }
}

/// <summary>
/// Writing an object that exists already updates its file's times (the file of a loose object, or the pack), so that
/// git gc doesn't prune it while it's in use.
/// </summary>
public sealed class OdbFreshenTests : SharpGit2RepositoryTestBase
{
    private const string LooseString = "my new file\n";
    private const string LooseBlobId = "a71586c1dfe8a71c6cbf6c129f404c5642ff31bd";
    private const string LooseBlobFile = "a7/1586c1dfe8a71c6cbf6c129f404c5642ff31bd";

    private const string UniqueString = "doesnt exist in the odb yet\n";
    private const string UniqueBlobId = "78a87d0b8878c5953b9a63015ff4e22a3d898826";
    private const string UniqueBlobFile = "78/a87d0b8878c5953b9a63015ff4e22a3d898826";

    private const string LooseTreeId = "944c0f6e4dfa41595e6eb3ceecdb14f50fe18162";
    private const string LooseTreeFile = "94/4c0f6e4dfa41595e6eb3ceecdb14f50fe18162";

    private const string PackedString = "Testing a readme.txt\n";
    private const string PackedId = "6336846bd5c88d32f93ae57d846683e61ab5c530";
    private const string PackedFile = "pack-d85f5d483273108c9d8dd0e4728ccf0b2982423a.pack";

    private static readonly DateTime WayBack = DateTimeOffset.FromUnixTimeSeconds(1234567890).UtcDateTime;

    public OdbFreshenTests()
    {
        this.InitSandbox(nameof(OdbFreshenTests), null, "testrepo.git");
    }

    private GitRepository Repo => this.Repository!;

    private string ObjectPath(string file) => Path.Combine(this.SandboxPath, "objects", file);

    private (DateTime Access, DateTime Write) SetTimeWayback(string path)
    {
        File.SetLastAccessTimeUtc(path, WayBack);
        File.SetLastWriteTimeUtc(path, WayBack);
        return Times(path);
    }

    private static (DateTime Access, DateTime Write) Times(string path) => (File.GetLastAccessTimeUtc(path), File.GetLastWriteTimeUtc(path));

    private static void AssertFreshened((DateTime Access, DateTime Write) before, (DateTime Access, DateTime Write) after)
    {
        Assert.True(before.Access < after.Access);
        Assert.True(before.Write < after.Write);
    }

    [Fact]
    public void LooseBlob()
    {
        var before = this.SetTimeWayback(this.ObjectPath(LooseBlobFile));

        // the blob is freshened
        Assert.Equal(LooseBlobId, this.Repo.CreateBlob(Encoding.ASCII.GetBytes(LooseString)).ToString());

        AssertFreshened(before, Times(this.ObjectPath(LooseBlobFile)));
    }

    [FactOnUnix]
    public void ReadonlyObject()
    {
        Assert.Equal(UniqueBlobId, this.Repo.CreateBlob(Encoding.ASCII.GetBytes(UniqueString)).ToString());

        string path = this.ObjectPath(UniqueBlobFile);
        var before = this.SetTimeWayback(path);
        Assert.Equal(0, Syscall.lstat(path, out var st));
        Assert.True((st.st_mode & FilePermissions.S_IWUSR) == 0);

        Assert.Equal(UniqueBlobId, this.Repo.CreateBlob(Encoding.ASCII.GetBytes(UniqueString)).ToString());

        AssertFreshened(before, Times(path));
    }

    [Fact]
    public void LooseTree()
    {
        var expected = GitObjectID.Parse(LooseTreeId, GitObjectIDType.SHA1);
        var before = this.SetTimeWayback(this.ObjectPath(LooseTreeFile));

        var tree = this.Repo.Objects.LookupTree(in expected);
        var id = GitTree.CreateUpdated(this.Repo, tree);

        // the tree is freshened
        Assert.Equal(expected, id);
        AssertFreshened(before, Times(this.ObjectPath(LooseTreeFile)));
    }

    [Fact]
    public void TreeDuringCommit()
    {
        var tree = this.Repo.Objects.LookupTree(GitObjectID.Parse(LooseTreeId, GitObjectIDType.SHA1));
        var before = this.SetTimeWayback(this.ObjectPath(LooseTreeFile));

        var parent = this.Repo.Objects.LookupCommit(GitObjectID.Parse("a65fedf39aefe402d3bb6e24df4d4f5fe4547750", GitObjectIDType.SHA1));
        var signature = new GitSignature("Refresher", "refresher@example.com", DateTimeOffset.FromUnixTimeSeconds(1488547083));

        this.Repo.Commits.Create(signature, signature, "New commit pointing to old tree", tree, parent);

        // the tree the commit points to is freshened
        AssertFreshened(before, Times(this.ObjectPath(LooseTreeFile)));
    }

    [Fact]
    public void PackedObject()
    {
        string pack = this.ObjectPath("pack/" + PackedFile);
        var before = this.SetTimeWayback(pack);

        // the pack file is freshened
        Assert.Equal(PackedId, this.Repo.ObjectDatabase.Write(Encoding.ASCII.GetBytes(PackedString), GitObjectType.Blob).ToString());

        var after = Times(pack);
        AssertFreshened(before, after);

        // and not again right away
        before = after;
        Assert.Equal(PackedId, this.Repo.ObjectDatabase.Write(Encoding.ASCII.GetBytes(PackedString), GitObjectType.Blob).ToString());
        Assert.Equal(before, Times(pack));
    }
}

/// <summary>
/// Large objects. These write a 5 GiB object, so they run only in the slow, invasive test configurations.
/// Loose objects of 2 GiB or more aren't supported here yet either.
/// </summary>
public class OdbLargeFilesTests
{
    private const string Reason = "Invasive 5 GiB object test (GITTEST_INVASIVE_FS_SIZE/GITTEST_SLOW in libgit2); loose objects >= 2 GiB aren't supported";

    [Fact(Skip = Reason)]
    public void WriteFromMemory()
    {
    }

    [Fact(Skip = Reason)]
    public void StreamWrite()
    {
    }

    [Fact(Skip = Reason)]
    public void StreamRead()
    {
    }

    [Fact(Skip = Reason)]
    public void ReadIntoMemory()
    {
    }

    [Fact(Skip = Reason)]
    public void ReadIntoMemoryRejectedOn32Bit()
    {
    }

    [Fact(Skip = Reason)]
    public void ReadHeader()
    {
    }
}

/// <summary>
/// Prefix lookups in duplicate.git, whose loose objects and packs hold objects with colliding prefixes.
/// </summary>
public sealed class OdbMixedTests : IDisposable
{
    private readonly GitObjectDatabase odb = GitObjectDatabase.Open(SharpGit2BasicTests.Fixture("duplicate.git/objects"), GitObjectIDType.SHA1);

    public void Dispose() => this.odb.Dispose();

    private static (GitObjectID Prefix, ushort Length) Prefix(string hex)
    {
        Assert.True(GitObjectID.TryParsePrefix(hex, out var id, out ushort length, GitObjectIDType.SHA1));
        return (id, length);
    }

    [Fact]
    public void DupOid()
    {
        var full = GitObjectID.Parse("ce013625030ba8dba906f756967f9e9ca394464a", GitObjectIDType.SHA1);

        Assert.Equal(GitOdbPrefixResult.Found, this.odb.ReadPrefix(in full, 40, out _));
        Assert.Equal(GitOdbPrefixResult.Found, this.odb.ExistsPrefix(in full, 40));

        var (prefix, length) = Prefix("ce01362");
        Assert.Equal(GitOdbPrefixResult.Found, this.odb.ReadPrefix(in prefix, length, out _));
        Assert.Equal(GitOdbPrefixResult.Found, this.odb.ExistsPrefix(in prefix, length));
    }

    private void AssertAmbiguous(string hex)
    {
        var (prefix, length) = Prefix(hex);

        Assert.Equal(GitOdbPrefixResult.Ambiguous, this.odb.ReadPrefix(in prefix, length, out _));
        Assert.Equal(GitOdbPrefixResult.Ambiguous, this.odb.ExistsPrefix(in prefix, length, out _));
    }

    private void AssertUnique(string hex, bool checkExists)
    {
        var (prefix, length) = Prefix(hex);

        Assert.Equal(GitOdbPrefixResult.Found, this.odb.ReadPrefix(in prefix, length, out var obj));

        if (checkExists)
        {
            Assert.Equal(GitOdbPrefixResult.Found, this.odb.ExistsPrefix(in prefix, length, out var found));
            Assert.Equal(found, obj!.ObjectID);
        }
    }

    [Fact]
    public void DupOidPrefix0()
    {
        // ambiguous in the same pack file
        this.AssertAmbiguous("dea509d0");
        this.AssertUnique("dea509d09", true);
        this.AssertUnique("dea509d0b", false);

        // ambiguous in different pack files
        this.AssertAmbiguous("81b5bff5");
        this.AssertUnique("81b5bff5b", true);
        this.AssertUnique("81b5bff5f", false);

        // ambiguous in a pack file and loose
        this.AssertAmbiguous("0ddeaded");
        this.AssertUnique("0ddeaded9", true);
        this.AssertUnique("0ddeadede", false);
    }

    private static readonly (string Lookup, string? Expected, GitObjectType Type)[] ExpandIdTestData =
    [
        // some prefixes and their expected values
        ("dea509d0", null, GitObjectType.Any),
        ("00000000", null, GitObjectType.Any),
        ("dea509d0", null, GitObjectType.Any),
        ("dea509d09", "dea509d097ce692e167dfc6a48a7a280cc5e877e", GitObjectType.Blob),
        ("dea509d0b", "dea509d0b3cb8ee0650f6ca210bc83f4678851ba", GitObjectType.Blob),
        ("ce0136250", "ce013625030ba8dba906f756967f9e9ca394464a", GitObjectType.Blob),
        ("0ddeaded", null, GitObjectType.Any),
        ("4d5979b", "4d5979b468252190cb572ae758aca36928e8a91e", GitObjectType.Tree),
        ("0ddeaded", null, GitObjectType.Any),
        ("0ddeadede", "0ddeadede9e6d6ccddce0ee1e5749eed0485e5ea", GitObjectType.Blob),
        ("0ddeaded9", "0ddeaded9502971eefe1e41e34d0e536853ae20f", GitObjectType.Blob),
        ("f00b4e", null, GitObjectType.Any),

        // this one is too short, and ambiguous
        ("f00", null, GitObjectType.Any),

        // some full-length object ids
        ("0000000000000000000000000000000000000000", null, GitObjectType.Any),
        ("dea509d097ce692e167dfc6a48a7a280cc5e877e", "dea509d097ce692e167dfc6a48a7a280cc5e877e", GitObjectType.Blob),
        ("f00f00f00f00f00f00f00f00f00f00f00f00f00f", null, GitObjectType.Any),
        ("4d5979b468252190cb572ae758aca36928e8a91e", "4d5979b468252190cb572ae758aca36928e8a91e", GitObjectType.Tree),

        // the error of the last lookup mustn't leak when the last object is invalid
        ("0ddeadedfff", null, GitObjectType.Any),
    ];

    private static GitObjectIDExpandQuery[] SetupPrefixQuery(Func<GitObjectType, GitObjectType>? type = null) =>
        [.. ExpandIdTestData.Select(d => GitObjectIDExpandQuery.FromHex(d.Lookup, GitObjectIDType.SHA1, type?.Invoke(d.Type) ?? d.Type))];

    private GitObjectIDExpandResult[] Expand(GitObjectIDExpandQuery[] queries)
    {
        var results = new GitObjectIDExpandResult[queries.Length];
        this.odb.ExpandIDs(queries, results);
        return results;
    }

    private static void AssertFoundObjects(GitObjectIDExpandResult[] results)
    {
        for (int i = 0; i < results.Length; i++)
        {
            var (lookup, expected, type) = ExpandIdTestData[i];

            if (expected != null)
            {
                Assert.Equal(GitObjectIDExpandStatus.Found, results[i].Status);
                Assert.Equal(expected, results[i].Id.ToString());
                Assert.Equal(type, results[i].Type);
            }
            else
            {
                Assert.True(results[i].Status != GitObjectIDExpandStatus.Found, lookup);
            }
        }
    }

    [Fact]
    public void ExpandIds()
    {
        // the actual (correct) types
        AssertFoundObjects(this.Expand(SetupPrefixQuery()));

        // any type
        AssertFoundObjects(this.Expand(SetupPrefixQuery(_ => GitObjectType.Any)));

        // the completely wrong type: nothing is found
        var results = this.Expand(SetupPrefixQuery(t => t == GitObjectType.Blob ? GitObjectType.Tree : GitObjectType.Blob));
        Assert.All(results, r => Assert.NotEqual(GitObjectIDExpandStatus.Found, r.Status));
    }

    [Fact]
    public void ExpandIdsCached()
    {
        var queries = SetupPrefixQuery();

        // read the objects of the known types first
        foreach (var query in queries.Where(q => q.RequiredType != GitObjectType.Any))
        {
            Assert.Equal(GitOdbPrefixResult.Found, this.odb.ReadPrefix(query.Prefix, query.PrefixLength, out _));
        }

        AssertFoundObjects(this.Expand(queries));
    }
}

/// <summary>
/// Opening object databases.
/// </summary>
public sealed class OdbOpenTests : SharpGit2RepositoryTestBase
{
    [Fact]
    public void Exists()
    {
        this.CreateSandbox(nameof(OdbOpenTests), null);
        this.FixtureSandbox("testrepo.git");

        using var odb = GitObjectDatabase.Open(Path.Combine(this.SandboxPath, "objects"), GitObjectIDType.SHA1);

        Assert.True(odb.Exists(GitObjectID.Parse("1385f264afb75a56a5bec74243be9b367ba4ca08", GitObjectIDType.SHA1)));
        Assert.False(odb.Exists(GitObjectID.Parse("00112233445566778899aabbccddeeff00112233", GitObjectIDType.SHA1)));
    }
}

/// <summary>
/// Packed objects of testrepo.git and testrepo_256.git, opened in place, and a database with a single pack of each.
/// </summary>
public class OdbPackedTests
{
    public static TheoryData<GitObjectIDType> Types => [GitObjectIDType.SHA1, GitObjectIDType.SHA256];

    private static GitObjectDatabase OpenRepo(GitObjectIDType type) => GitObjectDatabase.Open(
        SharpGit2BasicTests.Fixture(type == GitObjectIDType.SHA1 ? "testrepo.git/objects" : "testrepo_256.git/objects"),
        type);

    private static GitObjectDatabase OpenOnePack(GitObjectIDType type)
    {
        var odb = new GitObjectDatabase(type);
        odb.AddBackend(
            GitObjectDatabase.OnePackBackend(
                SharpGit2BasicTests.Fixture(type == GitObjectIDType.SHA1
                    ? "testrepo.git/objects/pack/pack-a81e489679b7d3418f9ab594bda8ceb37dd4c695.idx"
                    : "testrepo_256.git/objects/pack/pack-e2f07f30db7e480ea84a0e64ee791b9b270067124b2609019b74f33f256f33fa.idx"),
                new GitObjectDatabasePackBackendOptions(type)),
            1);
        return odb;
    }

    private static string[] Packed(GitObjectIDType type) => type == GitObjectIDType.SHA1 ? OdbPackData.PackedObjects : OdbPackData.PackedObjects256;

    private static string[] Loose(GitObjectIDType type) => type == GitObjectIDType.SHA1 ? OdbPackData.LooseObjects : OdbPackData.LooseObjects256;

    private static string[] PackedOne(GitObjectIDType type) => type == GitObjectIDType.SHA1 ? OdbPackData.PackedObjectsOne : OdbPackData.PackedObjectsOne256;

    private static void MassRead(GitObjectDatabase odb, string[] objects, GitObjectIDType type)
    {
        foreach (string hex in objects)
        {
            var id = GitObjectID.Parse(hex, type);

            Assert.True(odb.Exists(in id), hex);
            Assert.NotNull(odb.Read(in id));
        }
    }

    private static void ReadHeaders(GitObjectDatabase odb, string[] objects, GitObjectIDType type, bool checkExists)
    {
        foreach (string hex in objects)
        {
            var id = GitObjectID.Parse(hex, type);

            if (checkExists)
            {
                Assert.True(odb.Exists(in id), hex);
            }

            var obj = odb.Read(in id);
            Assert.NotNull(obj);
            Assert.True(odb.TryReadHeader(in id, out long length, out var objectType));

            Assert.Equal(obj.ObjectData.Length, length);
            Assert.Equal(obj.ObjectType, objectType);
        }
    }

    [Theory]
    [MemberData(nameof(Types))]
    public void PackedMassRead(GitObjectIDType type)
    {
        using var odb = OpenRepo(type);
        MassRead(odb, Packed(type), type);
    }

    [Theory]
    [MemberData(nameof(Types))]
    public void PackedReadHeader0(GitObjectIDType type)
    {
        using var odb = OpenRepo(type);
        ReadHeaders(odb, Packed(type), type, false);
    }

    [Theory]
    [MemberData(nameof(Types))]
    public void PackedReadHeader1(GitObjectIDType type)
    {
        using var odb = OpenRepo(type);
        ReadHeaders(odb, Loose(type), type, true);
    }

    [Theory]
    [MemberData(nameof(Types))]
    public void PackedOneMassRead(GitObjectIDType type)
    {
        using var odb = OpenOnePack(type);
        MassRead(odb, PackedOne(type), type);
    }

    [Theory]
    [MemberData(nameof(Types))]
    public void PackedOneReadHeader0(GitObjectIDType type)
    {
        using var odb = OpenOnePack(type);
        ReadHeaders(odb, PackedOne(type), type, false);
    }
}

/// <summary>
/// Writing objects through a stream.
/// </summary>
public sealed class OdbStreamWriteTests : SharpGit2RepositoryTestBase
{
    private readonly GitOdbStream stream;

    public OdbStreamWriteTests()
    {
        this.InitSandbox(nameof(OdbStreamWriteTests), null, "testrepo.git");

        this.stream = this.Repository!.ObjectDatabase.OpenWriteStream(14, GitObjectType.Blob);
        Assert.Equal(14, this.stream.DeclaredSize);
    }

    protected override void Dispose(bool disposing)
    {
        this.stream.Dispose();
        base.Dispose(disposing);
    }

    [Fact]
    public void CanAcceptChunks()
    {
        this.stream.Write("deadbeef"u8);
        Assert.Equal(8, this.stream.ReceivedBytes);

        this.stream.Write("deadbeef"u8[..6]);
        Assert.Equal(8 + 6, this.stream.ReceivedBytes);

        this.stream.FinalizeWrite();
    }

    [Fact]
    public void CanDetectMissingBytes()
    {
        this.stream.Write("deadbeef"u8);
        Assert.Equal(8, this.stream.ReceivedBytes);

        this.stream.Write("deadbeef"u8[..4]);
        Assert.Equal(8 + 4, this.stream.ReceivedBytes);

        Assert.ThrowsAny<Exception>(() => this.stream.FinalizeWrite());
    }

    [Fact]
    public void CanDetectAdditionalBytes()
    {
        this.stream.Write("deadbeef"u8);
        Assert.Equal(8, this.stream.ReceivedBytes);

        Assert.ThrowsAny<Exception>(() => this.stream.Write("deadbeef"u8[..7]));
    }
}
