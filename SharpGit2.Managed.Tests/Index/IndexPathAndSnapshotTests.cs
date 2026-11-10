using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

using SharpGit2.Managed.Index;
using SharpGit2.Managed.Tests.Network.Http;

namespace SharpGit2.Managed.Tests.Index;

/// <summary>
/// Tests for the design choices of the managed index: string paths that sort like git's bytes, raw bytes kept for
/// paths that aren't UTF-8, and enumeration over snapshots.
/// </summary>
public class IndexPathAndSnapshotTests : SharpGit2RepositoryTestBase
{
    [Fact]
    public void PathsSortLikeTheirUtf8Bytes()
    {
        string[] paths =
        [
            "a", "A", "a/b", "a.b", "a0", "ab", "b", "z",
            "é", "ࠀ", "퟿", "", "Ａ", "�",
            "\U0001F600", "\U00010000", "x\U0001F600", "xＡ"
        ];

        var expected = paths.OrderBy(p => Encoding.UTF8.GetBytes(p), ByteArrayComparer.Instance).ToArray();
        var actual = paths.Order(Comparer<string>.Create((x, y) => GitIndexPath.Compare(x, null, y, null, false))).ToArray();

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void IgnoreCaseOnlyFoldsAscii()
    {
        Assert.Equal(0, GitIndexPath.Compare("README", null, "readme", null, true));
        Assert.NotEqual(0, GitIndexPath.Compare("É", null, "é", null, true));

        // A case-insensitive comparison lowercases the bytes: '_' (0x5F) sorts after 'a' (0x61, after folding 'A')
        // only when folded
        Assert.True(GitIndexPath.Compare("A", null, "_", null, true) > 0);
        Assert.True(GitIndexPath.Compare("A", null, "_", null, false) < 0);
    }

    [Fact]
    public void PathsThatArentUtf8AreKeptAsIs()
    {
        this.CreateSandbox(nameof(IndexPathAndSnapshotTests), null);

        string path = Path.Combine(this.SandboxPath, "index");
        byte[] data = BuildIndexWithInvalidUtf8Path(out string lastPath);
        File.WriteAllBytes(path, data);

        var index = GitIndex.Open(path);
        ref readonly var entry = ref index[index.EntryCount - 1];

        Assert.NotEqual(lastPath, entry.Path);
        Assert.EndsWith("�", entry.Path);

        index.Write();

        Assert.Equal(data, File.ReadAllBytes(path));
    }

    [Fact]
    public void EnumerationSeesASnapshot()
    {
        var index = GitIndex.Open(Fixture("testrepo.git/index"));
        int expected = index.EntryCount;
        int seen = 0;

        foreach (ref readonly var entry in index)
        {
            if (seen == 3)
            {
                index.Clear();
            }

            Assert.NotNull(entry.Path);
            seen++;
        }

        Assert.Equal(expected, seen);
        Assert.Equal(0, index.EntryCount);
    }

    [Fact]
    public void ResortingDoesntChangeASnapshot()
    {
        var index = GitIndex.Open(Fixture("testrepo.git/index"));
        string[] before = index.Select(e => e.Path).ToArray();

        using var enumerator = index.GetEnumerator();

        index.Capabilities = GitIndexCapabilities.IgnoreCase;

        var seen = new List<string>();
        while (enumerator.MoveNext())
        {
            seen.Add(enumerator.Current.Path);
        }

        Assert.Equal(before, seen);
        Assert.NotEqual(before, index.Select(e => e.Path).ToArray());
    }

    [Theory]
    [InlineData(2, 3)]
    [InlineData(4, 4)]
    public void ExtendedFlagsAreWritten(int version, int expectedVersion)
    {
        this.InitSandbox(nameof(IndexPathAndSnapshotTests), null, "testrepo");

        var index = this.Repository.Index;
        index.Version = version;

        Assert.True(index.TryFind("COPYING", out int position));
        index.GetEntryForUpdate(position).ExtendedFlags |= GitIndexEntryExtendedFlags.SkipWorktree;

        index.Write();

        byte[] data = File.ReadAllBytes(index.Path!);
        Assert.Equal(expectedVersion, (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(4)));

        var reread = GitIndex.Open(index.Path!);
        Assert.True(reread.TryGetByPath("COPYING", 0, out var entry));
        Assert.Equal(GitIndexEntryExtendedFlags.SkipWorktree, entry.ExtendedFlags);
        Assert.True((entry.Flags & GitIndexEntryFlags.Extended) != 0);

        if (GitHttpBackendHandler.IsGitAvailable)
        {
            // "S" marks skip-worktree entries
            string output = IndexVersionTests.RunGit(this.SandboxPath, index.Path!, "ls-files", "-t", "COPYING");
            Assert.Equal("S COPYING\n", output);
        }
    }

    [Fact]
    public void ChecksumMismatchIsDetected()
    {
        this.CreateSandbox(nameof(IndexPathAndSnapshotTests), null);

        string path = Path.Combine(this.SandboxPath, "index");
        byte[] data = File.ReadAllBytes(Fixture("testrepo.git/index"));
        data[^1] ^= 0xFF;
        File.WriteAllBytes(path, data);

        var e = Assert.Throws<GitIndexException>(() => GitIndex.Open(path));
        Assert.Equal("invalid data in index - calculated checksum does not match expected", e.Message);
    }

    [Fact]
    public void ZeroChecksumIsAccepted()
    {
        // index.skipHash writes a zero checksum
        this.CreateSandbox(nameof(IndexPathAndSnapshotTests), null);

        string path = Path.Combine(this.SandboxPath, "index");
        byte[] data = File.ReadAllBytes(Fixture("testrepo.git/index"));
        data.AsSpan(data.Length - 20).Clear();
        File.WriteAllBytes(path, data);

        Assert.Equal(109, GitIndex.Open(path).EntryCount);
    }

    [Fact]
    public void UnchangedIndexIsNotReloaded()
    {
        this.InitSandbox(nameof(IndexPathAndSnapshotTests), null, "testrepo");

        var index = this.Repository.Index;
        int count = index.EntryCount;
        index.Clear();

        // Not forced: the file didn't change since it was read, so the cleared state stays
        index.Read(false);
        Assert.Equal(0, index.EntryCount);
        Assert.True(index.IsDirty);

        index.Read(true);
        Assert.Equal(count, index.EntryCount);
        Assert.False(index.IsDirty);
    }

    /// <summary>
    /// The testrepo index, with the last two bytes of the last path replaced by bytes that aren't UTF-8.
    /// The last entry stays last, so the file is still sorted.
    /// </summary>
    private static byte[] BuildIndexWithInvalidUtf8Path(out string lastPath)
    {
        byte[] data = File.ReadAllBytes(Fixture("testrepo.git/index"));
        var index = GitIndex.Open(Fixture("testrepo.git/index"));

        lastPath = index[index.EntryCount - 1].Path;
        byte[] pathBytes = [.. Encoding.UTF8.GetBytes(lastPath), 0];

        int offset = data.AsSpan().LastIndexOf(pathBytes);
        Assert.True(offset > 0);

        data[offset + pathBytes.Length - 3] = 0xFF;
        data[offset + pathBytes.Length - 2] = 0xFE;

        SHA1.HashData(data.AsSpan(0, data.Length - 20), data.AsSpan(data.Length - 20));

        return data;
    }

    private sealed class ByteArrayComparer : IComparer<byte[]>
    {
        public static readonly ByteArrayComparer Instance = new();

        public int Compare(byte[]? x, byte[]? y) => x.AsSpan().SequenceCompareTo(y);
    }
}
