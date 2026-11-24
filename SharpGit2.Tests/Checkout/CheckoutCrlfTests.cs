using System.Text;

using SharpGit2.Managed.Checkout;

namespace SharpGit2.Managed.Tests.Checkout;

/// <summary>
/// Tests checkout with CRLF line ending conversion.
/// </summary>
public class CheckoutCrlfTests : CheckoutTestBase
{
    // Text files with CRLF and LF line endings
    private const string AllCrlfTextRaw = "crlf\r\ncrlf\r\ncrlf\r\ncrlf\r\n";
    private const string AllLfTextRaw = "lf\nlf\nlf\nlf\nlf\n";
    private const string MoreCrlfTextRaw = "crlf\r\ncrlf\r\nlf\ncrlf\r\ncrlf\r\n";
    private const string MoreLfTextRaw = "lf\nlf\ncrlf\r\nlf\nlf\n";
    private const string AllCrlfTextAsCrlf = AllCrlfTextRaw;
    private const string AllLfTextAsCrlf = "lf\r\nlf\r\nlf\r\nlf\r\nlf\r\n";
    private const string MoreCrlfTextAsCrlf = "crlf\r\ncrlf\r\nlf\r\ncrlf\r\ncrlf\r\n";
    private const string MoreLfTextAsLf = "lf\nlf\ncrlf\nlf\nlf\n";
    private const string MoreCrlfTextAsLf = "crlf\ncrlf\nlf\ncrlf\ncrlf\n";

    private const string FewUtf8CrlfRaw =
        "⚽The rest is ASCII01.\r\nThe rest is ASCII02.\r\nThe rest is ASCII03.\r\nThe rest is ASCII04.\r\n"
        + "The rest is ASCII05.\r\nThe rest is ASCII06.\r\nThe rest is ASCII07.\r\nThe rest is ASCII08.\r\n"
        + "The rest is ASCII09.\r\nThe rest is ASCII10.\r\nThe rest is ASCII11.\r\nThe rest is ASCII12.\r\n"
        + "The rest is ASCII13.\r\nThe rest is ASCII14.\r\nThe rest is ASCII15.\r\nThe rest is ASCII16.\r\n"
        + "The rest is ASCII17.\r\nThe rest is ASCII18.\r\nThe rest is ASCII19.\r\nThe rest is ASCII20.\r\n"
        + "The rest is ASCII21.\r\nThe rest is ASCII22.\r\n";

    private const string ManyUtf8CrlfRaw =
        "Lets sing!\r\n♫♪♬♩\r\nEat food\r\n\U0001F345\U0001F355\r\n";

    private static readonly string SysType = OperatingSystem.IsWindows() ? "windows" : "posix";

    private readonly GitCheckoutOptions force = new() { Strategy = GitCheckoutStrategy.Force };

    public CheckoutCrlfTests()
    {
        this.InitSandbox(nameof(CheckoutCrlfTests), null, "crlf");

        // Remove the content of the working directory, so the checkout writes over it
        foreach (string entry in Directory.EnumerateFileSystemEntries(this.P("crlf")))
        {
            if (Path.GetFileName(entry) != ".git")
            {
                File.Delete(entry);
            }
        }
    }

    // Asserts that the bytes of a file equal the expected content
    private void AssertFile(string expected, string path)
    {
        Assert.Equal(Encoding.UTF8.GetBytes(expected), File.ReadAllBytes(this.P(path)));
    }

    // Checks out with the given autocrlf and attributes, then checks the files
    private void TestCheckout(string autocrlf, string attrs)
    {
        var sandboxName = new StringBuilder("autocrlf_").Append(autocrlf);

        if (attrs.Length > 0)
        {
            sandboxName.Append(',');

            foreach (char c in attrs)
            {
                sandboxName.Append(c switch { ' ' => ',', '=' => '_', _ => c });
            }

            this.MakeFile("crlf/.gitattributes", $"* {attrs}\n");
        }

        this.Repo.Config.Set("core.autocrlf", autocrlf);

        string expectedDirectory = Fixture(Path.Combine("crlf_data", SysType + "_to_workdir", sandboxName.ToString()));

        this.Repo.CheckoutHead(this.force);

        // Compares each checked out file with its expected contents
        foreach (string actual in Directory.EnumerateFileSystemEntries(this.P("crlf")))
        {
            string name = Path.GetFileName(actual);

            if (name is ".git" or ".gitattributes")
            {
                continue;
            }

            string expected = Path.Combine(expectedDirectory, name);
            string details = $"filename={name}, system={SysType}, autocrlf={autocrlf}, attrs={{{attrs}}}";

            Assert.True(File.Exists(expected) && File.Exists(actual), details);
            Assert.True(File.ReadAllBytes(expected).AsSpan().SequenceEqual(File.ReadAllBytes(actual)), details);
        }
    }

    // Empties a directory in the working directory
    private void EmptyWorkdir(string name)
    {
        foreach (string entry in Directory.EnumerateFileSystemEntries(this.P(name)))
        {
            if (!Path.GetFileName(entry).StartsWith(".git", StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(entry);
            }
        }
    }

    [Fact]
    public void MatchesCoreGit()
    {
        string[] autocrlf = ["true", "false", "input"];
        string[] attrs =
        [
            "", "-crlf", "-text", "eol=crlf", "eol=lf",
            "text", "text eol=crlf", "text eol=lf",
            "text=auto", "text=auto eol=crlf", "text=auto eol=lf"
        ];

        foreach (string a in autocrlf)
        {
            foreach (string b in attrs)
            {
                this.EmptyWorkdir("crlf");
                this.TestCheckout(a, b);
            }
        }
    }

    [Fact]
    public void DetectCrlfAutocrlfFalse()
    {
        this.Repo.Config.Set("core.autocrlf", false);

        this.Repo.CheckoutHead(this.force);

        this.AssertFile(AllLfTextRaw, "crlf/all-lf");
        this.AssertFile(AllCrlfTextRaw, "crlf/all-crlf");
    }

    [Fact]
    public void AutocrlfFalseIndexSizeIsUnfilteredSize()
    {
        this.Repo.Config.Set("core.autocrlf", false);

        var index = this.Repo.Index;
        TickIndex(index);

        this.Repo.CheckoutHead(this.force);

        Assert.True(index.TryGetByPath("all-lf", 0, out var entry));
        Assert.Equal((uint)AllLfTextRaw.Length, entry.FileSize);

        Assert.True(index.TryGetByPath("all-crlf", 0, out entry));
        Assert.Equal((uint)AllCrlfTextRaw.Length, entry.FileSize);
    }

    [Fact]
    public void DetectCrlfAutocrlfTrue()
    {
        this.Repo.Config.Set("core.autocrlf", true);

        this.Repo.CheckoutHead(this.force);

        this.AssertFile(AllLfTextAsCrlf, "crlf/all-lf");
        this.AssertFile(AllCrlfTextRaw, "crlf/all-crlf");
    }

    [Fact]
    public void DetectCrlfAutocrlfTrueUtf8()
    {
        this.Repo.Config.Set("core.autocrlf", true);

        this.Repo.SetHead("refs/heads/master");
        this.Repo.CheckoutHead(this.force);

        this.AssertFile(FewUtf8CrlfRaw, "crlf/few-utf8-chars-lf");
        this.AssertFile(ManyUtf8CrlfRaw, "crlf/many-utf8-chars-lf");

        this.AssertFile(FewUtf8CrlfRaw, "crlf/few-utf8-chars-crlf");
        this.AssertFile(ManyUtf8CrlfRaw, "crlf/many-utf8-chars-crlf");
    }

    [Fact]
    public void AutocrlfTrueIndexSizeIsFilteredSize()
    {
        this.Repo.Config.Set("core.autocrlf", true);

        var index = this.Repo.Index;
        TickIndex(index);

        this.Repo.CheckoutHead(this.force);

        Assert.True(index.TryGetByPath("all-lf", 0, out var entry));
        Assert.Equal((uint)AllLfTextAsCrlf.Length, entry.FileSize);

        Assert.True(index.TryGetByPath("all-crlf", 0, out entry));
        Assert.Equal((uint)AllCrlfTextRaw.Length, entry.FileSize);
    }

    [Fact]
    public void WithIdent()
    {
        this.MakeFile(
            "crlf/.gitattributes",
            "*.txt text\n*.bin binary\n"
            + "*.crlf text eol=crlf\n"
            + "*.lf text eol=lf\n"
            + "*.ident text ident\n"
            + "*.identcrlf ident text eol=crlf\n"
            + "*.identlf ident text eol=lf\n");

        this.Repo.Config.Set("core.autocrlf", true);

        // Add files with $Id$
        this.MakeFile("crlf/lf.ident", AllLfTextRaw + "\n$Id: initial content$\n");
        this.MakeFile("crlf/crlf.ident", AllCrlfTextRaw + "\r\n$Id$\r\n\r\n");
        this.MakeFile("crlf/more1.identlf", "$Id$\n" + MoreLfTextRaw);
        this.MakeFile("crlf/more2.identcrlf", "\r\n$Id: $\r\n" + MoreCrlfTextRaw);

        var index = this.Repo.Index;
        index.AddByPath("lf.ident");
        index.AddByPath("crlf.ident");
        index.AddByPath("more1.identlf");
        index.AddByPath("more2.identcrlf");
        this.CommitFromIndex("Some ident files\n");

        this.Repo.CheckoutHead(this.force);

        // Check that the blobs have $Id$
        Assert.True(index.TryGetByPath("lf.ident", 0, out var entry));
        Assert.Equal(
            AllLfTextRaw + "\n$Id$\n",
            Encoding.UTF8.GetString(this.Repo.Objects.LookupBlob(in entry.Id).GetRawContent().Span));

        Assert.True(index.TryGetByPath("more2.identcrlf", 0, out entry));
        Assert.Equal(
            "\n$Id$\n" + MoreCrlfTextAsLf,
            Encoding.UTF8.GetString(this.Repo.Objects.LookupBlob(in entry.Id).GetRawContent().Span));

        // Check that the file system is untouched at first, like core git
        this.AssertFile(AllLfTextRaw + "\n$Id: initial content$\n", "crlf/lf.ident");

        // Check that a forced checkout writes them correctly
        File.Delete(this.P("crlf/lf.ident"));
        File.Delete(this.P("crlf/crlf.ident"));
        File.Delete(this.P("crlf/more1.identlf"));
        File.Delete(this.P("crlf/more2.identcrlf"));

        this.Repo.CheckoutHead(this.force);

        this.AssertFile(
            AllLfTextAsCrlf + "\r\n$Id: fcf6d4d9c212dc66563b1171b1cd99953c756467 $\r\n",
            "crlf/lf.ident");
        this.AssertFile(
            AllCrlfTextRaw + "\r\n$Id: f2c66ad9b2b5a734d9bf00d5000cc10a62b8a857 $\r\n\r\n",
            "crlf/crlf.ident");

        this.AssertFile(
            "$Id: f7830382dac1f1583422be5530fdfbd26289431b $\n" + MoreLfTextAsLf,
            "crlf/more1.identlf");

        this.AssertFile(
            "\r\n$Id: 74677a68413012ce8d7e7cfc3f12603df3a3eac4 $\r\n" + MoreCrlfTextAsCrlf,
            "crlf/more2.identcrlf");
    }

    // Commits the current index with the given message
    private void CommitFromIndex(string message)
    {
        var index = this.Repo.Index;
        var treeId = index.WriteTree();
        var signature = new GitSignature("Libgit2 Tester", "libgit2-test@github.com", DateTimeOffset.UtcNow);

        GitObjectID[] parents = this.Repo.GetHead() is { } head ? [head.Peel(GitObjectType.Commit).ObjectID] : [];

        this.Repo.CreateCommitInternal("HEAD", signature, signature, message, null, in treeId, parents, true);
    }

    [Fact]
    public void AutocrlfFalseNoAttrs()
    {
        this.Repo.Config.Set("core.autocrlf", false);

        this.Repo.CheckoutHead(this.force);

        this.AssertFile(AllLfTextRaw, "crlf/all-lf");
        this.AssertFile(AllCrlfTextRaw, "crlf/all-crlf");
    }

    [Fact]
    public void AutocrlfTrueNoAttrs()
    {
        this.Repo.Config.Set("core.autocrlf", true);

        this.Repo.CheckoutHead(this.force);

        this.AssertFile(AllLfTextAsCrlf, "crlf/all-lf");
        this.AssertFile(AllCrlfTextAsCrlf, "crlf/all-crlf");
    }

    [Fact]
    public void AutocrlfInputNoAttrs()
    {
        this.Repo.Config.Set("core.autocrlf", "input");

        this.Repo.CheckoutHead(this.force);

        this.AssertFile(AllLfTextRaw, "crlf/all-lf");
        this.AssertFile(AllCrlfTextRaw, "crlf/all-crlf");
    }

    [Fact]
    public void AutocrlfFalseTextAutoAttr()
    {
        this.MakeFile("crlf/.gitattributes", "* text=auto\n");

        this.Repo.Config.Set("core.autocrlf", false);

        this.Repo.CheckoutHead(this.force);

        if (OperatingSystem.IsWindows())
        {
            this.AssertFile(AllLfTextAsCrlf, "crlf/all-lf");
            this.AssertFile(AllCrlfTextAsCrlf, "crlf/all-crlf");
        }
        else
        {
            this.AssertFile(AllLfTextRaw, "crlf/all-lf");
            this.AssertFile(AllCrlfTextRaw, "crlf/all-crlf");
        }
    }

    [Fact]
    public void AutocrlfTrueTextAutoAttr()
    {
        this.MakeFile("crlf/.gitattributes", "* text=auto\n");

        this.Repo.Config.Set("core.autocrlf", true);

        this.Repo.CheckoutHead(this.force);

        this.AssertFile(AllLfTextAsCrlf, "crlf/all-lf");
        this.AssertFile(AllCrlfTextAsCrlf, "crlf/all-crlf");
    }

    [Fact]
    public void AutocrlfInputTextAutoAttr()
    {
        this.MakeFile("crlf/.gitattributes", "* text=auto\n");

        this.Repo.Config.Set("core.autocrlf", "input");

        this.Repo.CheckoutHead(this.force);

        this.AssertFile(AllLfTextRaw, "crlf/all-lf");
        this.AssertFile(AllCrlfTextRaw, "crlf/all-crlf");
    }

    [Fact]
    public void CanWriteEmptyFile()
    {
        this.Repo.Config.Set("core.autocrlf", true);

        this.Repo.SetHead("refs/heads/empty-files");
        this.Repo.CheckoutHead(this.force);

        this.AssertFile("", "crlf/test1.txt");

        this.AssertFile("test2.txt's content\r\n", "crlf/test2.txt");

        this.AssertFile("", "crlf/test3.txt");
    }
}
