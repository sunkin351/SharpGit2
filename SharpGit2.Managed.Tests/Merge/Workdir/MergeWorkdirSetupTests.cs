using SharpGit2.Managed.Merge;

namespace SharpGit2.Managed.Tests.Merge.Workdir;

/// <summary>
/// Tests of the merge state a merge leaves behind: MERGE_HEAD, MERGE_MODE, MERGE_MSG and ORIG_HEAD.
/// </summary>
public class MergeWorkdirSetupTests : SharpGit2RepositoryTestBase
{
    private const string OrigHead = "bd593285fc7fe4ca18ccdbabf027f5d689101452";

    private const string TheirsSimpleOid = "7cb63eed597130ba4abb87b3e544b85021905520";

    private const string Octo1Branch = "octo1";
    private const string Octo1Oid = "16f825815cfd20a07a75c71554e82d8eede0b061";
    private const string Octo2Oid = "158dc7bedb202f5b26502bf3574faa7f4238d56c";
    private const string Octo3Oid = "50ce7d7d01217679e26c55939eef119e0c93e272";
    private const string Octo4Oid = "54269b3f6ec3d7d4ede24dd350dd5d605495c3ae";
    private const string Octo5Oid = "e4f618a2c3ed0669308735727df5ebf2447f022f";

    public MergeWorkdirSetupTests()
    {
        this.InitSandbox(nameof(MergeWorkdirSetupTests), null, "merge-resolve");
    }

    private static GitObjectID Oid(string hex) => GitObjectID.Parse(hex, GitObjectIDType.SHA1);

    private void WriteFileContents(string fileName, string output)
    {
        File.WriteAllText(Path.Combine(this.Repository!.RepositoryPath!, fileName), output);
    }

    // Asserts the exact contents of a file in the .git directory.
    private void AssertFileContents(string fileName, string expected)
    {
        Assert.Equal(expected, File.ReadAllText(Path.Combine(this.Repository!.RepositoryPath!, fileName)));
    }

    // Asserts that a reference holds the expected value.
    private static void AssertRefContents(GitRepository repo, string referenceName, string expectedId)
    {
        Assert.Equal(Oid(expectedId), repo.References.Lookup(referenceName).Peel(GitObjectType.Commit).Oid);
    }

    // Creates refs/remotes/origin/<branchName> pointing at the given id.
    private void CreateRemoteTrackingBranch(string branchName, string id)
    {
        this.Repository!.References.Create("refs/remotes/origin/" + branchName, Oid(id), false);
    }

    // git merge --no-ff octo1
    [Fact]
    public void OneBranch()
    {
        var repo = this.Repository!;
        var theirHeads = new GitAnnotatedCommit[1];
        var ourOid = Oid(OrigHead);
        var ourHead = repo.GetAnnotatedCommit(ourOid);
        var octo1Ref = repo.References.Lookup("refs/heads/octo1");
        theirHeads[0] = repo.GetAnnotatedCommit(octo1Ref);

        GitMerge.Setup(repo, ourHead, theirHeads);

        this.AssertFileContents("MERGE_HEAD", "16f825815cfd20a07a75c71554e82d8eede0b061\n");
        AssertRefContents(repo, "ORIG_HEAD", OrigHead);
        this.AssertFileContents("MERGE_MODE", "no-ff");
        this.AssertFileContents("MERGE_MSG", "Merge branch 'octo1'\n");
    }

    // git merge --no-ff 16f825815cfd20a07a75c71554e82d8eede0b061
    [Fact]
    public void OneOid()
    {
        var repo = this.Repository!;
        var theirHeads = new GitAnnotatedCommit[1];
        var ourOid = Oid(OrigHead);
        var ourHead = repo.GetAnnotatedCommit(ourOid);
        var octo1Oid = Oid("16f825815cfd20a07a75c71554e82d8eede0b061");
        theirHeads[0] = repo.GetAnnotatedCommit(octo1Oid);

        GitMerge.Setup(repo, ourHead, theirHeads);

        this.AssertFileContents("MERGE_HEAD", "16f825815cfd20a07a75c71554e82d8eede0b061\n");
        AssertRefContents(repo, "ORIG_HEAD", OrigHead);
        this.AssertFileContents("MERGE_MODE", "no-ff");
        this.AssertFileContents("MERGE_MSG", "Merge commit '16f825815cfd20a07a75c71554e82d8eede0b061'\n");
    }

    // git merge octo1 octo2
    [Fact]
    public void TwoBranches()
    {
        var repo = this.Repository!;
        var theirHeads = new GitAnnotatedCommit[2];
        var ourOid = Oid(OrigHead);
        var ourHead = repo.GetAnnotatedCommit(ourOid);
        var octo1Ref = repo.References.Lookup("refs/heads/octo1");
        theirHeads[0] = repo.GetAnnotatedCommit(octo1Ref);
        var octo2Ref = repo.References.Lookup("refs/heads/octo2");
        theirHeads[1] = repo.GetAnnotatedCommit(octo2Ref);

        GitMerge.Setup(repo, ourHead, theirHeads);

        this.AssertFileContents("MERGE_HEAD", "16f825815cfd20a07a75c71554e82d8eede0b061\n158dc7bedb202f5b26502bf3574faa7f4238d56c\n");
        AssertRefContents(repo, "ORIG_HEAD", OrigHead);
        this.AssertFileContents("MERGE_MODE", "no-ff");
        this.AssertFileContents("MERGE_MSG", "Merge branches 'octo1' and 'octo2'\n");
    }

    // git merge octo1 octo2 octo3
    [Fact]
    public void ThreeBranches()
    {
        var repo = this.Repository!;
        var theirHeads = new GitAnnotatedCommit[3];
        var ourOid = Oid(OrigHead);
        var ourHead = repo.GetAnnotatedCommit(ourOid);
        var octo1Ref = repo.References.Lookup("refs/heads/octo1");
        theirHeads[0] = repo.GetAnnotatedCommit(octo1Ref);
        var octo2Ref = repo.References.Lookup("refs/heads/octo2");
        theirHeads[1] = repo.GetAnnotatedCommit(octo2Ref);
        var octo3Ref = repo.References.Lookup("refs/heads/octo3");
        theirHeads[2] = repo.GetAnnotatedCommit(octo3Ref);

        GitMerge.Setup(repo, ourHead, theirHeads);

        this.AssertFileContents("MERGE_HEAD", "16f825815cfd20a07a75c71554e82d8eede0b061\n158dc7bedb202f5b26502bf3574faa7f4238d56c\n50ce7d7d01217679e26c55939eef119e0c93e272\n");
        AssertRefContents(repo, "ORIG_HEAD", OrigHead);
        this.AssertFileContents("MERGE_MODE", "no-ff");
        this.AssertFileContents("MERGE_MSG", "Merge branches 'octo1', 'octo2' and 'octo3'\n");
    }

    // git merge 16f825815cfd20a07a75c71554e82d8eede0b061 158dc7bedb202f5b26502bf3574faa7f4238d56c 50ce7d7d01217679e26c55939eef119e0c93e272
    [Fact]
    public void ThreeOids()
    {
        var repo = this.Repository!;
        var theirHeads = new GitAnnotatedCommit[3];
        var ourOid = Oid(OrigHead);
        var ourHead = repo.GetAnnotatedCommit(ourOid);
        var octo1Oid = Oid("16f825815cfd20a07a75c71554e82d8eede0b061");
        theirHeads[0] = repo.GetAnnotatedCommit(octo1Oid);
        var octo2Oid = Oid("158dc7bedb202f5b26502bf3574faa7f4238d56c");
        theirHeads[1] = repo.GetAnnotatedCommit(octo2Oid);
        var octo3Oid = Oid("50ce7d7d01217679e26c55939eef119e0c93e272");
        theirHeads[2] = repo.GetAnnotatedCommit(octo3Oid);

        GitMerge.Setup(repo, ourHead, theirHeads);

        this.AssertFileContents("MERGE_HEAD", "16f825815cfd20a07a75c71554e82d8eede0b061\n158dc7bedb202f5b26502bf3574faa7f4238d56c\n50ce7d7d01217679e26c55939eef119e0c93e272\n");
        AssertRefContents(repo, "ORIG_HEAD", OrigHead);
        this.AssertFileContents("MERGE_MODE", "no-ff");
        this.AssertFileContents("MERGE_MSG", "Merge commit '16f825815cfd20a07a75c71554e82d8eede0b061'; commit '158dc7bedb202f5b26502bf3574faa7f4238d56c'; commit '50ce7d7d01217679e26c55939eef119e0c93e272'\n");
    }

    // git merge octo1 158dc7bedb202f5b26502bf3574faa7f4238d56c
    [Fact]
    public void BranchesAndOids1()
    {
        var repo = this.Repository!;
        var theirHeads = new GitAnnotatedCommit[2];
        var ourOid = Oid(OrigHead);
        var ourHead = repo.GetAnnotatedCommit(ourOid);
        var octo1Ref = repo.References.Lookup("refs/heads/octo1");
        theirHeads[0] = repo.GetAnnotatedCommit(octo1Ref);
        var octo2Oid = Oid("158dc7bedb202f5b26502bf3574faa7f4238d56c");
        theirHeads[1] = repo.GetAnnotatedCommit(octo2Oid);

        GitMerge.Setup(repo, ourHead, theirHeads);

        this.AssertFileContents("MERGE_HEAD", "16f825815cfd20a07a75c71554e82d8eede0b061\n158dc7bedb202f5b26502bf3574faa7f4238d56c\n");
        AssertRefContents(repo, "ORIG_HEAD", OrigHead);
        this.AssertFileContents("MERGE_MODE", "no-ff");
        this.AssertFileContents("MERGE_MSG", "Merge branch 'octo1'; commit '158dc7bedb202f5b26502bf3574faa7f4238d56c'\n");
    }

    // git merge octo1 158dc7bedb202f5b26502bf3574faa7f4238d56c octo3 54269b3f6ec3d7d4ede24dd350dd5d605495c3ae
    [Fact]
    public void BranchesAndOids2()
    {
        var repo = this.Repository!;
        var theirHeads = new GitAnnotatedCommit[4];
        var ourOid = Oid(OrigHead);
        var ourHead = repo.GetAnnotatedCommit(ourOid);
        var octo1Ref = repo.References.Lookup("refs/heads/octo1");
        theirHeads[0] = repo.GetAnnotatedCommit(octo1Ref);
        var octo2Oid = Oid("158dc7bedb202f5b26502bf3574faa7f4238d56c");
        theirHeads[1] = repo.GetAnnotatedCommit(octo2Oid);
        var octo3Ref = repo.References.Lookup("refs/heads/octo3");
        theirHeads[2] = repo.GetAnnotatedCommit(octo3Ref);
        var octo4Oid = Oid("54269b3f6ec3d7d4ede24dd350dd5d605495c3ae");
        theirHeads[3] = repo.GetAnnotatedCommit(octo4Oid);

        GitMerge.Setup(repo, ourHead, theirHeads);

        this.AssertFileContents("MERGE_HEAD", "16f825815cfd20a07a75c71554e82d8eede0b061\n158dc7bedb202f5b26502bf3574faa7f4238d56c\n50ce7d7d01217679e26c55939eef119e0c93e272\n54269b3f6ec3d7d4ede24dd350dd5d605495c3ae\n");
        AssertRefContents(repo, "ORIG_HEAD", OrigHead);
        this.AssertFileContents("MERGE_MODE", "no-ff");
        this.AssertFileContents("MERGE_MSG", "Merge branches 'octo1' and 'octo3'; commit '158dc7bedb202f5b26502bf3574faa7f4238d56c'; commit '54269b3f6ec3d7d4ede24dd350dd5d605495c3ae'\n");
    }

    // git merge 16f825815cfd20a07a75c71554e82d8eede0b061 octo2 50ce7d7d01217679e26c55939eef119e0c93e272 octo4
    [Fact]
    public void BranchesAndOids3()
    {
        var repo = this.Repository!;
        var theirHeads = new GitAnnotatedCommit[4];
        var ourOid = Oid(OrigHead);
        var ourHead = repo.GetAnnotatedCommit(ourOid);
        var octo1Oid = Oid("16f825815cfd20a07a75c71554e82d8eede0b061");
        theirHeads[0] = repo.GetAnnotatedCommit(octo1Oid);
        var octo2Ref = repo.References.Lookup("refs/heads/octo2");
        theirHeads[1] = repo.GetAnnotatedCommit(octo2Ref);
        var octo3Oid = Oid("50ce7d7d01217679e26c55939eef119e0c93e272");
        theirHeads[2] = repo.GetAnnotatedCommit(octo3Oid);
        var octo4Ref = repo.References.Lookup("refs/heads/octo4");
        theirHeads[3] = repo.GetAnnotatedCommit(octo4Ref);

        GitMerge.Setup(repo, ourHead, theirHeads);

        this.AssertFileContents("MERGE_HEAD", "16f825815cfd20a07a75c71554e82d8eede0b061\n158dc7bedb202f5b26502bf3574faa7f4238d56c\n50ce7d7d01217679e26c55939eef119e0c93e272\n54269b3f6ec3d7d4ede24dd350dd5d605495c3ae\n");
        AssertRefContents(repo, "ORIG_HEAD", OrigHead);
        this.AssertFileContents("MERGE_MODE", "no-ff");
        this.AssertFileContents("MERGE_MSG", "Merge commit '16f825815cfd20a07a75c71554e82d8eede0b061'; branches 'octo2' and 'octo4'; commit '50ce7d7d01217679e26c55939eef119e0c93e272'\n");
    }

    // git merge 16f825815cfd20a07a75c71554e82d8eede0b061 octo2 50ce7d7d01217679e26c55939eef119e0c93e272 octo4 octo5
    [Fact]
    public void BranchesAndOids4()
    {
        var repo = this.Repository!;
        var theirHeads = new GitAnnotatedCommit[5];
        var ourOid = Oid(OrigHead);
        var ourHead = repo.GetAnnotatedCommit(ourOid);
        var octo1Oid = Oid("16f825815cfd20a07a75c71554e82d8eede0b061");
        theirHeads[0] = repo.GetAnnotatedCommit(octo1Oid);
        var octo2Ref = repo.References.Lookup("refs/heads/octo2");
        theirHeads[1] = repo.GetAnnotatedCommit(octo2Ref);
        var octo3Oid = Oid("50ce7d7d01217679e26c55939eef119e0c93e272");
        theirHeads[2] = repo.GetAnnotatedCommit(octo3Oid);
        var octo4Ref = repo.References.Lookup("refs/heads/octo4");
        theirHeads[3] = repo.GetAnnotatedCommit(octo4Ref);
        var octo5Ref = repo.References.Lookup("refs/heads/octo5");
        theirHeads[4] = repo.GetAnnotatedCommit(octo5Ref);

        GitMerge.Setup(repo, ourHead, theirHeads);

        this.AssertFileContents("MERGE_HEAD", "16f825815cfd20a07a75c71554e82d8eede0b061\n158dc7bedb202f5b26502bf3574faa7f4238d56c\n50ce7d7d01217679e26c55939eef119e0c93e272\n54269b3f6ec3d7d4ede24dd350dd5d605495c3ae\ne4f618a2c3ed0669308735727df5ebf2447f022f\n");
        AssertRefContents(repo, "ORIG_HEAD", OrigHead);
        this.AssertFileContents("MERGE_MODE", "no-ff");
        this.AssertFileContents("MERGE_MSG", "Merge commit '16f825815cfd20a07a75c71554e82d8eede0b061'; branches 'octo2', 'octo4' and 'octo5'; commit '50ce7d7d01217679e26c55939eef119e0c93e272'\n");
    }

    // git merge octo1 octo1 octo1
    [Fact]
    public void ThreeSameBranches()
    {
        var repo = this.Repository!;
        var theirHeads = new GitAnnotatedCommit[3];
        var ourOid = Oid(OrigHead);
        var ourHead = repo.GetAnnotatedCommit(ourOid);
        var octo11Ref = repo.References.Lookup("refs/heads/octo1");
        theirHeads[0] = repo.GetAnnotatedCommit(octo11Ref);
        var octo12Ref = repo.References.Lookup("refs/heads/octo1");
        theirHeads[1] = repo.GetAnnotatedCommit(octo12Ref);
        var octo13Ref = repo.References.Lookup("refs/heads/octo1");
        theirHeads[2] = repo.GetAnnotatedCommit(octo13Ref);

        GitMerge.Setup(repo, ourHead, theirHeads);

        this.AssertFileContents("MERGE_HEAD", "16f825815cfd20a07a75c71554e82d8eede0b061\n16f825815cfd20a07a75c71554e82d8eede0b061\n16f825815cfd20a07a75c71554e82d8eede0b061\n");
        AssertRefContents(repo, "ORIG_HEAD", OrigHead);
        this.AssertFileContents("MERGE_MODE", "no-ff");
        this.AssertFileContents("MERGE_MSG", "Merge branches 'octo1', 'octo1' and 'octo1'\n");
    }

    // git merge 16f825815cfd20a07a75c71554e82d8eede0b061 16f825815cfd20a07a75c71554e82d8eede0b061 16f825815cfd20a07a75c71554e82d8eede0b061
    [Fact]
    public void ThreeSameOids()
    {
        var repo = this.Repository!;
        var theirHeads = new GitAnnotatedCommit[3];
        var ourOid = Oid(OrigHead);
        var ourHead = repo.GetAnnotatedCommit(ourOid);
        var octo11Oid = Oid("16f825815cfd20a07a75c71554e82d8eede0b061");
        theirHeads[0] = repo.GetAnnotatedCommit(octo11Oid);
        var octo12Oid = Oid("16f825815cfd20a07a75c71554e82d8eede0b061");
        theirHeads[1] = repo.GetAnnotatedCommit(octo12Oid);
        var octo13Oid = Oid("16f825815cfd20a07a75c71554e82d8eede0b061");
        theirHeads[2] = repo.GetAnnotatedCommit(octo13Oid);

        GitMerge.Setup(repo, ourHead, theirHeads);

        this.AssertFileContents("MERGE_HEAD", "16f825815cfd20a07a75c71554e82d8eede0b061\n16f825815cfd20a07a75c71554e82d8eede0b061\n16f825815cfd20a07a75c71554e82d8eede0b061\n");
        AssertRefContents(repo, "ORIG_HEAD", OrigHead);
        this.AssertFileContents("MERGE_MODE", "no-ff");
        this.AssertFileContents("MERGE_MSG", "Merge commit '16f825815cfd20a07a75c71554e82d8eede0b061'; commit '16f825815cfd20a07a75c71554e82d8eede0b061'; commit '16f825815cfd20a07a75c71554e82d8eede0b061'\n");
    }

    // git merge refs/remotes/origin/octo1
    [Fact]
    public void RemoteTrackingOneBranch()
    {
        var repo = this.Repository!;
        var theirHeads = new GitAnnotatedCommit[1];
        this.CreateRemoteTrackingBranch("octo1", "16f825815cfd20a07a75c71554e82d8eede0b061");
        var ourOid = Oid(OrigHead);
        var ourHead = repo.GetAnnotatedCommit(ourOid);
        var octo1Ref = repo.References.Lookup("refs/remotes/origin/octo1");
        theirHeads[0] = repo.GetAnnotatedCommit(octo1Ref);

        GitMerge.Setup(repo, ourHead, theirHeads);

        this.AssertFileContents("MERGE_HEAD", "16f825815cfd20a07a75c71554e82d8eede0b061\n");
        AssertRefContents(repo, "ORIG_HEAD", OrigHead);
        this.AssertFileContents("MERGE_MODE", "no-ff");
        this.AssertFileContents("MERGE_MSG", "Merge remote-tracking branch 'refs/remotes/origin/octo1'\n");
    }

    // Expected outcome of a two-branch git merge: octo1 and octo2 from refs/remotes/origin
    [Fact]
    public void RemoteTrackingTwoBranches()
    {
        var repo = this.Repository!;
        var theirHeads = new GitAnnotatedCommit[2];
        this.CreateRemoteTrackingBranch("octo1", "16f825815cfd20a07a75c71554e82d8eede0b061");
        this.CreateRemoteTrackingBranch("octo2", "158dc7bedb202f5b26502bf3574faa7f4238d56c");
        var ourOid = Oid(OrigHead);
        var ourHead = repo.GetAnnotatedCommit(ourOid);
        var octo1Ref = repo.References.Lookup("refs/remotes/origin/octo1");
        theirHeads[0] = repo.GetAnnotatedCommit(octo1Ref);
        var octo2Ref = repo.References.Lookup("refs/remotes/origin/octo2");
        theirHeads[1] = repo.GetAnnotatedCommit(octo2Ref);

        GitMerge.Setup(repo, ourHead, theirHeads);

        this.AssertFileContents("MERGE_HEAD", "16f825815cfd20a07a75c71554e82d8eede0b061\n158dc7bedb202f5b26502bf3574faa7f4238d56c\n");
        AssertRefContents(repo, "ORIG_HEAD", OrigHead);
        this.AssertFileContents("MERGE_MODE", "no-ff");
        this.AssertFileContents("MERGE_MSG", "Merge remote-tracking branches 'refs/remotes/origin/octo1' and 'refs/remotes/origin/octo2'\n");
    }

    // Expected outcome of a three-branch git merge: octo1, octo2 and octo3 from refs/remotes/origin
    [Fact]
    public void RemoteTrackingThreeBranches()
    {
        var repo = this.Repository!;
        var theirHeads = new GitAnnotatedCommit[3];
        this.CreateRemoteTrackingBranch("octo1", "16f825815cfd20a07a75c71554e82d8eede0b061");
        this.CreateRemoteTrackingBranch("octo2", "158dc7bedb202f5b26502bf3574faa7f4238d56c");
        this.CreateRemoteTrackingBranch("octo3", "50ce7d7d01217679e26c55939eef119e0c93e272");
        var ourOid = Oid(OrigHead);
        var ourHead = repo.GetAnnotatedCommit(ourOid);
        var octo1Ref = repo.References.Lookup("refs/remotes/origin/octo1");
        theirHeads[0] = repo.GetAnnotatedCommit(octo1Ref);
        var octo2Ref = repo.References.Lookup("refs/remotes/origin/octo2");
        theirHeads[1] = repo.GetAnnotatedCommit(octo2Ref);
        var octo3Ref = repo.References.Lookup("refs/remotes/origin/octo3");
        theirHeads[2] = repo.GetAnnotatedCommit(octo3Ref);

        GitMerge.Setup(repo, ourHead, theirHeads);

        this.AssertFileContents("MERGE_HEAD", "16f825815cfd20a07a75c71554e82d8eede0b061\n158dc7bedb202f5b26502bf3574faa7f4238d56c\n50ce7d7d01217679e26c55939eef119e0c93e272\n");
        AssertRefContents(repo, "ORIG_HEAD", OrigHead);
        this.AssertFileContents("MERGE_MODE", "no-ff");
        this.AssertFileContents("MERGE_MSG", "Merge remote-tracking branches 'refs/remotes/origin/octo1', 'refs/remotes/origin/octo2' and 'refs/remotes/origin/octo3'\n");
    }

    // git merge octo1 refs/remotes/origin/octo2
    [Fact]
    public void NormalBranchAndRemoteTrackingBranch()
    {
        var repo = this.Repository!;
        var theirHeads = new GitAnnotatedCommit[2];
        this.CreateRemoteTrackingBranch("octo2", "158dc7bedb202f5b26502bf3574faa7f4238d56c");
        var ourOid = Oid(OrigHead);
        var ourHead = repo.GetAnnotatedCommit(ourOid);
        var octo1Ref = repo.References.Lookup("refs/heads/octo1");
        theirHeads[0] = repo.GetAnnotatedCommit(octo1Ref);
        var octo2Ref = repo.References.Lookup("refs/remotes/origin/octo2");
        theirHeads[1] = repo.GetAnnotatedCommit(octo2Ref);

        GitMerge.Setup(repo, ourHead, theirHeads);

        this.AssertFileContents("MERGE_HEAD", "16f825815cfd20a07a75c71554e82d8eede0b061\n158dc7bedb202f5b26502bf3574faa7f4238d56c\n");
        AssertRefContents(repo, "ORIG_HEAD", OrigHead);
        this.AssertFileContents("MERGE_MODE", "no-ff");
        this.AssertFileContents("MERGE_MSG", "Merge branch 'octo1', remote-tracking branch 'refs/remotes/origin/octo2'\n");
    }

    // git merge refs/remotes/origin/octo1 octo2
    [Fact]
    public void RemoteTrackingBranchAndNormalBranch()
    {
        var repo = this.Repository!;
        var theirHeads = new GitAnnotatedCommit[2];
        this.CreateRemoteTrackingBranch("octo1", "16f825815cfd20a07a75c71554e82d8eede0b061");
        var ourOid = Oid(OrigHead);
        var ourHead = repo.GetAnnotatedCommit(ourOid);
        var octo1Ref = repo.References.Lookup("refs/remotes/origin/octo1");
        theirHeads[0] = repo.GetAnnotatedCommit(octo1Ref);
        var octo2Ref = repo.References.Lookup("refs/heads/octo2");
        theirHeads[1] = repo.GetAnnotatedCommit(octo2Ref);

        GitMerge.Setup(repo, ourHead, theirHeads);

        this.AssertFileContents("MERGE_HEAD", "16f825815cfd20a07a75c71554e82d8eede0b061\n158dc7bedb202f5b26502bf3574faa7f4238d56c\n");
        AssertRefContents(repo, "ORIG_HEAD", OrigHead);
        this.AssertFileContents("MERGE_MODE", "no-ff");
        this.AssertFileContents("MERGE_MSG", "Merge branch 'octo2', remote-tracking branch 'refs/remotes/origin/octo1'\n");
    }

    // Expected outcome of: git merge octo1 with origin's octo2, then octo3 and origin's octo4
    [Fact]
    public void TwoRemoteTrackingBranchAndTwoNormalBranches()
    {
        var repo = this.Repository!;
        var theirHeads = new GitAnnotatedCommit[4];
        this.CreateRemoteTrackingBranch("octo2", "158dc7bedb202f5b26502bf3574faa7f4238d56c");
        this.CreateRemoteTrackingBranch("octo4", "54269b3f6ec3d7d4ede24dd350dd5d605495c3ae");
        var ourOid = Oid(OrigHead);
        var ourHead = repo.GetAnnotatedCommit(ourOid);
        var octo1Ref = repo.References.Lookup("refs/heads/octo1");
        theirHeads[0] = repo.GetAnnotatedCommit(octo1Ref);
        var octo2Ref = repo.References.Lookup("refs/remotes/origin/octo2");
        theirHeads[1] = repo.GetAnnotatedCommit(octo2Ref);
        var octo3Ref = repo.References.Lookup("refs/heads/octo3");
        theirHeads[2] = repo.GetAnnotatedCommit(octo3Ref);
        var octo4Ref = repo.References.Lookup("refs/remotes/origin/octo4");
        theirHeads[3] = repo.GetAnnotatedCommit(octo4Ref);

        GitMerge.Setup(repo, ourHead, theirHeads);

        this.AssertFileContents("MERGE_HEAD", "16f825815cfd20a07a75c71554e82d8eede0b061\n158dc7bedb202f5b26502bf3574faa7f4238d56c\n50ce7d7d01217679e26c55939eef119e0c93e272\n54269b3f6ec3d7d4ede24dd350dd5d605495c3ae\n");
        AssertRefContents(repo, "ORIG_HEAD", OrigHead);
        this.AssertFileContents("MERGE_MODE", "no-ff");
        this.AssertFileContents("MERGE_MSG", "Merge branches 'octo1' and 'octo3', remote-tracking branches 'refs/remotes/origin/octo2' and 'refs/remotes/origin/octo4'\n");
    }

    // git pull origin branch octo1
    [Fact]
    public void PullOne()
    {
        var repo = this.Repository!;
        var theirHeads = new GitAnnotatedCommit[1];
        var ourOid = Oid(OrigHead);
        var ourHead = repo.GetAnnotatedCommit(ourOid);
        var octo11Oid = Oid("16f825815cfd20a07a75c71554e82d8eede0b061");
        theirHeads[0] = repo.GetAnnotatedCommitFromFetchHead("refs/heads/octo1", "http://remote.url/repo.git", octo11Oid);

        GitMerge.Setup(repo, ourHead, theirHeads);

        this.AssertFileContents("MERGE_HEAD", "16f825815cfd20a07a75c71554e82d8eede0b061\n");
        AssertRefContents(repo, "ORIG_HEAD", OrigHead);
        this.AssertFileContents("MERGE_MODE", "no-ff");
        this.AssertFileContents("MERGE_MSG", "Merge branch 'octo1' of http://remote.url/repo.git\n");
    }

    // git pull origin octo1 octo2
    [Fact]
    public void PullTwo()
    {
        var repo = this.Repository!;
        var theirHeads = new GitAnnotatedCommit[2];
        var ourOid = Oid(OrigHead);
        var ourHead = repo.GetAnnotatedCommit(ourOid);
        var octo1Oid = Oid("16f825815cfd20a07a75c71554e82d8eede0b061");
        theirHeads[0] = repo.GetAnnotatedCommitFromFetchHead("refs/heads/octo1", "http://remote.url/repo.git", octo1Oid);
        var octo2Oid = Oid("158dc7bedb202f5b26502bf3574faa7f4238d56c");
        theirHeads[1] = repo.GetAnnotatedCommitFromFetchHead("refs/heads/octo2", "http://remote.url/repo.git", octo2Oid);

        GitMerge.Setup(repo, ourHead, theirHeads);

        this.AssertFileContents("MERGE_HEAD", "16f825815cfd20a07a75c71554e82d8eede0b061\n158dc7bedb202f5b26502bf3574faa7f4238d56c\n");
        AssertRefContents(repo, "ORIG_HEAD", OrigHead);
        this.AssertFileContents("MERGE_MODE", "no-ff");
        this.AssertFileContents("MERGE_MSG", "Merge branches 'octo1' and 'octo2' of http://remote.url/repo.git\n");
    }

    // git pull origin octo1 octo2 octo3
    [Fact]
    public void PullThree()
    {
        var repo = this.Repository!;
        var theirHeads = new GitAnnotatedCommit[3];
        var ourOid = Oid(OrigHead);
        var ourHead = repo.GetAnnotatedCommit(ourOid);
        var octo1Oid = Oid("16f825815cfd20a07a75c71554e82d8eede0b061");
        theirHeads[0] = repo.GetAnnotatedCommitFromFetchHead("refs/heads/octo1", "http://remote.url/repo.git", octo1Oid);
        var octo2Oid = Oid("158dc7bedb202f5b26502bf3574faa7f4238d56c");
        theirHeads[1] = repo.GetAnnotatedCommitFromFetchHead("refs/heads/octo2", "http://remote.url/repo.git", octo2Oid);
        var octo3Oid = Oid("50ce7d7d01217679e26c55939eef119e0c93e272");
        theirHeads[2] = repo.GetAnnotatedCommitFromFetchHead("refs/heads/octo3", "http://remote.url/repo.git", octo3Oid);

        GitMerge.Setup(repo, ourHead, theirHeads);

        this.AssertFileContents("MERGE_HEAD", "16f825815cfd20a07a75c71554e82d8eede0b061\n158dc7bedb202f5b26502bf3574faa7f4238d56c\n50ce7d7d01217679e26c55939eef119e0c93e272\n");
        AssertRefContents(repo, "ORIG_HEAD", OrigHead);
        this.AssertFileContents("MERGE_MODE", "no-ff");
        this.AssertFileContents("MERGE_MSG", "Merge branches 'octo1', 'octo2' and 'octo3' of http://remote.url/repo.git\n");
    }

    [Fact]
    public void ThreeRemotes()
    {
        var repo = this.Repository!;
        var theirHeads = new GitAnnotatedCommit[3];
        var ourOid = Oid(OrigHead);
        var ourHead = repo.GetAnnotatedCommit(ourOid);
        var octo1Oid = Oid("16f825815cfd20a07a75c71554e82d8eede0b061");
        theirHeads[0] = repo.GetAnnotatedCommitFromFetchHead("refs/heads/octo1", "http://remote.first/repo.git", octo1Oid);
        var octo2Oid = Oid("158dc7bedb202f5b26502bf3574faa7f4238d56c");
        theirHeads[1] = repo.GetAnnotatedCommitFromFetchHead("refs/heads/octo2", "http://remote.second/repo.git", octo2Oid);
        var octo3Oid = Oid("50ce7d7d01217679e26c55939eef119e0c93e272");
        theirHeads[2] = repo.GetAnnotatedCommitFromFetchHead("refs/heads/octo3", "http://remote.third/repo.git", octo3Oid);

        GitMerge.Setup(repo, ourHead, theirHeads);

        this.AssertFileContents("MERGE_HEAD", "16f825815cfd20a07a75c71554e82d8eede0b061\n158dc7bedb202f5b26502bf3574faa7f4238d56c\n50ce7d7d01217679e26c55939eef119e0c93e272\n");
        AssertRefContents(repo, "ORIG_HEAD", OrigHead);
        this.AssertFileContents("MERGE_MODE", "no-ff");
        this.AssertFileContents("MERGE_MSG", "Merge branch 'octo1' of http://remote.first/repo.git, branch 'octo2' of http://remote.second/repo.git, branch 'octo3' of http://remote.third/repo.git\n");
    }

    [Fact]
    public void TwoRemotes()
    {
        var repo = this.Repository!;
        var theirHeads = new GitAnnotatedCommit[4];
        var ourOid = Oid(OrigHead);
        var ourHead = repo.GetAnnotatedCommit(ourOid);
        var octo1Oid = Oid("16f825815cfd20a07a75c71554e82d8eede0b061");
        theirHeads[0] = repo.GetAnnotatedCommitFromFetchHead("refs/heads/octo1", "http://remote.first/repo.git", octo1Oid);
        var octo2Oid = Oid("158dc7bedb202f5b26502bf3574faa7f4238d56c");
        theirHeads[1] = repo.GetAnnotatedCommitFromFetchHead("refs/heads/octo2", "http://remote.second/repo.git", octo2Oid);
        var octo3Oid = Oid("50ce7d7d01217679e26c55939eef119e0c93e272");
        theirHeads[2] = repo.GetAnnotatedCommitFromFetchHead("refs/heads/octo3", "http://remote.first/repo.git", octo3Oid);
        var octo4Oid = Oid("54269b3f6ec3d7d4ede24dd350dd5d605495c3ae");
        theirHeads[3] = repo.GetAnnotatedCommitFromFetchHead("refs/heads/octo4", "http://remote.second/repo.git", octo4Oid);

        GitMerge.Setup(repo, ourHead, theirHeads);

        this.AssertFileContents("MERGE_HEAD", "16f825815cfd20a07a75c71554e82d8eede0b061\n158dc7bedb202f5b26502bf3574faa7f4238d56c\n50ce7d7d01217679e26c55939eef119e0c93e272\n54269b3f6ec3d7d4ede24dd350dd5d605495c3ae\n");
        AssertRefContents(repo, "ORIG_HEAD", OrigHead);
        this.AssertFileContents("MERGE_MODE", "no-ff");
        this.AssertFileContents("MERGE_MSG", "Merge branches 'octo1' and 'octo3' of http://remote.first/repo.git, branches 'octo2' and 'octo4' of http://remote.second/repo.git\n");
    }

    [Fact]
    public void RetainedAfterSuccess()
    {
        var repo = this.Repository!;
        var theirHeads = new GitAnnotatedCommit[1];
        var ourOid = Oid(OrigHead);
        var ourHead = repo.GetAnnotatedCommit(ourOid);
        var octo1Ref = repo.References.Lookup("refs/heads/octo1");
        theirHeads[0] = repo.GetAnnotatedCommit(octo1Ref);

        repo.Merge(theirHeads);

        this.AssertFileContents("MERGE_HEAD", "16f825815cfd20a07a75c71554e82d8eede0b061\n");
        AssertRefContents(repo, "ORIG_HEAD", OrigHead);
        this.AssertFileContents("MERGE_MODE", "no-ff");
        this.AssertFileContents("MERGE_MSG", "Merge branch 'octo1'\n");
    }

    [Fact]
    public void RemovedAfterFailure()
    {
        var repo = this.Repository!;
        var theirHeads = new GitAnnotatedCommit[1];
        var ourOid = Oid(OrigHead);
        var ourHead = repo.GetAnnotatedCommit(ourOid);
        var octo1Ref = repo.References.Lookup("refs/heads/octo1");
        theirHeads[0] = repo.GetAnnotatedCommit(octo1Ref);

        File.WriteAllText(Path.Join(repo.RepositoryPath, "index.lock"), "foo\n");

        Assert.Throws<GitIndexLockedException>(() => repo.Merge(theirHeads));

        Assert.False(File.Exists(Path.Join(repo.RepositoryPath, "MERGE_HEAD")));
        Assert.False(File.Exists(Path.Join(repo.RepositoryPath, "MERGE_MODE")));
        Assert.False(File.Exists(Path.Join(repo.RepositoryPath, "MERGE_MSG")));
    }

    [Fact]
    public void UnlockedAfterSuccess()
    {
        var repo = this.Repository!;
        var theirHeads = new GitAnnotatedCommit[1];
        var ourOid = Oid(OrigHead);
        var ourHead = repo.GetAnnotatedCommit(ourOid);
        var octo1Ref = repo.References.Lookup("refs/heads/octo1");
        theirHeads[0] = repo.GetAnnotatedCommit(octo1Ref);

        repo.Merge(theirHeads);

        Assert.False(File.Exists(Path.Join(repo.RepositoryPath, "index.lock")));
    }

    [Fact]
    public void UnlockedAfterConflict()
    {
        var repo = this.Repository!;
        var theirHeads = new GitAnnotatedCommit[1];
        var ourOid = Oid(OrigHead);
        var ourHead = repo.GetAnnotatedCommit(ourOid);
        var octo1Ref = repo.References.Lookup("refs/heads/octo1");
        theirHeads[0] = repo.GetAnnotatedCommit(octo1Ref);

        File.WriteAllText(Path.Join(repo.WorkingDirectory!, "new-in-octo1.txt"), "Conflicting file!\n\nMerge will fail!\n");

        Assert.Throws<GitCheckoutConflictException>(() => repo.Merge(theirHeads));

        Assert.False(File.Exists(Path.Join(repo.RepositoryPath, "index.lock")));
    }


    [Fact]
    public void IdFromHead()
    {
        var expectedId = Oid(Octo1Oid);

        var head0 = this.Repository!.GetAnnotatedCommitFromFetchHead(
            "refs/heads/" + Octo1Branch, "http://remote.url/repo.git", in expectedId);
        Assert.Equal(expectedId, head0.Id);

        var head1 = this.Repository.GetAnnotatedCommit(in expectedId);
        Assert.Equal(expectedId, head1.Id);

        var reference = this.Repository.References.Lookup("refs/heads/" + Octo1Branch);
        var head2 = this.Repository.GetAnnotatedCommit(reference);
        Assert.Equal(expectedId, head2.Id);
    }

    [Fact]
    public void HeadNotFound()
    {
        // Without a MERGE_HEAD file, the enumerable is empty
        Assert.Empty(this.Repository!.EnumerateMergeHeads());
    }

    [Fact]
    public void HeadInvalidOid()
    {
        this.WriteFileContents("MERGE_HEAD", "invalid-oid\n");

        Assert.Throws<GitMergeException>(() => this.Repository!.EnumerateMergeHeads().ToList());
    }

    [Fact]
    public void HeadForeachNoNewline()
    {
        this.WriteFileContents("MERGE_HEAD", TheirsSimpleOid);

        Assert.Throws<GitMergeException>(() => this.Repository!.EnumerateMergeHeads().ToList());
    }

    [Fact]
    public void HeadForeachOne()
    {
        this.WriteFileContents("MERGE_HEAD", TheirsSimpleOid + "\n");

        Assert.Equal([Oid(TheirsSimpleOid)], this.Repository!.EnumerateMergeHeads());
    }

    [Fact]
    public void HeadForeachOctopus()
    {
        this.WriteFileContents(
            "MERGE_HEAD",
            TheirsSimpleOid + "\n" + Octo1Oid + "\n" + Octo2Oid + "\n" + Octo3Oid + "\n" + Octo4Oid + "\n" + Octo5Oid + "\n");

        Assert.Equal(
            [Oid(TheirsSimpleOid), Oid(Octo1Oid), Oid(Octo2Oid), Oid(Octo3Oid), Oid(Octo4Oid), Oid(Octo5Oid)],
            this.Repository!.EnumerateMergeHeads());
    }

    // Managed extras

    [Fact]
    public void IdsBeforeABadLineAreEnumerated()
    {
        this.WriteFileContents("MERGE_HEAD", TheirsSimpleOid + "\n" + Octo1Oid);

        using var enumerator = this.Repository!.EnumerateMergeHeads().GetEnumerator();

        Assert.True(enumerator.MoveNext());
        Assert.Equal(Oid(TheirsSimpleOid), enumerator.Current);

        var e = Assert.Throws<GitMergeException>(() => enumerator.MoveNext());
        Assert.Equal("no EOL at line 2", e.Message);
    }

    [Fact]
    public void FromFetchHeadRemembersBranchAndUrl()
    {
        var id = Oid(Octo1Oid);

        var commit = this.Repository!.GetAnnotatedCommitFromFetchHead("refs/heads/octo1", "http://remote.url/repo.git", in id);

        Assert.Equal("refs/heads/octo1", commit.ReferenceName);
        Assert.Equal("refs/heads/octo1", commit.Description);
        Assert.Equal("http://remote.url/repo.git", commit.RemoteUrl);
    }
}
