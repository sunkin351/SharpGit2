using SharpGit2.Managed.ObjectDB;

namespace SharpGit2.Managed.Tests.Checkout;

/// <summary>
/// Tests checking out binary files with Unicode names.
/// </summary>
public class CheckoutBinaryUnicodeTests : CheckoutTestBase
{
    public CheckoutBinaryUnicodeTests()
    {
        this.InitSandbox(nameof(CheckoutBinaryUnicodeTests), null, "binaryunicode");
    }

    // Checks out the repository and checks the result
    private void ExecuteTest()
    {
        var commit = (GitCommit)this.LookupReference("refs/heads/branch1");

        this.Repo.CheckoutTree(commit.GetTree());

        // Check that lenna.jpg was checked out correctly
        Assert.Equal(
            GitObjectID.Parse("8ab005d890fe53f65eda14b23672f60d9f4ec5a1"),
            GitObjectDatabase.Hash(this.P("binaryunicode/lenna.jpg"), GitObjectType.Blob));

        // The text file should be checked out correctly
        Assert.Equal(
            GitObjectID.Parse("965b223880dd4249e2c66a0cc0b4cffe1dc40f5a"),
            GitObjectDatabase.Hash(this.P("binaryunicode/utf16_withbom_noeol_crlf.txt"), GitObjectType.Blob));
    }

    [Fact]
    public void Noautocrlf()
    {
        this.Repo.Config.Set("core.autocrlf", false);
        this.ExecuteTest();
    }

    [Fact]
    public void Autocrlf()
    {
        this.Repo.Config.Set("core.autocrlf", true);
        this.ExecuteTest();
    }
}
