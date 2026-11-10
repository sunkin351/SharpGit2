using System.Text;

using SharpGit2.Managed.Index;

namespace SharpGit2.Managed.Tests.Index;

/// <summary>
/// Tests of index extensions.
/// </summary>
public class IndexExtensionTests : SharpGit2RepositoryTestBase
{
    private const string Signature = "TEST";
    private static readonly byte[] Data1 = Encoding.ASCII.GetBytes("This data is for testing purposes ONLY.\0");
    private static readonly byte[] Data2 = Encoding.ASCII.GetBytes("This data has been overwritten.\0");

    private readonly GitIndex index;

    public IndexExtensionTests()
    {
        this.InitSandbox(nameof(IndexExtensionTests), null, "testrepo");
        this.index = this.Repository.Index;
    }

    [Fact]
    public void Nonexistant()
    {
        Assert.False(this.index.TryGetExtension(Signature, out _));
        Assert.False(this.index.RemoveExtension(Signature));
    }

    [Fact]
    public void Add()
    {
        this.index.SetExtension(Signature, Data1);

        Assert.True(this.index.TryGetExtension(Signature, out var data));
        Assert.Equal(Data1, data);
    }

    [Fact]
    public void Overwrite()
    {
        this.index.SetExtension(Signature, Data1);
        Assert.True(this.index.TryGetExtension(Signature, out var data));
        Assert.Equal(Data1, data);

        this.index.SetExtension(Signature, Data2);
        Assert.True(this.index.TryGetExtension(Signature, out data));
        Assert.Equal(Data2, data);
    }

    [Fact]
    public void Remove()
    {
        this.index.SetExtension(Signature, Data1);
        Assert.True(this.index.TryGetExtension(Signature, out var data));
        Assert.Equal(Data1, data);

        Assert.True(this.index.RemoveExtension(Signature));
        Assert.False(this.index.TryGetExtension(Signature, out _));
    }

    [Fact]
    public void WriteRead()
    {
        this.index.SetExtension(Signature, Data1);

        this.index.Write();
        this.index.Clear();

        this.index.Read(true);

        Assert.True(this.index.TryGetExtension(Signature, out var data));
        Assert.Equal(Data1, data);
    }

    [Fact]
    public void LookupReturnsACopy()
    {
        this.index.SetExtension(Signature, Data1);

        Assert.True(this.index.TryGetExtension(Signature, out var data));
        data[0] = 0;

        Assert.True(this.index.TryGetExtension(Signature, out data));
        Assert.Equal(Data1, data);
    }

    [Fact]
    public void SignatureMustBeFourAsciiCharacters()
    {
        Assert.Throws<ArgumentException>(() => this.index.SetExtension("TES", Data1));
        Assert.Throws<ArgumentException>(() => this.index.SetExtension("TESTS", Data1));
        Assert.Throws<ArgumentException>(() => this.index.SetExtension("TÉST", Data1));
    }
}
