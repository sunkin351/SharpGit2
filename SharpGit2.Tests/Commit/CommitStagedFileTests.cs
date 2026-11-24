using Mono.Unix.Native;

namespace SharpGit2.Managed.Tests.Commit;

/// <summary>
/// Tests that a file staged in a new repository and committed gets the object ids that git gets for the same steps.
/// Amending is tested in <see cref="CommitCreateTests"/>.
/// </summary>
public sealed class CommitStagedFileTests : SharpGit2RepositoryTestBase
{
    [Fact]
    public void GeneratePredictableObjectIds()
    {
        // Reproduces this git session:
        //
        // $ echo "test" > test.txt
        // $ git hash-object test.txt
        // 9daeafb9864cf43055ae93beb0afd6c7d144bfa4
        //
        // $ git add .
        // $ git commit -m "Initial commit"
        //
        // $ git show 1fe3 --format=raw
        // commit 1fe3126578fc4eca68c193e4a3a0a14a0704624d
        // tree 2b297e643c551e76cfa1f93810c50811382f9117
        // author nulltoken <emeric.fermas@gmail.com> 1323847743 +0100
        // committer nulltoken <emeric.fermas@gmail.com> 1323847743 +0100
        //
        // $ git ls-tree 2b297
        // 100644 blob 9daeafb9864cf43055ae93beb0afd6c7d144bfa4    test.txt
        var expectedCommitId = GitObjectID.Parse("1fe3126578fc4eca68c193e4a3a0a14a0704624d", GitObjectIDType.SHA1);
        var expectedTreeId = GitObjectID.Parse("2b297e643c551e76cfa1f93810c50811382f9117", GitObjectIDType.SHA1);
        var expectedBlobId = GitObjectID.Parse("9daeafb9864cf43055ae93beb0afd6c7d144bfa4", GitObjectIDType.SHA1);

        this.CreateSandbox(nameof(CommitStagedFileTests), nameof(GeneratePredictableObjectIds));
        string workDir = Path.Combine(this.SandboxPath, "treebuilder");
        this.Repository = GitRepository.InitRepository(workDir, false);
        var repo = this.Repository;

        // Add a new file to the index
        string file = Path.Combine(workDir, "test.txt");
        File.WriteAllText(file, "test\n");

        var index = repo.Index;
        index.AddByPath("test.txt");

        var entry = index[0];
        Assert.Equal(expectedBlobId, entry.Id);

        // The index entry should match the test file
        Assert.Equal((uint)new FileInfo(file).Length, entry.FileSize);

        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(0, Syscall.lstat(file, out var st));
            Assert.Equal(st.st_uid, entry.UserId);
            Assert.Equal(st.st_gid, entry.GroupId);
        }

        // Build the tree from the index
        var treeId = index.WriteTree();
        Assert.Equal(expectedTreeId, treeId);

        // Commit the staged file
        var signature = CommitCreateTests.Signature("nulltoken", "emeric.fermas@gmail.com", 1323847743, 60);
        var tree = repo.Objects.LookupTree(in treeId);

        string message = GitMessage.Prettify("Initial commit", false, '#');

        var commitId = repo.Commits.Create(signature, signature, message, tree, new GitCommitCreateOptions { UpdateReference = "HEAD" });

        Assert.Equal(expectedCommitId, commitId);
    }
}
