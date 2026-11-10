using SharpGit2.Managed.Index;

namespace SharpGit2.Managed.Tests.Index;

/// <summary>
/// Tests of conflicts in the index.
/// </summary>
public class IndexConflictsTests : SharpGit2RepositoryTestBase
{
    internal const string OneAncestorId = "1f85ca51b8e0aac893a621b61a9c2661d6aa6d81";
    internal const string OneOurId = "6aea5f295304c36144ad6e9247a291b7f8112399";
    internal const string OneTheirId = "516bd85f78061e09ccc714561d7b504672cb52da";

    internal const string TwoAncestorId = "84af62840be1b1c47b778a8a249f3ff45155038c";
    internal const string TwoOurId = "8b3f43d2402825c200f835ca1762413e386fd0b2";
    internal const string TwoTheirId = "220bd62631c8cf7a83ef39c6b94595f00517211e";

    private readonly GitIndex index;

    public IndexConflictsTests()
    {
        this.InitSandbox(nameof(IndexConflictsTests), null, "mergedrepo");
        this.index = this.Repository.Index;
    }

    private static GitObjectID Id(string id) => GitObjectID.Parse(id, GitObjectIDType.SHA1);

    private static GitIndexEntry Entry(string path, int stage, string id, uint mode = 0x81A4)
    {
        var entry = new GitIndexEntry { Path = path, Mode = mode, Id = Id(id) };
        entry.Stage = stage;
        return entry;
    }

    [Fact]
    public void Add()
    {
        Assert.Equal(8, this.index.EntryCount);

        this.index.AddConflict(
            Entry("test-one.txt", 1, OneAncestorId),
            Entry("test-one.txt", 2, OneOurId),
            Entry("test-one.txt", 0, OneTheirId));

        Assert.Equal(11, this.index.EntryCount);
    }

    [Fact]
    public void AddFixesIncorrectStage()
    {
        Assert.Equal(8, this.index.EntryCount);

        this.index.AddConflict(
            Entry("test-one.txt", 3, OneAncestorId),
            Entry("test-one.txt", 1, OneOurId),
            Entry("test-one.txt", 2, OneTheirId));

        Assert.Equal(11, this.index.EntryCount);

        Assert.True(this.index.TryGetConflict("test-one.txt", out var conflict));
        Assert.Equal(1, conflict.Ancestor!.Value.Stage);
        Assert.Equal(2, conflict.Ours!.Value.Stage);
        Assert.Equal(3, conflict.Theirs!.Value.Stage);
    }

    [Fact]
    public void AddDetectsInvalidFileMode()
    {
        Assert.Equal(8, this.index.EntryCount);

        for (int i = 0; i < 3; i++)
        {
            var entries = new[]
            {
                Entry("test-one.txt", 3, OneAncestorId),
                Entry("test-one.txt", 1, OneOurId),
                Entry("test-one.txt", 2, OneTheirId)
            };

            // Corrupt the mode of one side
            entries[i].Mode = 0xBE33E5; // 027431745

            Assert.Throws<GitIndexException>(() => this.index.AddConflict(entries[0], entries[1], entries[2]));
        }

        Assert.Equal(8, this.index.EntryCount);
    }

    [Fact]
    public void AddRemovesStageZero()
    {
        Assert.Equal(8, this.index.EntryCount);

        File.WriteAllText(Path.Combine(this.SandboxPath, "test-one.txt"), "new-file\n");
        this.index.AddByPath("test-one.txt");
        Assert.Equal(9, this.index.EntryCount);

        var ancestor = Entry("test-one.txt", 3, OneAncestorId);
        var ours = Entry("test-one.txt", 1, OneOurId);
        var theirs = Entry("test-one.txt", 2, OneTheirId);

        this.index.AddConflict(ancestor, ours, theirs);

        Assert.Equal(11, this.index.EntryCount);
        Assert.False(this.index.TryGetByPath("test-one.txt", 0, out _));

        Assert.True(this.index.TryGetConflict("test-one.txt", out var conflict));

        Assert.Equal(ancestor.Id, conflict.Ancestor!.Value.Id);
        Assert.Equal(1, conflict.Ancestor.Value.Stage);
        Assert.Equal(ours.Id, conflict.Ours!.Value.Id);
        Assert.Equal(2, conflict.Ours.Value.Stage);
        Assert.Equal(theirs.Id, conflict.Theirs!.Value.Id);
        Assert.Equal(3, conflict.Theirs.Value.Stage);
    }

    [Fact]
    public void Get()
    {
        Assert.True(this.index.TryGetConflict("conflicts-one.txt", out var conflict));

        Assert.Equal("conflicts-one.txt", conflict.Ancestor!.Value.Path);
        Assert.Equal("conflicts-one.txt", conflict.Path);
        Assert.Equal(Id(OneAncestorId), conflict.Ancestor.Value.Id);
        Assert.Equal(Id(OneOurId), conflict.Ours!.Value.Id);
        Assert.Equal(Id(OneTheirId), conflict.Theirs!.Value.Id);

        Assert.True(this.index.TryGetConflict("conflicts-two.txt", out conflict));

        Assert.Equal("conflicts-two.txt", conflict.Ancestor!.Value.Path);
        Assert.Equal(Id(TwoAncestorId), conflict.Ancestor.Value.Id);
        Assert.Equal(Id(TwoOurId), conflict.Ours!.Value.Id);
        Assert.Equal(Id(TwoTheirId), conflict.Theirs!.Value.Id);

        // Not conflicted, or not in the index
        Assert.False(this.index.TryGetConflict("one.txt", out _));
        Assert.False(this.index.TryGetConflict("missing.txt", out _));
    }

    [Fact]
    public void Iterate()
    {
        var conflicts = this.index.EnumerateConflicts().ToList();

        Assert.Equal(2, conflicts.Count);

        Assert.Equal("conflicts-one.txt", conflicts[0].Path);
        Assert.Equal(Id(OneAncestorId), conflicts[0].Ancestor!.Value.Id);
        Assert.Equal(Id(OneOurId), conflicts[0].Ours!.Value.Id);
        Assert.Equal(Id(OneTheirId), conflicts[0].Theirs!.Value.Id);

        Assert.Equal("conflicts-two.txt", conflicts[1].Path);
        Assert.Equal(Id(TwoAncestorId), conflicts[1].Ancestor!.Value.Id);
        Assert.Equal(Id(TwoOurId), conflicts[1].Ours!.Value.Id);
        Assert.Equal(Id(TwoTheirId), conflicts[1].Theirs!.Value.Id);
    }

    [Fact]
    public void IterateWhileRemoving()
    {
        // The conflict iterator works on a snapshot
        int seen = 0;

        foreach (var conflict in this.index.EnumerateConflicts())
        {
            Assert.True(this.index.RemoveConflict(conflict.Path));
            seen++;
        }

        Assert.Equal(2, seen);
        Assert.False(this.index.HasConflicts());
    }

    [Fact]
    public void Remove()
    {
        Assert.Equal(8, this.index.EntryCount);

        Assert.True(this.index.RemoveConflict("conflicts-one.txt"));
        Assert.Equal(5, this.index.EntryCount);
        Assert.DoesNotContain(this.index, e => e.Path == "conflicts-one.txt");

        Assert.True(this.index.RemoveConflict("conflicts-two.txt"));
        Assert.Equal(2, this.index.EntryCount);
        Assert.DoesNotContain(this.index, e => e.Path == "conflicts-two.txt");

        Assert.False(this.index.RemoveConflict("missing.txt"));
    }

    [Fact]
    public void MovedToReucOnAdd()
    {
        Assert.Equal(8, this.index.EntryCount);

        File.WriteAllText(Path.Combine(this.SandboxPath, "conflicts-one.txt"), "new-file\n");

        this.index.AddByPath("conflicts-one.txt");

        Assert.Equal(6, this.index.EntryCount);

        foreach (ref readonly var entry in this.index)
        {
            if (entry.Path == "conflicts-one.txt")
            {
                Assert.False(entry.IsConflict);
            }
        }

        var reuc = this.index.GetReucEntry("conflicts-one.txt");
        Assert.NotNull(reuc);
        Assert.Equal(Id(OneAncestorId), reuc.AncestorId);
        Assert.Equal(Id(OneOurId), reuc.OurId);
        Assert.Equal(Id(OneTheirId), reuc.TheirId);
    }

    [Fact]
    public void MovedToReucOnRemove()
    {
        Assert.Equal(8, this.index.EntryCount);

        File.Delete(Path.Combine(this.SandboxPath, "conflicts-one.txt"));

        this.index.RemoveByPath("conflicts-one.txt");

        Assert.Equal(5, this.index.EntryCount);
        Assert.DoesNotContain(this.index, e => e.Path == "conflicts-one.txt");
        Assert.NotNull(this.index.GetReucEntry("conflicts-one.txt"));
    }

    [Fact]
    public void RemoveAllConflicts()
    {
        Assert.Equal(8, this.index.EntryCount);
        Assert.True(this.index.HasConflicts());

        this.index.CleanupConflicts();

        Assert.False(this.index.HasConflicts());
        Assert.Equal(2, this.index.EntryCount);
        Assert.DoesNotContain(this.index, e => e.IsConflict);
    }

    [Fact]
    public void Partial()
    {
        Assert.Equal(8, this.index.EntryCount);

        var ancestor = Entry("test-one.txt", 1, OneAncestorId);

        this.index.AddConflict(ancestor, null, null);
        Assert.Equal(9, this.index.EntryCount);

        Assert.True(this.index.TryGetConflict("test-one.txt", out var conflict));
        Assert.Equal(ancestor.Id, conflict.Ancestor!.Value.Id);
        Assert.Null(conflict.Ours);
        Assert.Null(conflict.Theirs);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CaseMatters(bool ignoreCase)
    {
        const string upperCase = "DIFFERS-IN-CASE.TXT";
        const string mixedCase = "Differs-In-Case.txt";

        if (ignoreCase)
        {
            this.index.Capabilities |= GitIndexCapabilities.IgnoreCase;
        }

        this.index.AddConflict(
            Entry(upperCase, 1, OneAncestorId, (uint)GitFileMode.Blob),
            Entry(upperCase, 2, OneOurId, (uint)GitFileMode.Blob),
            Entry(upperCase, 3, OneTheirId, (uint)GitFileMode.Blob));

        this.index.AddConflict(
            Entry(mixedCase, 1, TwoAncestorId, (uint)GitFileMode.Blob),
            Entry(mixedCase, 2, TwoOurId, (uint)GitFileMode.Blob),
            Entry(mixedCase, 3, TwoTheirId, (uint)GitFileMode.Blob));

        Assert.True(this.index.TryGetConflict(upperCase, out var conflict));

        // The mixed case was added last, so when ignoring case it replaced the upper case entries.
        string correctCase = ignoreCase ? mixedCase : upperCase;

        Assert.Equal(correctCase, conflict.Ancestor!.Value.Path);
        Assert.Equal(Id(ignoreCase ? TwoAncestorId : OneAncestorId), conflict.Ancestor.Value.Id);

        Assert.Equal(correctCase, conflict.Ours!.Value.Path);
        Assert.Equal(Id(ignoreCase ? TwoOurId : OneOurId), conflict.Ours.Value.Id);

        Assert.Equal(correctCase, conflict.Theirs!.Value.Path);
        Assert.Equal(Id(ignoreCase ? TwoTheirId : OneTheirId), conflict.Theirs.Value.Id);

        Assert.True(this.index.TryGetConflict(mixedCase, out conflict));

        Assert.Equal(mixedCase, conflict.Ancestor!.Value.Path);
        Assert.Equal(Id(TwoAncestorId), conflict.Ancestor.Value.Id);

        Assert.Equal(mixedCase, conflict.Ours!.Value.Path);
        Assert.Equal(Id(TwoOurId), conflict.Ours.Value.Id);

        Assert.Equal(mixedCase, conflict.Theirs!.Value.Path);
        Assert.Equal(Id(TwoTheirId), conflict.Theirs.Value.Id);
    }

    [Fact]
    public void ConflictsAreWrittenAndReadBack()
    {
        this.index.AddConflict(
            Entry("test-one.txt", 1, OneAncestorId),
            Entry("test-one.txt", 2, OneOurId),
            Entry("test-one.txt", 3, OneTheirId));

        this.index.Write();

        var reread = GitIndex.Open(this.index.Path!);

        Assert.Equal(11, reread.EntryCount);
        Assert.True(reread.TryGetConflict("test-one.txt", out var conflict));
        Assert.Equal(Id(OneTheirId), conflict.Theirs!.Value.Id);
    }
}
