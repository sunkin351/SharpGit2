using SharpGit2.Managed.Diff;
using SharpGit2.Managed.Index;
using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed.Tests.Index;

/// <summary>
/// Tests of racy-git entries: entries whose timestamp is too close to the index's to trust the stat data.
/// </summary>
public class IndexRacyTests : SharpGit2RepositoryTestBase
{
    private readonly string workDir;

    public IndexRacyTests()
    {
        this.CreateSandbox(nameof(IndexRacyTests), null);

        this.Repository = GitRepository.InitRepository(Path.Combine(this.SandboxPath, "diff_racy"), false);
        this.workDir = this.Repository.WorkingDirectory!;
    }

    private string FilePath(string name) => Path.Combine(this.workDir, name);

    [Fact]
    public void Diff()
    {
        var repo = this.Repository!;
        string path = this.FilePath("A");

        File.WriteAllText(path, "A");

        // Put 'A' into the index
        var index = repo.Index;
        index.AddByPath("A");
        index.Write();

        Assert.Empty(GitDiff.IndexToWorkDir(repo, index));

        // Change its contents quickly, so it gets the same timestamp
        File.WriteAllText(path, "B");

        Assert.Single(GitDiff.IndexToWorkDir(repo, index));
    }

    // Sets both the access and the modification times of a file
    private static void SetTimes(string path, long seconds, uint nanoseconds)
    {
        var time = DateTime.UnixEpoch.AddSeconds(seconds).AddTicks(nanoseconds / 100);

        File.SetLastAccessTimeUtc(path, time);
        File.SetLastWriteTimeUtc(path, time);
    }

    [Fact]
    public void WriteIndexJustAfterFile()
    {
        var repo = this.Repository!;
        string path = this.FilePath("A");

        // Make sure there is a timestamp
        var index = repo.Index;
        index.Write();

        File.WriteAllText(path, "A");

        // Set the file's timestamp to one second after the index was written
        long seconds = index.Stamp.ModifiedSeconds;
        uint nanoseconds = (uint)index.Stamp.ModifiedNanoseconds;
        SetTimes(path, seconds + 1, nanoseconds);

        // Put 'A' into the index: the size is filled, as the index's timestamp doesn't match the file's
        index.AddByPath("A");
        index.Write();

        File.WriteAllText(path, "B");

        // Make the index look modified a second after the file was updated, then rewrite the file within that second
        seconds = index.Stamp.ModifiedSeconds;
        nanoseconds = (uint)index.Stamp.ModifiedNanoseconds;
        SetTimes(index.Path!, seconds + 2, nanoseconds);
        SetTimes(path, seconds + 2, nanoseconds);

        index.Read(true);

        Assert.Single(GitDiff.IndexToWorkDir(repo, index));
    }

    private void SetupRace()
    {
        var index = this.Repository!.Index;

        // Make sure there is a timestamp
        index.Write();

        File.WriteAllText(this.FilePath("A"), "A");
        index.AddByPath("A");

        File.WriteAllText(this.FilePath("A"), "B");
        index.Write();

        File.WriteAllText(this.FilePath("A"), "");

        FileSystemHelpers.p_stat(this.FilePath("A"), out var stat, true);

        Assert.True(index.TryFind("A", out int position));

        // Force a race
        index.GetEntryForUpdate(position).ModifiedTime = new GitIndexTime((int)stat.st_mtime, (uint)stat.st_mtime_nsec);
    }

    [Fact]
    public void SmudgesIndexEntryOnSave()
    {
        this.SetupRace();

        // Writing marks the entries with the timestamp of the index they were read with, so later loads of the index
        // (with its new timestamp) know that those files may not be clean.
        var index = this.Repository!.Index;
        index.Write();

        Assert.True(index.TryGetByPath("A", 0, out var entry));
        Assert.Equal(0u, entry.FileSize);
    }

    [Fact]
    public void UnchangedRacyEntryIsNotSmudged()
    {
        var index = this.Repository!.Index;
        index.Write();

        File.WriteAllText(this.FilePath("A"), "A");
        index.AddByPath("A");
        index.Write();

        // Rewritten after the index, with the same contents
        File.WriteAllText(this.FilePath("A"), "A");

        Assert.True(index.TryFind("A", out int position));
        FileSystemHelpers.p_stat(this.FilePath("A"), out var stat, true);

        // Racy, but the contents didn't change
        index.GetEntryForUpdate(position).ModifiedTime = new GitIndexTime((int)stat.st_mtime, (uint)stat.st_mtime_nsec);
        index.Write();

        Assert.True(index.TryGetByPath("A", 0, out var entry));
        Assert.Equal(1u, entry.FileSize);
    }

    [Fact]
    public void DetectsDiffOfChangeInIdenticalTimestamp()
    {
        var index = this.Repository!.Index;

        this.SetupRace();

        Assert.Single(GitDiff.IndexToWorkDir(this.Repository!, index));
    }

    private void SetupUpToDateFiles()
    {
        var index = this.Repository!.Index;

        File.WriteAllText(this.FilePath("A"), "A");

        // Put 'A' into the index
        index.AddByPath("A");
        Assert.True(index.TryGetByPath("A", 0, out var a));

        // Put 'B' into the index
        var entry = new GitIndexEntry { Path = "B", Mode = (uint)GitFileMode.Blob, Id = a.Id };
        index.Add(in entry);

        // Put 'C' into the index
        entry.Path = "C";
        index.AddFromBuffer(in entry, "hello!\n"u8);
    }

    private static void AssertUpToDate(GitIndex index, bool expected)
    {
        foreach (string path in new[] { "A", "B", "C" })
        {
            Assert.True(index.TryGetByPath(path, 0, out var entry));
            Assert.Equal(expected, (entry.ExtendedFlags & GitIndexEntryExtendedFlags.UpToDate) != 0);
        }
    }

    [Fact]
    public void AddingToIndexIsUpToDate()
    {
        this.SetupUpToDateFiles();

        var index = this.Repository!.Index;
        AssertUpToDate(index, true);

        index.Write();
    }

    [Fact]
    public void ReadingClearsUpToDateBit()
    {
        this.SetupUpToDateFiles();

        var index = this.Repository!.Index;
        index.Write();

        index.Read(true);

        AssertUpToDate(index, false);
    }

    [Fact]
    public void WritingClearsUpToDateBit()
    {
        this.SetupUpToDateFiles();

        var index = this.Repository!.Index;
        index.Write();

        // Writing clears the up-to-date flag, so the next write checks the entries for races again
        AssertUpToDate(index, false);
    }

    [Fact]
    public void ReadTreeClearsUpToDateBit()
    {
        this.SetupUpToDateFiles();

        var index = this.Repository!.Index;
        var id = index.WriteTree(this.Repository);

        index.ReadTree(this.Repository.Objects.LookupTree(in id));

        AssertUpToDate(index, false);
    }

    [Fact]
    public void ReadIndexSmudges()
    {
        // Racy entries of the index that's read are smudged, so their timestamps aren't trusted without a check.
        this.SetupRace();

        var index = this.Repository!.Index;
        var newIndex = new GitIndex();
        newIndex.ReadIndex(index);

        Assert.True(newIndex.TryGetByPath("A", 0, out var entry));
        Assert.Equal(0u, entry.FileSize);
    }

    [Fact]
    public void ReadIndexClearsUpToDateBit()
    {
        this.SetupUpToDateFiles();

        var index = this.Repository!.Index;
        var newIndex = new GitIndex();
        newIndex.ReadIndex(index);

        // The entries brought in from the other index aren't up to date
        AssertUpToDate(newIndex, false);
    }
}
