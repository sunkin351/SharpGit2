using System.Text;

using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.Tests;

public class GitTreeBuilderTests : SharpGit2RepositoryTestBase
{
    private static readonly GitObjectID MissingId = GitObjectID.Parse(new string('a', 40), GitObjectIDType.SHA1);

    public GitTreeBuilderTests()
    {
        this.InitSandbox(nameof(GitTreeBuilderTests), null, "testrepo.git");
    }

    private static byte[] RawEntry(string octalMode, string name, in GitObjectID id)
    {
        var bytes = new List<byte>();
        bytes.AddRange(Encoding.UTF8.GetBytes(octalMode + " " + name));
        bytes.Add(0);
        bytes.AddRange(Convert.FromHexString(id.ToString()));
        return [.. bytes];
    }

    [Fact(DisplayName = "Tree builder: copying a stored tree preserves legacy modes and does not require the entries to exist")]
    public void CopyingDoesNotRevalidate()
    {
        // Old repositories contain modes such as 100664, and trees can legitimately refer to objects that are absent
        // (partial or shallow clones). Neither should stop a stored tree from being used as a builder's source.
        byte[] raw = [
            .. RawEntry("100664", "legacy.txt", in MissingId),
            .. RawEntry("100644", "normal.txt", in MissingId),
        ];

        var treeId = this.Repository!.ObjectDatabase.Write(raw, GitObjectType.Tree);
        var tree = this.Repository.Objects.LookupTree(in treeId);

        var builder = new GitTree.Builder(this.Repository, tree);

        Assert.Equal(2, builder.Count);

        var rewritten = builder.Write();

        Assert.True(GitObjectID.Equals(in treeId, in rewritten), "Rewriting an unchanged copy must reproduce the tree");
    }

    [Fact(DisplayName = "Tree builder: Insert still validates the entry")]
    public void InsertValidates()
    {
        var builder = new GitTree.Builder(this.Repository!);

        Assert.Throws<GitObjectDatabaseException>(() => builder.Insert("missing.txt", in MissingId, GitFileMode.Blob));
        Assert.Equal(0, builder.Count);
    }

    [Fact(DisplayName = "Tree builder: AppendEntry honours its validate flag")]
    public void AppendEntryHonoursValidateFlag()
    {
        var builder = new GitTree.Builder(this.Repository!);

        Assert.Throws<GitObjectDatabaseException>(
            () => GitTree.AppendEntry(builder, "missing.txt", in MissingId, GitFileMode.Blob, true));
        Assert.Equal(0, builder.Count);

        GitTree.AppendEntry(builder, "missing.txt", in MissingId, GitFileMode.Blob, false);
        Assert.Equal(1, builder.Count);
    }
}
