using System.Text;

using CommunityToolkit.HighPerformance.Buffers;

using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.Tests.RefTable;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.Tests.ObjectDB;

/// <summary>
/// Tests of the mempack backend.
/// </summary>
public sealed class MempackBackendTests : IDisposable
{
    private readonly GitMempackBackend backend;
    private readonly GitObjectDatabase odb;
    private readonly GitRepository repo;

    public MempackBackendTests()
    {
        this.backend = GitObjectDatabase.MempackBackend();
        this.odb = new GitObjectDatabase(GitObjectIDType.SHA1);
        this.odb.AddBackend(this.backend, 10);
        this.repo = GitRepository.WrapObjectDatabase(this.odb, repositoryOwns: true);
    }

    public void Dispose() => this.repo.Dispose();

    [Fact]
    public void WriteSucceeds()
    {
        var id = this.odb.Write("data\0"u8, GitObjectType.Blob);

        Assert.NotNull(this.odb.Read(in id));
    }

    [Fact]
    public void ReadOfMissingObjectFails()
    {
        var id = GitObjectID.Parse("f6ea0495187600e7b2288c8ac19c5886383a4633", GitObjectIDType.SHA1);

        Assert.Null(this.odb.Read(in id));
    }

    [Fact]
    public void ExistsOfMissingObjectFails()
    {
        var id = GitObjectID.Parse("f6ea0495187600e7b2288c8ac19c5886383a4633", GitObjectIDType.SHA1);

        Assert.False(this.odb.Exists(in id));
    }

    [Fact]
    public void ExistsWithExistingObjectsSucceeds()
    {
        var id = this.odb.Write("data\0"u8, GitObjectType.Blob);

        Assert.True(this.odb.Exists(in id));
    }

    [Fact]
    public void BlobCreateFromBufferSucceeds()
    {
        var id = this.repo.CreateBlob("data\0"u8);

        Assert.True(this.odb.Exists(in id));
    }

    [Fact]
    public void EmptyObjectCountSucceeds()
    {
        Assert.Equal(0, this.backend.ObjectCount);
    }

    [Fact]
    public void ObjectCountSucceeds()
    {
        this.odb.Write("data\0"u8, GitObjectType.Blob);

        Assert.Equal(1, this.backend.ObjectCount);
    }

    [Fact(Skip = "Passes a NULL backend to git_mempack_object_count; ObjectCount is a property of the backend here")]
    public void ObjectCountFails()
    {
    }

    // Reset forgets the objects, undoing the writes
    [Fact]
    public void ResetForgetsObjects()
    {
        var id = this.odb.Write("data\0"u8, GitObjectType.Blob);

        this.backend.Reset();

        Assert.Equal(0, this.backend.ObjectCount);
        Assert.False(this.odb.Exists(in id));
        Assert.Empty(this.backend);

        // and writing again works
        Assert.Equal(id, this.odb.Write("data\0"u8, GitObjectType.Blob));
        Assert.True(this.odb.Exists(in id));
        Assert.Equal([id], this.backend);
    }

    // The backend reads back exactly what was written, and writes the same object once
    [Fact]
    public void ReadsBackWhatWasWritten()
    {
        var id = this.odb.Write("some content"u8, GitObjectType.Blob);
        this.odb.Write("some content"u8, GitObjectType.Blob);

        Assert.Equal(1, this.backend.ObjectCount);
        Assert.True(this.backend.TryReadHeader(in id, out long size, out var type));
        Assert.Equal(12, size);
        Assert.Equal(GitObjectType.Blob, type);

        using var buffer = new ArrayPoolBufferWriter<byte>();
        Assert.True(this.backend.TryRead(in id, buffer, out type));
        Assert.Equal("some content"u8.ToArray(), buffer.WrittenSpan.ToArray());
    }

    // Short ids aren't supported yet; the object database skips the backend for them
    [Fact]
    public void ShortIdsAreNotSupported()
    {
        var id = this.odb.Write("data\0"u8, GitObjectType.Blob);

        Assert.Throws<NotSupportedException>(() => this.backend.ExistsPrefix(in id, 7, out _));
        Assert.Throws<NotSupportedException>(() => this.backend.TryReadPrefix(in id, 7, out _, new ArrayPoolBufferWriter<byte>(), out _));
        Assert.Throws<NotSupportedException>(() => this.backend.TryReadHeaderPrefix(in id, 7, out _, out _, out _));

        Assert.Equal(GitOdbPrefixResult.NotFound, this.odb.ExistsPrefix(in id, 7));
    }

    // Reads, writes and resets from many threads at once neither fail nor see half an object
    [Fact]
    public void ConcurrentWritesReadsAndResets()
    {
        var contents = Enumerable.Range(0, 64).Select(i => Encoding.ASCII.GetBytes($"object {i}\n")).ToArray();
        var ids = contents.Select(c => GitObjectDatabase.Hash(c, GitObjectType.Blob, GitObjectIDType.SHA1)).ToArray();

        Parallel.For(0, 2000, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i =>
        {
            int n = i % contents.Length;

            switch (i % 5)
            {
                case 0:
                case 1:
                    this.backend.Write(in ids[n], contents[n], GitObjectType.Blob);
                    break;
                case 2:
                    using (var buffer = new ArrayPoolBufferWriter<byte>())
                    {
                        if (this.backend.TryRead(in ids[n], buffer, out var type))
                        {
                            Assert.Equal(GitObjectType.Blob, type);
                            Assert.Equal(contents[n], buffer.WrittenSpan.ToArray());
                        }
                    }

                    break;
                case 3:
                    _ = this.backend.Exists(in ids[n]) && this.backend.TryReadHeader(in ids[n], out _, out _);
                    _ = this.backend.Count();
                    break;
                default:
                    if (i % 100 == 4)
                    {
                        this.backend.Reset();
                    }

                    break;
            }
        });

        foreach (var (id, content) in ids.Zip(contents))
        {
            this.backend.Write(in id, content, GitObjectType.Blob);
        }

        Assert.Equal(contents.Length, this.backend.ObjectCount);
    }
}

/// <summary>
/// The mempack's documented use, on a repository on disk. Writes go to memory, then into a pack
/// (<see cref="GitMempackBackend.Dump(GitRepository, Stream)"/>) or away (<see cref="GitMempackBackend.Reset"/>).
/// </summary>
public sealed class MempackRepositoryTests : SharpGit2RepositoryTestBase
{
    private readonly GitMempackBackend backend;

    public MempackRepositoryTests()
    {
        this.InitSandbox(nameof(MempackRepositoryTests), null, "testrepo.git");
        this.backend = GitObjectDatabase.MempackBackend();
        this.Repository.ObjectDatabase.AddBackend(this.backend, 999);
    }

    private bool OnDisk(in GitObjectID id)
    {
        using var disk = GitObjectDatabase.Open(Path.Combine(this.Repository.RepositoryPath!, "objects"), GitObjectIDType.SHA1);
        return disk.Exists(in id);
    }

    // Writes a commit on top of HEAD (a new blob in a new tree), and a blob no commit reaches
    private (GitObjectID Commit, GitObjectID Blob, GitObjectID Dangling) WriteCommit()
    {
        var repo = this.Repository;
        var head = repo.GetHead()!.Peel(GitObjectType.Commit) as GitCommit;

        var blob = repo.CreateBlob("written to memory\n"u8);
        var dangling = repo.CreateBlob("no commit reaches this\n"u8);

        var builder = new GitTree.Builder(repo, head!.GetTree());
        builder.Insert("mempack.txt", in blob, GitFileMode.Blob);
        var tree = repo.Objects.LookupTree(builder.Write());

        var signature = new GitSignature("Mempack", "mempack@example.com", DateTimeOffset.FromUnixTimeSeconds(1700000000));
        var commit = repo.Commits.Create(signature, signature, "mempack\n", tree, head);

        return (commit, blob, dangling);
    }

    [Fact]
    public void WritesGoToMemory()
    {
        var (commit, blob, dangling) = this.WriteCommit();

        // The two blobs, the tree and the commit
        Assert.Equal(4, this.backend.ObjectCount);

        foreach (var id in new[] { commit, blob, dangling })
        {
            Assert.True(this.Repository.ObjectDatabase.Exists(in id));
            Assert.False(this.OnDisk(in id));
        }
    }

    // Dump, then making the pack available and resetting, as the documentation describes
    [Fact]
    public void DumpWritesThePackOfTheCommits()
    {
        var (commit, blob, dangling) = this.WriteCommit();

        var packsBefore = Directory.GetFiles(Path.Combine(this.Repository.RepositoryPath!, "objects", "pack"), "*.idx");

        using var pack = new MemoryStream();
        this.backend.Dump(this.Repository, pack);

        var stats = new GitIndexerProgress();
        using (var writePack = this.Repository.ObjectDatabase.WritePack(null))
        {
            writePack.Append(pack.ToArray(), stats);
            writePack.Commit(stats);
        }

        this.backend.Reset();

        Assert.True(this.OnDisk(in commit));
        Assert.True(this.OnDisk(in blob));

        // No commit written to memory reaches it, so it isn't in the pack (and is gone after the reset)
        Assert.False(this.OnDisk(in dangling));
        Assert.False(this.Repository.ObjectDatabase.Exists(in dangling));

        // git accepts the pack (the fixture is deliberately broken elsewhere, so no fsck of the whole repository), and
        // reads the objects from it
        string packDirectory = Path.Combine(this.Repository.RepositoryPath, "objects", "pack");
        var newPacks = Directory.GetFiles(packDirectory, "*.idx").Except(packsBefore).ToArray();
        Assert.Single(newPacks);

        var (exitCode, packList, error) = ReftableTestHelpers.RunGit(this.Repository.RepositoryPath, "verify-pack", "-v", newPacks[0]);
        Assert.True(exitCode == 0, packList + error);

        foreach (var id in new[] { commit, blob })
        {
            Assert.Contains(id.ToString(), packList);

            (exitCode, var output, error) = ReftableTestHelpers.RunGit(this.Repository.RepositoryPath, "cat-file", "-e", id.ToString());
            Assert.True(exitCode == 0, output + error);
        }

        Assert.DoesNotContain(dangling.ToString(), packList);
    }

    // Reset without a dump: the writes are undone
    [Fact]
    public void ResetUndoesTheWrites()
    {
        var (commit, blob, _) = this.WriteCommit();

        this.backend.Reset();

        Assert.False(this.Repository.ObjectDatabase.Exists(in commit));
        Assert.False(this.Repository.ObjectDatabase.Exists(in blob));
        Assert.False(this.OnDisk(in commit));
    }

    // The thin pack holds every object in memory, and nothing they refer to
    [Fact]
    public void WriteThinPackInsertsEveryObjectInMemory()
    {
        this.WriteCommit();

        var packBuilder = new GitPackBuilder(this.Repository);
        this.backend.WriteThinPack(packBuilder);

        Assert.Equal(4, packBuilder.ObjectCount);
        Assert.Equal(4, this.backend.ObjectCount);
    }
}
