using System.Diagnostics;
using System.Text;

using CommunityToolkit.HighPerformance.Buffers;

using Mono.Unix.Native;

using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.Tests.Network.Http;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.Tests.ObjectDB;

/// <summary>
/// Building packs.
/// </summary>
[Collection(UmaskCollection.Name)]
public class GitPackBuilderTests : SharpGit2RepositoryTestBase
{
    private readonly GitPackBuilder packBuilder;
    private readonly List<GitObjectID> commits = [];

    public GitPackBuilderTests()
    {
        this.InitSandbox(nameof(GitPackBuilderTests), null, "testrepo.git");

        this.packBuilder = new GitPackBuilder(this.Repository);
    }

    private string TargetPath => Path.GetFullPath(Path.Combine(this.SandboxPath, "..", "target.git"));

    protected override void Dispose(bool disposing)
    {
        string targetPath = this.TargetPath;

        base.Dispose(disposing);

        if (Directory.Exists(targetPath))
        {
            Directory.Delete(targetPath, true);
        }
    }

    // The packs are written into testrepo.git
    private string WorkingDirectory => this.Repository!.RepositoryPath!;

    private void SeedPackBuilder()
    {
        var walk = new GitRevWalk(this.Repository!);
        walk.Sorting(GitRevWalk.SortType.Time);
        walk.PushReference("HEAD");

        while (walk.Next(out var oid))
        {
            this.commits.Add(oid);
        }

        foreach (var oid in this.commits)
        {
            this.packBuilder.Insert(in oid, null);
        }

        foreach (var oid in this.commits)
        {
            this.packBuilder.InsertTree(in this.Repository!.Objects.LookupCommit(in oid).TreeId);
        }
    }

    private string PackPath(string extension) => Path.Combine(this.WorkingDirectory, $"pack-{this.packBuilder.Name}.{extension}");

    [Fact]
    public void CreatePack()
    {
        this.SeedPackBuilder();

        using var indexer = new GitIndexer(this.WorkingDirectory, 0, null, null);
        var stats = new GitIndexerProgress();

        using (var stream = new MemoryStream())
        {
            this.packBuilder.WriteTo(stream);
            indexer.Append(stream.ToArray(), stats);
        }

        indexer.Commit(stats);

        string path = Path.Combine(this.WorkingDirectory, $"pack-{indexer.Name}.pack");
        Assert.True(File.Exists(path));
        Assert.True(new FileInfo(path).Length > 256);
    }

    [Fact]
    public void GetName()
    {
        this.SeedPackBuilder();

        this.packBuilder.WriteTo(this.WorkingDirectory, 0, null);

        Assert.NotNull(this.packBuilder.Name);
    }

    [Fact]
    public void WriteDefaultPath()
    {
        this.SeedPackBuilder();

        this.packBuilder.WriteTo((string?)null, 0, null);

        string packDirectory = Path.Combine(this.WorkingDirectory, "objects", "pack");
        Assert.True(File.Exists(Path.Combine(packDirectory, $"pack-{this.packBuilder.Name}.idx")));
        Assert.True(File.Exists(Path.Combine(packDirectory, $"pack-{this.packBuilder.Name}.pack")));
    }

    private void AssertWritePackPermission(UnixFileMode given, UnixFileMode expected)
    {
        const UnixFileMode osMask = (UnixFileMode)0x1FF; // 0777

        this.SeedPackBuilder();

        this.packBuilder.WriteTo(this.WorkingDirectory, given, null);

        var previous = Syscall.umask((FilePermissions)0);
        Syscall.umask(previous);
        var umask = (UnixFileMode)(int)previous;

        Assert.Equal((expected & ~umask) & osMask, File.GetUnixFileMode(this.PackPath("idx")) & osMask);
        Assert.Equal((expected & ~umask) & osMask, File.GetUnixFileMode(this.PackPath("pack")) & osMask);
    }

    [FactOnUnix]
    public void PermissionsStandard() => this.AssertWritePackPermission(0, Constants.PackFileMode);

    [FactOnUnix]
    public void PermissionsReadOnly() => this.AssertWritePackPermission((UnixFileMode)0x124, (UnixFileMode)0x124); // 0444

    [FactOnUnix]
    public void PermissionsReadWrite() => this.AssertWritePackPermission((UnixFileMode)0x1B6, (UnixFileMode)0x1B6); // 0666

    [Fact(Skip = "Counting fsync calls (p_fsync__cnt) has no equivalent here")]
    public void DoesNotFsyncByDefault()
    {
    }

    [Fact(Skip = "Counting fsync calls (p_fsync__cnt) has no equivalent here")]
    public void FsyncGlobalSetting()
    {
    }

    [Fact(Skip = "Counting fsync calls (p_fsync__cnt) has no equivalent here")]
    public void FsyncRepoSetting()
    {
    }

    [Fact]
    public void ForEach()
    {
        this.SeedPackBuilder();

        using var indexer = new GitIndexer(this.WorkingDirectory, 0, null, null);
        var stats = new GitIndexerProgress();

        this.packBuilder.WriteTo(new CallbackStream(data => indexer.Append(data, stats)));

        indexer.Commit(stats);
    }

    [Fact]
    public void ForEachWithCancel()
    {
        this.SeedPackBuilder();

        using var indexer = new GitIndexer(this.WorkingDirectory, 0, null, null);
        var stats = new GitIndexerProgress();

        // The callback throws to stop the build; the exception reaches the caller
        Assert.Throws<OperationCanceledException>(() => this.packBuilder.WriteTo(new CallbackStream(data =>
        {
            indexer.Append(data, stats);

            if (stats.TotalObjects > 2)
            {
                throw new OperationCanceledException();
            }
        })));
    }

    // The keep-file check only toggles a global option, so it isn't tested here.

    [Fact]
    public void WrittenPackRoundTrips()
    {
        // Every object of the pack can be read back from an empty repository it is written into, and the object count matches
        // what was inserted.
        this.SeedPackBuilder();

        using var target = GitRepository.InitRepository(this.TargetPath, true);

        var stats = new GitIndexerProgress();
        using (var writePack = target.ObjectDatabase.WritePack(null))
        {
            this.packBuilder.WriteTo(writePack, stats);
            writePack.Commit(stats);
        }

        Assert.Equal(this.packBuilder.ObjectCount, this.packBuilder.WrittenObjects);
        Assert.Equal((uint)this.packBuilder.ObjectCount, stats.TotalObjects);

        foreach (var oid in this.commits)
        {
            var commit = target.Objects.LookupCommit(in oid);
            var tree = commit.GetTree();

            tree.Walk(GitTreeWalkMode.Pre, (_, entry) =>
            {
                Assert.True(target.ObjectDatabase.Exists(entry.ObjectId), $"Missing {entry.ObjectId}");
                return 0;
            });
        }
    }

    [Fact]
    public void EmptyObjectsRoundTrip()
    {
        // An empty blob and the empty tree still need a zlib stream in the pack (ZLibStream writes nothing for no data). The
        // indexer used to fail with "unsupported compression method".
        var emptyBlob = this.Repository!.ObjectDatabase.Write([], GitObjectType.Blob);
        var emptyTree = new GitTree.Builder(this.Repository).Write();

        this.packBuilder.Insert(in emptyBlob, null);
        this.packBuilder.Insert(in emptyTree, null);

        using var target = GitRepository.InitRepository(this.TargetPath, true);

        this.packBuilder.WriteTo(Path.Combine(target.RepositoryPath!, "objects", "pack"), 0, null);

        Assert.True(target.ObjectDatabase.TryReadHeader(in emptyBlob, out long blobSize, out var blobType));
        Assert.Equal((0L, GitObjectType.Blob), (blobSize, blobType));

        Assert.True(target.ObjectDatabase.TryReadHeader(in emptyTree, out long treeSize, out var treeType));
        Assert.Equal((0L, GitObjectType.Tree), (treeSize, treeType));
    }

    /// <summary>
    /// Writes <paramref name="count"/> versions of a text file, each a small edit of the previous one, and inserts
    /// them under <paramref name="name"/>.
    /// </summary>
    private List<GitObjectID> InsertVersions(GitPackBuilder builder, string name, int count, int seed)
    {
        var random = new Random(seed);
        var lines = Enumerable.Range(0, 200).Select(i => $"line {i}: {random.Next()}").ToList();
        var ids = new List<GitObjectID>();

        for (int version = 0; version < count; version++)
        {
            lines[random.Next(lines.Count)] = $"changed in version {version}: {random.Next()}";

            var id = this.Repository!.ObjectDatabase.Write(Encoding.UTF8.GetBytes(string.Join("\n", lines)), GitObjectType.Blob);
            builder.Insert(in id, name);
            ids.Add(id);
        }

        return ids;
    }

    private static byte[] ReadBytes(GitRepository repo, GitObjectID id)
    {
        using var buffer = new ArrayPoolBufferWriter<byte>();
        Assert.True(repo.ObjectDatabase.TryRead(in id, buffer, out _));
        return buffer.WrittenSpan.ToArray();
    }

    /// <summary>
    /// Writes the pack into an empty repository and checks every object reads back the same.
    /// </summary>
    private GitIndexerProgress WriteAndVerify(GitPackBuilder builder, IEnumerable<GitObjectID> ids)
    {
        using var target = GitRepository.InitRepository(this.TargetPath, true);

        var stats = new GitIndexerProgress();
        using (var writePack = target.ObjectDatabase.WritePack(null))
        {
            builder.WriteTo(writePack, stats);
            writePack.Commit(stats);
        }

        foreach (var id in ids)
        {
            Assert.Equal(ReadBytes(this.Repository!, id), ReadBytes(target, id));
        }

        Assert.Equal(builder.ObjectCount, builder.WrittenObjects);

        return stats;
    }

    [Fact]
    public void DeltasAreFound()
    {
        // Similar objects are stored as deltas
        var ids = this.InsertVersions(this.packBuilder, "file.txt", 30, 1);

        var stats = this.WriteAndVerify(this.packBuilder, ids);

        Assert.True(stats.TotalDeltas > 20, $"{stats.TotalDeltas} deltas");
    }

    [Fact]
    public void ZeroWindowDisablesDeltas()
    {
        this.Repository!.Config.Set("pack.window", 0);
        var builder = new GitPackBuilder(this.Repository);

        var ids = this.InsertVersions(builder, "file.txt", 10, 2);

        Assert.Equal(0u, this.WriteAndVerify(builder, ids).TotalDeltas);
    }

    [Fact]
    public void DeltasMakeThePackSmaller()
    {
        this.InsertVersions(this.packBuilder, "file.txt", 30, 3);

        this.Repository!.Config.Set("pack.window", 0);
        var withoutDeltas = new GitPackBuilder(this.Repository);
        this.InsertVersions(withoutDeltas, "file.txt", 30, 3);

        using var small = new MemoryStream();
        using var large = new MemoryStream();

        this.packBuilder.WriteTo(small);
        withoutDeltas.WriteTo(large);

        Assert.True(small.Length * 3 < large.Length, $"{small.Length} bytes with deltas, {large.Length} without");
    }

    [Fact]
    public void ParallelSearchFindsDeltas()
    {
        this.packBuilder.SetParallelism(4);

        var ids = new List<GitObjectID>();

        for (int file = 0; file < 8; file++)
        {
            ids.AddRange(this.InsertVersions(this.packBuilder, $"dir/file{file}.txt", 25, 10 + file));
        }

        var stats = this.WriteAndVerify(this.packBuilder, ids);

        Assert.True(stats.TotalDeltas > 100, $"{stats.TotalDeltas} deltas");
    }

    [Fact]
    public void PackCanBeWrittenTwice()
    {
        this.InsertVersions(this.packBuilder, "file.txt", 10, 4);

        using var first = new MemoryStream();
        using var second = new MemoryStream();

        this.packBuilder.WriteTo(first);
        this.packBuilder.WriteTo(second);

        Assert.Equal(first.ToArray(), second.ToArray());
    }

    [Fact]
    public void GitAcceptsThePack()
    {
        // git's verify-pack checks the pack (and its index) with deltas
        Assert.SkipUnless(GitHttpBackendHandler.IsGitAvailable, "git is not installed");

        this.SeedPackBuilder();
        this.InsertVersions(this.packBuilder, "file.txt", 20, 5);

        this.packBuilder.WriteTo(this.WorkingDirectory, 0, null);

        var process = Process.Start(new ProcessStartInfo("git", ["verify-pack", "-v", this.PackPath("idx")])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true
        })!;

        string output = process.StandardOutput.ReadToEnd();
        string error = process.StandardError.ReadToEnd();
        process.WaitForExit();

        Assert.True(process.ExitCode == 0, error);

        // verify-pack lists the chain lengths when there are deltas
        Assert.Contains("chain length = 1:", output);
    }

    private sealed class CallbackStream(Action<ReadOnlySpan<byte>> write) : GitWriteStream
    {
        public override void Flush()
        {
        }

        public override void Write(byte[] buffer, int offset, int count) => write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> buffer) => write(buffer);
    }
}
