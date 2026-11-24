using SharpGit2.Managed.Checkout;
using SharpGit2.Managed.Index;

namespace SharpGit2.Managed.Tests.Index;

/// <summary>
/// Tests of the resolve-undo (REUC) extension of the index.
/// </summary>
public class IndexReucTests : SharpGit2RepositoryTestBase
{
    private static readonly GitObjectID OneAncestor = GitObjectID.Parse("478871385b9cd03908c5383acfd568bef023c6b3");
    private static readonly GitObjectID OneOur = GitObjectID.Parse("4458b8bc9e72b6c8755ae456f60e9844d0538d8c");
    private static readonly GitObjectID OneTheir = GitObjectID.Parse("8b72416545c7e761b64cecad4f1686eae4078aa8");

    private static readonly GitObjectID TwoAncestor = GitObjectID.Parse("9d81f82fccc7dcd7de7a1ffead1815294c2e092c");
    private static readonly GitObjectID TwoOur = GitObjectID.Parse("8f3c06cff9a83757cec40c80bc9bf31a2582bde9");
    private static readonly GitObjectID TwoTheir = GitObjectID.Parse("887b153b165d32409c70163e0f734c090f12f673");

    private const uint Blob = 0x81A4; // 0100644

    private readonly GitIndex index;

    public IndexReucTests()
    {
        this.InitSandbox(nameof(IndexReucTests), null, "mergedrepo");
        this.index = this.Repository.Index;
    }

    private static void AssertEntry(
        GitIndexReucEntry? reuc,
        string path,
        in GitObjectID ancestor,
        in GitObjectID our,
        in GitObjectID their,
        uint ancestorMode = Blob)
    {
        Assert.NotNull(reuc);
        Assert.Equal(path, reuc.Path);
        Assert.Equal(ancestorMode, reuc.AncestorMode);
        Assert.Equal(Blob, reuc.OurMode);
        Assert.Equal(Blob, reuc.TheirMode);
        Assert.Equal(ancestor, reuc.AncestorId);
        Assert.Equal(our, reuc.OurId);
        Assert.Equal(their, reuc.TheirId);
    }

    [Fact]
    public void Add()
    {
        this.index.AddReuc("newfile.txt", Blob, OneAncestor, Blob, OneOur, Blob, OneTheir);

        AssertEntry(this.index.GetReucEntry("newfile.txt"), "newfile.txt", OneAncestor, OneOur, OneTheir);

        this.index.Write();
    }

    [Fact]
    public void AddNoAncestor()
    {
        this.index.AddReuc("newfile.txt", 0, default, Blob, OneOur, Blob, OneTheir);

        AssertEntry(this.index.GetReucEntry("newfile.txt"), "newfile.txt", default, OneOur, OneTheir, ancestorMode: 0);

        this.index.Write();
    }

    [Fact]
    public void ReadByPath()
    {
        Assert.Equal(2, this.index.ReucEntryCount);

        AssertEntry(this.index.GetReucEntry("two.txt"), "two.txt", TwoAncestor, TwoOur, TwoTheir);
        AssertEntry(this.index.GetReucEntry("one.txt"), "one.txt", OneAncestor, OneOur, OneTheir);
    }

    [Fact]
    public void IgnoreCase()
    {
        var caps = this.index.Capabilities;

        this.index.Capabilities = caps & ~GitIndexCapabilities.IgnoreCase;
        Assert.Null(this.index.GetReucEntry("TWO.txt"));

        this.index.Capabilities = caps | GitIndexCapabilities.IgnoreCase;
        Assert.Equal(2, this.index.ReucEntryCount);

        AssertEntry(this.index.GetReucEntry("TWO.txt"), "two.txt", TwoAncestor, TwoOur, TwoTheir);
    }

    [Fact]
    public void ReadByIndex()
    {
        Assert.Equal(2, this.index.ReucEntryCount);

        AssertEntry(this.index.GetReucEntry(0), "one.txt", OneAncestor, OneOur, OneTheir);
        AssertEntry(this.index.GetReucEntry(1), "two.txt", TwoAncestor, TwoOur, TwoTheir);
    }

    [Fact]
    public void UpdatesExisting()
    {
        this.index.Clear();

        this.index.Capabilities |= GitIndexCapabilities.IgnoreCase;

        this.index.AddReuc("two.txt", Blob, TwoAncestor, Blob, TwoOur, Blob, TwoTheir);
        this.index.AddReuc("TWO.txt", Blob, TwoOur, Blob, TwoTheir, Blob, TwoAncestor);

        Assert.Equal(1, this.index.ReucEntryCount);

        AssertEntry(this.index.GetReucEntry(0), "TWO.txt", TwoOur, TwoTheir, TwoAncestor);
    }

    [Fact]
    public void Remove()
    {
        Assert.Equal(2, this.index.ReucEntryCount);

        this.index.RemoveReuc(0);
        Assert.Throws<ArgumentOutOfRangeException>(() => this.index.RemoveReuc(1));

        Assert.Equal(1, this.index.ReucEntryCount);

        AssertEntry(this.index.GetReucEntry(0), "two.txt", TwoAncestor, TwoOur, TwoTheir);
    }

    [Fact]
    public void Write()
    {
        this.index.Clear();

        // Write the entries out of order, so that their sorting is checked
        this.index.AddReuc("two.txt", Blob, TwoAncestor, Blob, TwoOur, Blob, TwoTheir);
        this.index.AddReuc("one.txt", Blob, OneAncestor, Blob, OneOur, Blob, OneTheir);

        this.index.Write();
        Assert.Equal(2, this.index.ReucEntryCount);

        // ensure sort order was round-tripped correct
        Assert.Equal("one.txt", this.index.GetReucEntry(0).Path);
        Assert.Equal("two.txt", this.index.GetReucEntry(1).Path);
    }

    [Fact]
    public void WriteRoundTripsThroughTheFile()
    {
        byte[] original = File.ReadAllBytes(this.index.Path!);

        this.index.AddReuc("newfile.txt", 0, default, Blob, OneOur, Blob, OneTheir);
        this.index.Write();
        this.index.Read(true);

        AssertEntry(this.index.GetReucEntry("newfile.txt"), "newfile.txt", default, OneOur, OneTheir, ancestorMode: 0);
        AssertEntry(this.index.GetReucEntry("one.txt"), "one.txt", OneAncestor, OneOur, OneTheir);

        // Removing it again gives back the file git wrote
        Assert.True(this.index.TryFindReuc("newfile.txt", out int position));
        this.index.RemoveReuc(position);
        this.index.Write();

        Assert.Equal(original, File.ReadAllBytes(this.index.Path!));
    }

    private bool ReucEntryExists() => this.index.GetReucEntry("newfile.txt") != null;

    private static GitCheckoutOptions ForceCheckout => new() { Strategy = GitCheckoutStrategy.Force };

    [Fact]
    public void CleanedOnResetHard()
    {
        var target = this.Repository!.RevParseSingle("3a34580")!;

        this.Add();
        this.Repository.Reset(target, GitResetType.Hard);
        Assert.False(this.ReucEntryExists());
    }

    [Fact]
    public void CleanedOnResetMixed()
    {
        var target = this.Repository!.RevParseSingle("3a34580")!;

        this.Add();
        this.Repository.Reset(target, GitResetType.Mixed);
        Assert.False(this.ReucEntryExists());
    }

    [Fact]
    public void RetainedOnResetSoft()
    {
        var target = this.Repository!.RevParseSingle("3a34580")!;

        this.Repository.Reset(target, GitResetType.Hard);

        this.Add();
        this.Repository.Reset(target, GitResetType.Soft);
        Assert.True(this.ReucEntryExists());
    }

    [Fact]
    public void CleanedOnCheckoutTree()
    {
        this.Add();

        var id = this.Repository!.References.NameToId("refs/heads/master");
        this.Repository.CheckoutTree(this.Repository.Objects.Lookup(in id), ForceCheckout);
        Assert.False(this.ReucEntryExists());
    }

    [Fact]
    public void CleanedOnCheckoutHead()
    {
        this.Add();
        this.Repository!.CheckoutHead(ForceCheckout);
        Assert.False(this.ReucEntryExists());
    }

    [Fact]
    public void RetainedOnCheckoutIndex()
    {
        this.Add();
        this.Repository!.CheckoutIndex(this.index, ForceCheckout);
        Assert.True(this.ReucEntryExists());
    }
}

/// <summary>
/// Tests of the names recorded for conflicting entries in the index.
/// </summary>
public class IndexNamesTests : SharpGit2RepositoryTestBase
{
    private readonly GitIndex index;

    public IndexNamesTests()
    {
        this.InitSandbox(nameof(IndexNamesTests), null, "mergedrepo");
        this.index = this.Repository.Index;
    }

    private void AssertNames()
    {
        var name = this.index.GetNameEntry(0);
        Assert.Equal("ancestor", name.Ancestor);
        Assert.Equal("ours", name.Ours);
        Assert.Equal("theirs", name.Theirs);

        name = this.index.GetNameEntry(1);
        Assert.Equal("ancestor2", name.Ancestor);
        Assert.Equal("ours2", name.Ours);
        Assert.Null(name.Theirs);

        name = this.index.GetNameEntry(2);
        Assert.Equal("ancestor3", name.Ancestor);
        Assert.Null(name.Ours);
        Assert.Equal("theirs3", name.Theirs);
    }

    private void AddConflicts()
    {
        string[][] paths =
        [
            ["ancestor", "ours", "theirs"],
            ["ancestor2", "ours2", "theirs2"],
            ["ancestor3", "ours3", "theirs3"]
        ];

        var id = GitObjectID.Parse("1f85ca51b8e0aac893a621b61a9c2661d6aa6d81", GitObjectIDType.SHA1);

        foreach (string[] conflict in paths)
        {
            for (int stage = 1; stage <= 3; stage++)
            {
                var entry = new GitIndexEntry { Path = conflict[stage - 1], Mode = (uint)GitFileMode.Blob, Id = id };
                entry.Stage = stage;

                this.index.Add(in entry);
            }
        }
    }

    [Fact]
    public void Add()
    {
        this.AddConflicts();

        this.index.AddName("ancestor", "ours", "theirs");
        this.index.AddName("ancestor2", "ours2", null);
        this.index.AddName("ancestor3", null, "theirs3");

        Assert.Equal(3, this.index.NameEntryCount);
        this.AssertNames();

        this.index.Write();
    }

    [Fact]
    public void AddWithoutConflictEntries()
    {
        // Adds entries without the conflicting ones, which need GitIndex.Add
        this.index.AddName("ancestor", "ours", "theirs");
        this.index.AddName("ancestor2", "ours2", null);
        this.index.AddName("ancestor3", null, "theirs3");

        Assert.Equal(3, this.index.NameEntryCount);
        this.AssertNames();

        this.index.Write();
    }

    [Fact]
    public void RoundTrip()
    {
        this.index.AddName("ancestor", "ours", "theirs");
        this.index.AddName("ancestor2", "ours2", null);
        this.index.AddName("ancestor3", null, "theirs3");

        this.index.Write();
        this.index.Clear();
        Assert.Equal(0, this.index.NameEntryCount);

        this.index.Read(true);
        Assert.Equal(3, this.index.NameEntryCount);

        this.AssertNames();
    }

    [Fact]
    public void AtLeastTwoPathsAreRequired()
    {
        Assert.Throws<ArgumentException>(() => this.index.AddName("ancestor", null, null));
        Assert.Throws<ArgumentException>(() => this.index.AddName(null, null, "theirs"));
    }

    private static GitCheckoutOptions ForceUpdateOnly => new()
    {
        Strategy = GitCheckoutStrategy.Force | GitCheckoutStrategy.UpdateOnly
    };

    [Fact]
    public void CleanedOnResetHard()
    {
        var target = this.Repository!.RevParseSingle("3a34580")!;

        this.Add();
        this.Repository.Reset(target, GitResetType.Hard);
        Assert.Equal(0, this.index.NameEntryCount);
    }

    [Fact]
    public void CleanedOnResetMixed()
    {
        var target = this.Repository!.RevParseSingle("3a34580")!;

        this.Add();
        this.Repository.Reset(target, GitResetType.Mixed);
        Assert.Equal(0, this.index.NameEntryCount);
    }

    [Fact]
    public void CleanedOnCheckoutTree()
    {
        this.Add();

        var id = this.Repository!.References.NameToId("refs/heads/master");
        this.Repository.CheckoutTree(this.Repository.Objects.Lookup(in id), ForceUpdateOnly);
        Assert.Equal(0, this.index.NameEntryCount);
    }

    [Fact]
    public void CleanedOnCheckoutHead()
    {
        this.Add();
        this.Repository!.CheckoutHead(ForceUpdateOnly);
        Assert.Equal(0, this.index.NameEntryCount);
    }

    [Fact]
    public void RetainedOnCheckoutIndex()
    {
        this.Add();
        this.Repository!.CheckoutIndex(this.index, ForceUpdateOnly);
        Assert.True(this.index.NameEntryCount > 0);
    }
}
