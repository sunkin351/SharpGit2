using Mono.Unix.Native;

using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.Tests.ObjectDB;

/// <summary>
/// Building packs.
/// </summary>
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
    private string WorkingDirectory => this.Repository!.RepositoryPath;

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

    private sealed class CallbackStream(Action<ReadOnlySpan<byte>> write) : GitWriteStream
    {
        public override void Flush()
        {
        }

        public override void Write(byte[] buffer, int offset, int count) => write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> buffer) => write(buffer);
    }
}
