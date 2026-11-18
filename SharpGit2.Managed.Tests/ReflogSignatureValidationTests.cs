using SharpGit2.Managed.Transaction;

namespace SharpGit2.Managed.Tests;

public class ReflogSignatureValidationTests : SharpGit2RepositoryTestBase
{
    private const string CommitId = "258f0e2a959a364e40ed6603d5d44fbb24765b10";

    public ReflogSignatureValidationTests()
    {
        this.InitSandbox(nameof(ReflogSignatureValidationTests), null, "testrepo.git");
    }

    /// <summary>
    /// Signatures that can only come from reading existing data, or from <c>default</c>: the constructor would refuse them.
    /// </summary>
    public static TheoryData<string> UnwritableSignatures => new()
    {
        "default",
        "empty",
        "bracket-in-name", // lenient parsing keeps a '<' inside the name; the old whitespace check let it through
    };

    private static GitSignature CreateUnwritable(string kind)
    {
        GitSignature signature = default;

        switch (kind)
        {
            case "empty":
                Assert.True(GitSignature.TryParseStored("<> 1 +0000", out signature));
                break;
            case "bracket-in-name":
                Assert.True(GitSignature.TryParseStored("A<B <a@b.c> 1700000000 +0000", out signature));
                break;
        }

        return signature;
    }

    private GitReference NewReference(string name)
    {
        return GitReference.Create(
            name,
            GitObjectID.Parse(CommitId, GitObjectIDType.SHA1),
            null);
    }

    [Theory(DisplayName = "Reference database: writes with an unwritable signature are rejected before anything changes")]
    [MemberData(nameof(UnwritableSignatures))]
    public void WriteRejectsUnwritableSignature(string kind)
    {
        var repo = this.Repository!;
        var signature = CreateUnwritable(kind);
        var reference = this.NewReference("refs/heads/unwritable");

        Assert.Throws<ArgumentException>(() => repo.ReferenceDatabase.Write(reference, true, signature, "message"));

        Assert.False(repo.ReferenceExists("refs/heads/unwritable"));
    }

    [Theory(DisplayName = "Reference database: renames with an unwritable signature are rejected and keep the old reference")]
    [MemberData(nameof(UnwritableSignatures))]
    public void RenameRejectsUnwritableSignature(string kind)
    {
        var repo = this.Repository!;
        var valid = new GitSignature("A U Thor", "author@example.com", DateTimeOffset.FromUnixTimeSeconds(1700000000));

        repo.ReferenceDatabase.Write(this.NewReference("refs/heads/original"), true, valid, "create");

        Assert.Throws<ArgumentException>(
            () => repo.ReferenceDatabase.Rename("refs/heads/original", "refs/heads/renamed", true, CreateUnwritable(kind), "rename"));

        Assert.True(repo.ReferenceExists("refs/heads/original"));
        Assert.False(repo.ReferenceExists("refs/heads/renamed"));
    }

    [Theory(DisplayName = "Transaction: an unwritable signature is rejected when it is set, not when the transaction commits")]
    [MemberData(nameof(UnwritableSignatures))]
    public void TransactionRejectsUnwritableSignature(string kind)
    {
        var repo = this.Repository!;
        var id = GitObjectID.Parse(CommitId, GitObjectIDType.SHA1);
        var valid = new GitSignature("A U Thor", "author@example.com", DateTimeOffset.FromUnixTimeSeconds(1700000000));

        using var transaction = new GitTransaction(repo);

        transaction.LockRef("refs/heads/in-transaction");

        var signature = CreateUnwritable(kind);

        Assert.Throws<ArgumentException>(
            () => transaction.SetTarget("refs/heads/in-transaction", in id, signature, "message"));
        Assert.Throws<ArgumentException>(
            () => transaction.SetSymbolicTarget("refs/heads/in-transaction", "refs/heads/other", signature, "message"));

        // The transaction is still usable with a valid signature.
        transaction.SetTarget("refs/heads/in-transaction", in id, valid, "message");
        transaction.Commit();

        Assert.True(repo.ReferenceExists("refs/heads/in-transaction"));
    }
}
