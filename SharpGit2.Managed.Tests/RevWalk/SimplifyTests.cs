namespace SharpGit2.Managed.Tests.RevWalk;

/// <summary>
/// Revision walk history simplification tests.
/// </summary>
public class SimplifyTests : SharpGit2RepositoryTestBase
{
    // The branch history of testrepo.git, as git log --graph shows it:
    // *   a4a7dce [0] Merge branch 'master' into br2
    // |\
    // | * 9fd738e [1] a fourth commit
    // | * 4a202b3 [2] a third commit
    // * | c47800c [3] branch commit one
    // |/
    // * 5b5b025 [5] another commit
    // * 8496071 [4] testing
    [Fact]
    public void FirstParent()
    {
        string[] expected =
        [
            "a4a7dce85cf63874e984719f4fdd239f5145052f", // 0
            "c47800c7266a2be04c571c04d5a6614691ea99bd", // 3
            "5b5b025afb0b4c913b4c338a42934a3863bf3644", // 4
            "8496071c1b46c854b31185ea97743be6a8774479", // 5
        ];

        this.InitSandbox(nameof(SimplifyTests), null, "testrepo.git");

        var walk = new GitRevWalk(this.Repository);

        var id = GitObjectID.Parse("a4a7dce85cf63874e984719f4fdd239f5145052f", GitObjectIDType.SHA1);
        walk.Push(in id);
        walk.Sorting(GitRevWalk.SortType.Topological);
        walk.SimplifyFirstParent();

        int i = 0;
        while (walk.Next(out id))
        {
            Assert.Equal(expected[i], id.ToString());
            i++;
        }

        Assert.Equal(4, i);
    }
}
