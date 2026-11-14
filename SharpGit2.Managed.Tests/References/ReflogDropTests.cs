using SharpGit2.Managed.ReferenceDB;

namespace SharpGit2.Managed.Tests.References;

/// <summary>
/// Dropping reflog entries.
/// </summary>
/// <remarks>A missing entry is a <see cref="GitReferenceNotFoundException"/>.</remarks>
public class ReflogDropTests : SharpGit2RepositoryTestBase
{
    private GitReferenceLog reflog;
    private int entryCount;

    public ReflogDropTests()
    {
        this.InitSandbox(nameof(ReflogDropTests), null, "testrepo.git");

        this.reflog = this.Repository!.ReferenceLogs.Read("HEAD");
        this.entryCount = this.reflog.Count;
    }

    [Fact]
    public void DroppingANonExistingEntryFromTheLogThrowsNotFound()
    {
        Assert.Throws<GitReferenceNotFoundException>(() => this.reflog.Drop(this.entryCount, false));

        Assert.Equal(this.entryCount, this.reflog.Count);
    }

    [Fact]
    public void CanDropAnEntry()
    {
        Assert.True(this.entryCount > 4);

        this.reflog.Drop(2, false);
        Assert.Equal(this.entryCount - 1, this.reflog.Count);
    }

    [Fact]
    public void CanDropAnEntryAndRewriteTheLogHistory()
    {
        Assert.True(this.entryCount > 4);

        var beforeCurrent = this.reflog[1];

        var beforeCurrentOldId = beforeCurrent.OldId;
        var beforeCurrentNewId = beforeCurrent.NewId;

        this.reflog.Drop(1, true);

        Assert.Equal(this.entryCount - 1, this.reflog.Count);

        var afterCurrent = this.reflog[0];

        Assert.Equal(beforeCurrentOldId, afterCurrent.OldId);
        Assert.NotEqual(beforeCurrentNewId, afterCurrent.NewId);
    }

    [Fact]
    public void CanDropTheOldestEntry()
    {
        Assert.True(this.entryCount > 2);

        this.reflog.Drop(this.entryCount - 1, false);
        Assert.Equal(this.entryCount - 1, this.reflog.Count);

        var entry = this.reflog[this.entryCount - 2];
        Assert.False(entry.OldId.IsZero);
    }

    [Fact]
    public void CanDropTheOldestEntryAndRewriteTheLogHistory()
    {
        Assert.True(this.entryCount > 2);

        this.reflog.Drop(this.entryCount - 1, true);
        Assert.Equal(this.entryCount - 1, this.reflog.Count);

        var entry = this.reflog[this.entryCount - 2];
        Assert.True(entry.OldId.IsZero);
    }

    [Fact]
    public void CanDropAllTheEntries()
    {
        Assert.True(--this.entryCount > 0);

        do
        {
            this.reflog.Drop(0, true);
        }
        while (--this.entryCount > 0);

        this.reflog.Drop(0, true);

        Assert.Empty(this.reflog);
    }

    [Fact]
    public void CanPersistDeletionOnDisk()
    {
        Assert.True(this.entryCount > 2);

        this.reflog.Drop(0, true);
        Assert.Equal(this.entryCount - 1, this.reflog.Count);
        this.reflog.Write();

        this.reflog = this.Repository!.ReferenceLogs.Read("HEAD");

        Assert.Equal(this.entryCount - 1, this.reflog.Count);
    }

    // The public view is newest first, both through the indexer and the enumeration
    [Fact]
    public void EnumerationMatchesTheIndexer()
    {
        int i = 0;
        foreach (var entry in this.reflog)
        {
            Assert.Equal(this.reflog[i].NewId, entry.NewId);
            Assert.Equal(this.reflog[i].Message, entry.Message);
            i++;
        }

        Assert.Equal(this.entryCount, i);
        Assert.Throws<ArgumentOutOfRangeException>(() => this.reflog[this.entryCount]);
        Assert.Throws<ArgumentOutOfRangeException>(() => this.reflog[-1]);
    }
}
