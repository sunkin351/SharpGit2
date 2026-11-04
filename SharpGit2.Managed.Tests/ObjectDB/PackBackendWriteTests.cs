using System.Buffers;
using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;

using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.ObjectDB.Backends.Pack;

namespace SharpGit2.Managed.Tests.ObjectDB;

/// <summary>
/// Writing through the pack backend: packs that are received, and the multi-pack-index.
/// </summary>
public sealed class PackBackendWriteTests : SharpGit2RepositoryTestBase
{
    private readonly string objectsDirectory;
    private readonly string packDirectory;
    private readonly List<IGitObjectDatabaseBackend> backends = [];

    public PackBackendWriteTests()
    {
        this.objectsDirectory = Directory.CreateTempSubdirectory("SharpGit2-PackWrite-").FullName;
        this.packDirectory = Path.Combine(this.objectsDirectory, "pack");
        Directory.CreateDirectory(this.packDirectory);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            foreach (var backend in this.backends)
            {
                backend.Dispose();
            }

            try
            {
                foreach (string file in Directory.EnumerateFiles(this.objectsDirectory, "*", SearchOption.AllDirectories))
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                }

                Directory.Delete(this.objectsDirectory, true);
            }
            catch (DirectoryNotFoundException)
            {
            }
        }

        base.Dispose(disposing);
    }

    private IGitObjectDatabaseBackend OpenBackend()
    {
        var backend = GitObjectDatabase.PackBackend(this.objectsDirectory, new GitObjectDatabasePackBackendOptions(GitObjectIDType.SHA1));
        this.backends.Add(backend);
        return backend;
    }

    // Copies the packs of the test repository, but not their multi-pack-index.
    private string[] CopyFixturePacks()
    {
        foreach (string file in Directory.EnumerateFiles(Fixture("testrepo.git/objects/pack"), "pack-*"))
        {
            File.Copy(file, Path.Combine(this.packDirectory, Path.GetFileName(file)));
        }

        return Directory.EnumerateFiles(this.packDirectory, "*.idx")
            .Select(x => Path.GetFileNameWithoutExtension(x))
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    private static byte[] BuildBlobPack(byte[] data)
    {
        using var pack = new MemoryStream();

        pack.Write("PACK"u8);
        pack.Write(BitConverter.GetBytes(BinaryPrimitives.ReverseEndianness(2u)));
        pack.Write(BitConverter.GetBytes(BinaryPrimitives.ReverseEndianness(1u)));

        long size = data.Length;
        byte first = (byte)(((int)GitObjectType.Blob << 4) | (int)(size & 0x0f));
        size >>= 4;
        if (size > 0)
        {
            first |= 0x80;
        }

        pack.WriteByte(first);
        while (size > 0)
        {
            byte next = (byte)(size & 0x7f);
            size >>= 7;
            pack.WriteByte(size > 0 ? (byte)(next | 0x80) : next);
        }

        using (var compressor = new ZLibStream(pack, CompressionLevel.Optimal, leaveOpen: true))
        {
            compressor.Write(data);
        }

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        hash.AppendData(pack.ToArray());
        pack.Write(hash.GetHashAndReset());

        return pack.ToArray();
    }

    private static HashSet<string> MidxPackNames(string midxPath)
    {
        using var midx = new GitMultiPackIndexFile(midxPath, GitObjectIDType.SHA1);
        return [.. midx.PackFileNames];
    }

    [Fact(DisplayName = "A backend of a single pack has no folder to write to, and says so")]
    public void BackendWithoutFolderCannotWrite()
    {
        string[] names = this.CopyFixturePacks();

        using var backend = GitObjectDatabase.OnePackBackend(
            Path.Combine(this.packDirectory, names[0] + ".idx"),
            new GitObjectDatabasePackBackendOptions(GitObjectIDType.SHA1));

        Assert.Equal(0, (int)(backend.SupportedOperations & (GitOdbBackendSupportedOperations.WritePack | GitOdbBackendSupportedOperations.WriteMultiPackIndex | GitOdbBackendSupportedOperations.Refresh)));

        using var database = new GitObjectDatabase(GitObjectIDType.SHA1);

        Assert.Throws<NotSupportedException>(() => backend.WritePack(database, null));
        Assert.Throws<NotSupportedException>(() => backend.WriteMultiPackIndex());

        // And refreshing it is a no-op, which the database relies on
        backend.Refresh();
    }

    [Fact(DisplayName = "A pack that was received is visible to the backend that received it")]
    public void ReceivedPackIsVisible()
    {
        this.CopyFixturePacks();

        byte[] data = "a blob which is in no other pack"u8.ToArray();
        var id = GitObjectDatabase.Hash(data, GitObjectType.Blob, GitObjectIDType.SHA1);

        var backend = this.OpenBackend();
        Assert.False(backend.Exists(in id));

        using var database = new GitObjectDatabase(GitObjectIDType.SHA1);
        using (var writer = backend.WritePack(database, null))
        {
            var stats = new GitIndexerProgress();
            writer.Append(BuildBlobPack(data), stats);
            writer.Commit(stats);
        }

        // No refresh in between: the backend is expected to know about its own pack
        Assert.True(backend.Exists(in id));

        var buffer = new ArrayBufferWriter<byte>();
        Assert.True(backend.TryRead(in id, buffer, out var type));
        Assert.Equal(GitObjectType.Blob, type);
        Assert.Equal(data, buffer.WrittenSpan.ToArray());
    }

    [Fact(DisplayName = "The multi-pack-index includes packs that appeared since the last refresh")]
    public void MultiPackIndexIncludesNewPacks()
    {
        string[] names = this.CopyFixturePacks();

        // Opened without the last pack, which then shows up
        string late = names[^1];
        string stash = Directory.CreateTempSubdirectory("SharpGit2-PackWrite-Stash-").FullName;
        try
        {
            foreach (string extension in new[] { ".pack", ".idx" })
            {
                File.Move(Path.Combine(this.packDirectory, late + extension), Path.Combine(stash, late + extension));
            }

            var backend = this.OpenBackend();

            foreach (string extension in new[] { ".pack", ".idx" })
            {
                File.Move(Path.Combine(stash, late + extension), Path.Combine(this.packDirectory, late + extension));
            }

            backend.WriteMultiPackIndex();
        }
        finally
        {
            Directory.Delete(stash, true);
        }

        var listed = MidxPackNames(Path.Combine(this.packDirectory, "multi-pack-index"));

        Assert.Equal(names.Select(x => x + ".idx").Order(StringComparer.Ordinal), listed.Order(StringComparer.Ordinal));
    }

    [FactOnUnix(DisplayName = "The multi-pack-index does not include packs that were removed since the last refresh")]
    public void MultiPackIndexLeavesOutRemovedPacks()
    {
        string[] names = this.CopyFixturePacks();
        Assert.True(names.Length > 1);

        var backend = this.OpenBackend();

        string removed = names[0];
        File.Delete(Path.Combine(this.packDirectory, removed + ".idx"));
        File.Delete(Path.Combine(this.packDirectory, removed + ".pack"));

        backend.WriteMultiPackIndex();

        var listed = MidxPackNames(Path.Combine(this.packDirectory, "multi-pack-index"));

        Assert.Equal(names.Skip(1).Select(x => x + ".idx").Order(StringComparer.Ordinal), listed.Order(StringComparer.Ordinal));
    }

    // Copies everything, including the multi-pack-index that lists the packs.
    private string[] CopyFixtureWithMultiPackIndex()
    {
        foreach (string file in Directory.EnumerateFiles(Fixture("testrepo.git/objects/pack")))
        {
            File.Copy(file, Path.Combine(this.packDirectory, Path.GetFileName(file)));
        }

        Assert.True(File.Exists(Path.Combine(this.packDirectory, "multi-pack-index")));

        return Directory.EnumerateFiles(this.packDirectory, "*.idx")
            .Select(x => Path.GetFileNameWithoutExtension(x))
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    private HashSet<GitObjectID> ObjectsOf(string packName)
    {
        using var single = GitObjectDatabase.OnePackBackend(
            Path.Combine(this.packDirectory, packName + ".idx"),
            new GitObjectDatabasePackBackendOptions(GitObjectIDType.SHA1));

        return [.. single];
    }

    [FactOnUnix(DisplayName = "A multi-pack-index is dropped when one of its packs disappears")]
    public void MultiPackIndexIsDroppedWhenAPackDisappears()
    {
        string[] names = this.CopyFixtureWithMultiPackIndex();
        Assert.True(names.Length > 1);

        string removed = names[0];
        var gone = this.ObjectsOf(removed);
        foreach (string other in names.Skip(1))
        {
            gone.ExceptWith(this.ObjectsOf(other));
        }

        var kept = names.Skip(1).SelectMany(this.ObjectsOf).ToHashSet();
        Assert.NotEmpty(gone);
        Assert.NotEmpty(kept);

        var backend = this.OpenBackend();

        foreach (var id in gone.Concat(kept))
        {
            Assert.True(backend.Exists(in id));
        }

        File.Delete(Path.Combine(this.packDirectory, removed + ".idx"));
        File.Delete(Path.Combine(this.packDirectory, removed + ".pack"));
        backend.Refresh();

        foreach (var id in gone)
        {
            Assert.False(backend.Exists(in id));
        }

        // The packs that are left were in the index, and are still served without it
        foreach (var id in kept)
        {
            Assert.True(backend.Exists(in id));

            var buffer = new ArrayBufferWriter<byte>();
            Assert.True(backend.TryRead(in id, buffer, out _));
        }

        Assert.DoesNotContain(backend, id => gone.Contains(id));
        Assert.Equal(kept.Count, backend.Count());

        // The index on disk still lists the pack that is gone, so a new one is written from what is left.
        backend.WriteMultiPackIndex();

        var listed = MidxPackNames(Path.Combine(this.packDirectory, "multi-pack-index"));
        Assert.Equal(names.Skip(1).Select(x => x + ".idx").Order(StringComparer.Ordinal), listed.Order(StringComparer.Ordinal));

        foreach (var id in kept)
        {
            Assert.True(backend.Exists(in id));
        }

        foreach (var id in gone)
        {
            Assert.False(backend.Exists(in id));
        }
    }

    [FactOnUnix(DisplayName = "Reads that hit a pack which disappeared find the objects in the remaining packs")]
    public void ReadsRecoverWhenAMultiPackIndexPackDisappears()
    {
        string[] names = this.CopyFixtureWithMultiPackIndex();

        var all = names.SelectMany(this.ObjectsOf).ToHashSet();
        var backend = this.OpenBackend();

        // Not refreshed after the removal: the first read finds out
        string removed = names[0];
        var onlyInRemoved = this.ObjectsOf(removed);
        foreach (string other in names.Skip(1))
        {
            onlyInRemoved.ExceptWith(this.ObjectsOf(other));
        }

        File.Delete(Path.Combine(this.packDirectory, removed + ".idx"));
        File.Delete(Path.Combine(this.packDirectory, removed + ".pack"));

        foreach (var id in all.Except(onlyInRemoved))
        {
            var buffer = new ArrayBufferWriter<byte>();
            Assert.True(backend.TryRead(in id, buffer, out _), $"{id} should still be found");
        }
    }
}
