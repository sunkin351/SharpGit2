using SharpGit2.Managed.ObjectDB.Backends.Pack;

namespace SharpGit2.Managed.Tests.ObjectDB;

/// <summary>
/// Offsets are read from the pack and its index, so they must be validated before they are used to read the mapping.
/// </summary>
public sealed class PackFileBoundsTests : SharpGit2BasicTests
{
    private static string IndexPath()
    {
        return Directory.EnumerateFiles(Fixture("testrepo.git/objects/pack"), "*.idx").Order(StringComparer.Ordinal).First();
    }

    // Not taken from the shared pack cache, so freeing it can't affect other tests.
    private static GitPackFile OpenPack()
    {
        return new GitPackFile(IndexPath(), GitObjectIDType.SHA1);
    }

    [Theory(DisplayName = "UnpackHeader rejects offsets outside of the pack")]
    [InlineData(-1L)]
    [InlineData(long.MinValue)]
    [InlineData(long.MaxValue)]
    public void UnpackHeaderRejectsOutOfBoundsOffsets(long offset)
    {
        var pack = OpenPack();

        try
        {
            pack.Open();

            long position = offset;
            Assert.Throws<GitObjectDatabaseException>(() => pack.UnpackHeader(ref position));

            // The size of the pack is its first valid offset past the end.
            long length = new FileInfo(pack.PackName).Length;
            position = length;
            Assert.Throws<GitObjectDatabaseException>(() => pack.UnpackHeader(ref position));
        }
        finally
        {
            pack.Free(false);
        }
    }

    [Theory(DisplayName = "OpenStream rejects offsets outside of the pack")]
    [InlineData(-1L)]
    [InlineData(long.MaxValue)]
    public void OpenStreamRejectsOutOfBoundsOffsets(long offset)
    {
        var pack = OpenPack();

        try
        {
            Assert.Throws<GitObjectDatabaseException>(() => pack.OpenStream(offset));
        }
        finally
        {
            pack.Free(false);
        }
    }

    [Fact(DisplayName = "A freed pack is not mapped again")]
    public void FreedPackStaysClosed()
    {
        var pack = OpenPack();
        pack.Open();
        pack.Free(false);

        Assert.Throws<ObjectDisposedException>(() => pack.Open());
        Assert.Throws<ObjectDisposedException>(() => pack.OpenStream(12));
        Assert.Throws<ObjectDisposedException>(() => pack.GetEnumerator().MoveNext());
    }
}
