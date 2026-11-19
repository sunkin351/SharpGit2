using System.Text;

using SharpGit2.Managed.Index;

namespace SharpGit2.Managed.Tests.Index;

/// <summary>
/// What adding a file to the index stores, for every combination of core.autocrlf, core.safecrlf and attributes,
/// checked against the expectations made with git. Filter errors are a <see cref="GitException"/>
/// with the same message.
/// </summary>
public sealed class IndexCrlfTests : SharpGit2RepositoryTestBase
{
    private const string FileContentsLf = "one\ntwo\nthree\nfour\n";
    private const string FileContentsCrlf = "one\r\ntwo\r\nthree\r\nfour\r\n";
    private const string FileOidLf = "f384549cbeb481e437091320de6d1f2e15e11b4a";
    private const string FileOidCrlf = "7fbf4d847b191141d80f30c8ab03d2ad4cd543a9";

    // Text files with CRLF and LF line endings
    private const string AllCrlfTextRaw = "crlf\r\ncrlf\r\ncrlf\r\ncrlf\r\n";
    private const string AllLfTextRaw = "lf\nlf\nlf\nlf\nlf\n";
    private const string MoreCrlfTextRaw = "crlf\r\ncrlf\r\nlf\ncrlf\r\ncrlf\r\n";
    private const string MoreLfTextRaw = "lf\nlf\ncrlf\r\nlf\nlf\n";

    private static readonly string SysType = OperatingSystem.IsWindows() ? "windows" : "posix";

    // The native line endings (core.eol=native): the contents a new file has on this system
    private static readonly string NativeContents = OperatingSystem.IsWindows() ? FileContentsCrlf : FileContentsLf;

    private readonly string workdir;

    public IndexCrlfTests()
    {
        this.CreateSandbox(nameof(IndexCrlfTests), null);
        this.workdir = Path.Combine(this.SandboxPath, "crlf");
        this.Repository = GitRepository.InitRepository(this.workdir, false);
    }

    private GitRepository Repo => this.Repository!;

    private GitIndex Index => this.Repo.Index;

    private void MakeFile(string name, string contents) => File.WriteAllText(Path.Combine(this.workdir, name), contents);

    private GitObjectID AddAndGetId(string name)
    {
        this.Index.AddByPath(name);
        Assert.True(this.Index.TryGetByPath(name, 0, out var entry));
        return entry.Id;
    }

    private void SetUpWorkingDir()
    {
        foreach (string entry in Directory.EnumerateFileSystemEntries(this.workdir))
        {
            if (!Path.GetFileName(entry).Equals(".git", StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(entry);
            }
        }

        foreach (string file in Directory.EnumerateFiles(Fixture("crlf")))
        {
            string name = Path.GetFileName(file);

            if (name is not (".gitted" or ".gitattributes"))
            {
                File.Copy(file, Path.Combine(this.workdir, name));
            }
        }
    }

    private void TestAddIndex(string safecrlf, string autocrlf, string attrs)
    {
        var sandboxName = new StringBuilder("autocrlf_").Append(autocrlf).Append(",safecrlf_").Append(safecrlf);

        if (attrs.Length > 0)
        {
            sandboxName.Append(',');

            foreach (char c in attrs)
            {
                sandboxName.Append(c switch { ' ' => ',', '=' => '_', _ => c });
            }

            this.MakeFile(".gitattributes", $"* {attrs}\n");
        }

        this.Repo.Config.Set("core.safecrlf", safecrlf);
        this.Repo.Config.Set("core.autocrlf", autocrlf);
        this.Repo.FlushAttributeCache();

        this.Index.Clear();

        string expectedDirectory = Fixture(Path.Combine("crlf_data", SysType + "_to_odb", sandboxName.ToString()));

        foreach (string actual in Directory.EnumerateFileSystemEntries(this.workdir))
        {
            string name = Path.GetFileName(actual);

            if (name is ".git" or ".gitattributes")
            {
                continue;
            }

            string expected = Path.Combine(expectedDirectory, name);
            string details = $"filename={name}, system={SysType}, autocrlf={autocrlf}, safecrlf={safecrlf}, attrs={{{attrs}}}";

            if (File.Exists(expected))
            {
                var id = this.AddAndGetId(name);
                var blob = this.Repo.Objects.LookupBlob(in id);

                Assert.True(blob.TryGetSpan(out var content), details);
                Assert.True(content.SequenceEqual(File.ReadAllBytes(expected)), details);
            }
            else if (File.Exists(expected + ".fail"))
            {
                string message = File.ReadAllText(expected + ".fail").TrimEnd();

                var exception = Assert.ThrowsAny<GitException>(() => this.Index.AddByPath(name));
                Assert.True(exception.Message == message, $"{details}: \"{exception.Message}\" is not \"{message}\"");
            }
            else
            {
                Assert.Fail($"unexpected index failure: {details}");
            }
        }
    }

    [Fact]
    public void MatchesCoreGit()
    {
        string[] safecrlf = ["true", "false", "warn"];
        string[] autocrlf = ["true", "false", "input"];
        string[] attrs =
        [
            "", "-crlf", "-text", "eol=crlf", "eol=lf",
            "text", "text eol=crlf", "text eol=lf",
            "text=auto", "text=auto eol=crlf", "text=auto eol=lf"
        ];

        foreach (string a in safecrlf)
        {
            foreach (string b in autocrlf)
            {
                foreach (string c in attrs)
                {
                    this.SetUpWorkingDir();
                    this.TestAddIndex(a, b, c);
                }
            }
        }
    }

    [Fact]
    public void AutocrlfFalseNoAttrs()
    {
        this.Repo.Config.Set("core.autocrlf", false);
        this.MakeFile("newfile.txt", NativeContents);

        Assert.Equal(OperatingSystem.IsWindows() ? FileOidCrlf : FileOidLf, this.AddAndGetId("newfile.txt").ToString());
    }

    [Fact]
    public void AutocrlfTrueNoAttrs()
    {
        this.Repo.Config.Set("core.autocrlf", true);
        this.MakeFile("newfile.txt", NativeContents);

        Assert.Equal(FileOidLf, this.AddAndGetId("newfile.txt").ToString());
    }

    [Fact]
    public void AutocrlfInputNoAttrs()
    {
        this.Repo.Config.Set("core.autocrlf", "input");
        this.MakeFile("newfile.txt", NativeContents);

        Assert.Equal(FileOidLf, this.AddAndGetId("newfile.txt").ToString());
    }

    // The text=auto attribute, with core.autocrlf false and with it true
    [Theory]
    [InlineData("false")]
    [InlineData("input")]
    public void TextAutoAttr(string autocrlf)
    {
        this.MakeFile(".gitattributes", "* text=auto\n");
        this.Repo.Config.Set("core.autocrlf", autocrlf);
        this.MakeFile("newfile.txt", NativeContents);

        Assert.Equal(FileOidLf, this.AddAndGetId("newfile.txt").ToString());
    }

    // safecrlf true with core.autocrlf input, with the text=auto attribute and without any attribute
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SafecrlfTrueAutocrlfInput(bool textAutoAttr)
    {
        if (textAutoAttr)
        {
            this.MakeFile(".gitattributes", "* text=auto\n");
        }

        this.Repo.Config.Set("core.autocrlf", "input");
        this.Repo.Config.Set("core.safecrlf", true);

        this.MakeFile("newfile.txt", FileContentsLf);
        Assert.Equal(FileOidLf, this.AddAndGetId("newfile.txt").ToString());

        this.MakeFile("newfile2.txt", FileContentsCrlf);
        Assert.ThrowsAny<GitException>(() => this.Index.AddByPath("newfile2.txt"));
    }

    [Fact]
    public void SafecrlfTrueNoAttrs()
    {
        this.Repo.Config.Set("core.autocrlf", true);
        this.Repo.Config.Set("core.safecrlf", true);

        this.MakeFile("newfile.txt", AllLfTextRaw);
        Assert.ThrowsAny<GitException>(() => this.Index.AddByPath("newfile.txt"));

        this.MakeFile("newfile.txt", AllCrlfTextRaw);
        this.Index.AddByPath("newfile.txt");

        this.MakeFile("newfile.txt", MoreCrlfTextRaw);
        Assert.ThrowsAny<GitException>(() => this.Index.AddByPath("newfile.txt"));

        this.MakeFile("newfile.txt", MoreLfTextRaw);
        Assert.ThrowsAny<GitException>(() => this.Index.AddByPath("newfile.txt"));
    }
}
