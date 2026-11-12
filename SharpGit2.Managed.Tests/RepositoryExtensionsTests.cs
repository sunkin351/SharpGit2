using System.Collections.Immutable;

using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.ReferenceDB;
using SharpGit2.Managed.ReferenceDB.RefTable;
using SharpGit2.Managed.Tests.Config;

namespace SharpGit2.Managed.Tests;

/// <summary>
/// The repository format (<c>core.repositoryformatversion</c> and <c>extensions.*</c>) checked when a repository is
/// opened.
/// </summary>
/// <remarks>
/// Part of the search path collection: some tests put format settings into a faked global configuration.
/// </remarks>
[Collection(SearchPathCollection.Name)]
public class RepositoryExtensionsTests : SharpGit2RepositoryTestBase
{
    private readonly string home;
    private readonly FakeSearchPaths searchPaths;

    public RepositoryExtensionsTests(ITestOutputHelper output)
    {
        this.CreateSandbox(nameof(RepositoryExtensionsTests), GetTestName(output));

        this.home = Path.Combine(this.SandboxPath, "home");
        Directory.CreateDirectory(this.home);
        this.searchPaths = new FakeSearchPaths(this.home);

        this.InitSandbox("empty_bare.git");

        this.Repository.Config.Set("core.repositoryformatversion", 1);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        this.searchPaths.Dispose();

        GitRepository.SetUserExtensions([]);
    }

    private GitRepository OpenRepository()
    {
        return GitRepository.Open(this.SandboxPath);
    }

    private void WriteGlobalConfig(string contents)
    {
        File.WriteAllText(Path.Combine(this.home, ".gitconfig"), contents);
    }

    private void AppendToRepositoryConfig(string contents)
    {
        File.AppendAllText(Path.Combine(this.SandboxPath, "config"), contents);
    }

    private void WriteRepositoryFile(string name, string contents)
    {
        File.WriteAllText(Path.Combine(this.SandboxPath, name), contents);
    }

    #region Only the repository's own configuration is read (read_repository_format)

    [Fact]
    public void GlobalFormatVersionIsIgnored()
    {
        // Without a local version, a global one used to be read and rejected as unsupported
        Assert.True(this.Repository!.Config.DeleteEntry("core.repositoryformatversion"));
        this.WriteGlobalConfig("[core]\n\trepositoryformatversion = 2\n");

        using var repo = this.OpenRepository();

        Assert.Equal(2, repo.Config.GetInt32("core.repositoryformatversion"));
    }

    [Fact]
    public void GlobalObjectFormatIsIgnored()
    {
        this.WriteGlobalConfig("[extensions]\n\tobjectformat = sha256\n");

        using var repo = this.OpenRepository();

        Assert.Equal(GitObjectIDType.SHA1, repo.ObjectIdType);
    }

    [Fact]
    public void WorktreeConfigFormatVersionIsIgnored()
    {
        // config.worktree is a level of the repository's configuration, but not the repository's own file
        this.Repository!.Config.Set("extensions.worktreeconfig", true);
        this.WriteRepositoryFile("config.worktree", "[core]\n\trepositoryformatversion = 2\n");

        using var repo = this.OpenRepository();

        Assert.Equal(2, repo.Config.GetInt32("core.repositoryformatversion"));
    }

    [Theory]
    [InlineData("gitdir:/")]
    [InlineData("onbranch:master")]
    public void ConditionalIncludesAreIgnored(string condition)
    {
        this.Repository!.Config.Set($"includeIf.{condition}.path", "format");
        this.WriteRepositoryFile("format", "[core]\n\trepositoryformatversion = 2\n");

        using var repo = this.OpenRepository();

        // The condition does match, the include is only skipped for the format check
        Assert.Equal(2, repo.Config.GetInt32("core.repositoryformatversion"));
    }

    [Fact]
    public void PlainIncludesAreRead()
    {
        // Unconditional includes are followed when the configuration is opened without a repository
        this.Repository!.Config.Set("include.path", "format");
        this.WriteRepositoryFile("format", "[core]\n\trepositoryformatversion = 2\n");

        Assert.ThrowsAny<GitException>(this.OpenRepository);
    }

    [Fact]
    public void MissingConfigIsVersionZero()
    {
        this.Repository!.Dispose();
        this.Repository = null;
        File.Delete(Path.Combine(this.SandboxPath, "config"));

        using var repo = GitRepository.OpenBare(this.SandboxPath);

        Assert.Equal(GitObjectIDType.SHA1, repo.ObjectIdType);
    }

    #endregion

    #region Port of tests/libgit2/repo/extensions.c

    [Fact]
    public void Builtin()
    {
        this.Repository!.Config.Set("extensions.noop", "foobar");

        using var extended = this.OpenRepository();

        Assert.EndsWith("/", extended.RepositoryPath);
    }

    [Fact]
    public void NegateBuiltin()
    {
        this.Repository!.Config.Set("extensions.noop", "foobar");

        GitRepository.SetUserExtensions(["foo", "!noop", "baz"]);

        Assert.ThrowsAny<GitException>(this.OpenRepository);
    }

    [Fact]
    public void Unsupported()
    {
        this.Repository!.Config.Set("extensions.unknown", "foobar");

        Assert.ThrowsAny<GitException>(this.OpenRepository);
    }

    [Fact]
    public void AddsExtension()
    {
        this.Repository!.Config.Set("extensions.newextension", "foobar");

        GitRepository.SetUserExtensions(["foo", "!noop", "newextension", "baz"]);

        using var extended = this.OpenRepository();

        Assert.EndsWith("/", extended.RepositoryPath);
    }

    [Fact]
    public void PreciousObjects()
    {
        this.Repository!.Config.Set("extensions.preciousObjects", "true");

        using var extended = this.OpenRepository();
    }

    [Fact]
    public void RelativeWorktrees()
    {
        this.Repository!.Config.Set("extensions.relativeWorktrees", "true");

        using var extended = this.OpenRepository();
    }

    #endregion

    #region Extension check regressions (check_extensions)

    [Fact]
    public void UnsupportedAfterBuiltinIsRejected()
    {
        // The check used to stop at the first known extension
        this.Repository!.Config.Set("extensions.noop", "foobar");
        this.Repository!.Config.Set("extensions.unknown", "foobar");

        var e = Assert.ThrowsAny<GitException>(this.OpenRepository);

        Assert.Equal("unsupported extension name extensions.unknown", e.Message);
    }

    [Fact]
    public void UnsupportedAfterUserExtensionIsRejected()
    {
        this.Repository!.Config.Set("extensions.newextension", "foobar");
        this.Repository!.Config.Set("extensions.unknown", "foobar");

        GitRepository.SetUserExtensions(["newextension"]);

        Assert.ThrowsAny<GitException>(this.OpenRepository);
    }

    [Fact]
    public void RejectionWinsOverSupport()
    {
        // Extensions are checked in sorted order, so "!newextension" comes before "newextension"
        this.Repository!.Config.Set("extensions.newextension", "foobar");

        GitRepository.SetUserExtensions(["newextension", "!newextension"]);

        Assert.ThrowsAny<GitException>(this.OpenRepository);
    }

    [Fact]
    public void ExtensionWithSubsectionIsUnsupported()
    {
        // "extensions.noop.x" isn't "extensions.noop"
        this.Repository!.Config.Set("extensions.noop.x", "foobar");

        Assert.ThrowsAny<GitException>(this.OpenRepository);
    }

    [Fact]
    public void ExtensionsAreIgnoredAtVersionZero()
    {
        this.Repository!.Config.Set("core.repositoryformatversion", 0);
        this.Repository!.Config.Set("extensions.unknown", "foobar");

        using var repo = this.OpenRepository();
    }

    [Fact]
    public void OpenBareChecksExtensions()
    {
        this.Repository!.Config.Set("extensions.unknown", "foobar");

        Assert.ThrowsAny<GitException>(() => GitRepository.OpenBare(this.SandboxPath));
    }

    [Fact]
    public void GlobalUnsupportedExtensionIsIgnored()
    {
        this.WriteGlobalConfig("[extensions]\n\tunknown = foobar\n");

        using var repo = this.OpenRepository();
    }

    [Fact]
    public void ReinitChecksExtensions()
    {
        // Checks the extensions of the existing configuration
        this.Repository!.Config.Set("extensions.unknown", "foobar");

        Assert.ThrowsAny<GitException>(() => GitRepository.InitRepository(this.SandboxPath, true));
    }

    #endregion

    #region Port of tests/libgit2/repo/objectformat.c (opening)

    [Fact]
    public void ObjectFormatUnspecified()
    {
        using var other = this.OpenRepository();

        Assert.Equal(GitObjectIDType.SHA1, other.ObjectIdType);
    }

    [Fact]
    public void ObjectFormatSha1()
    {
        this.Repository!.Config.Set("extensions.objectformat", "sha1");

        using var other = this.OpenRepository();

        Assert.Equal(GitObjectIDType.SHA1, other.ObjectIdType);
    }

    [Fact]
    public void ObjectFormatSha256()
    {
        this.Repository!.Config.Set("extensions.objectformat", "sha256");

        using var other = this.OpenRepository();

        Assert.Equal(GitObjectIDType.SHA256, other.ObjectIdType);
    }

    [Fact]
    public void ObjectFormatInvalid()
    {
        this.Repository!.Config.Set("extensions.objectformat", "bogus");

        var e = Assert.ThrowsAny<GitException>(this.OpenRepository);

        Assert.Equal("unknown object format 'bogus'", e.Message);
    }

    #endregion

    #region Object format regressions (load_objectformat)

    [Theory]
    [InlineData("SHA1")]
    [InlineData("Sha256")]
    [InlineData("default")]
    [InlineData("Default")]
    [InlineData("0")]
    [InlineData("1")]
    [InlineData("sha1 , sha256")]
    public void ObjectFormatNamesAreExact(string value)
    {
        // Was parsed with Enum.TryParse(ignoreCase: true), which also takes enum member names and numbers
        this.Repository!.Config.Set("extensions.objectformat", value);

        var e = Assert.ThrowsAny<GitException>(this.OpenRepository);

        Assert.Equal($"unknown object format '{value}'", e.Message);
    }

    [Fact]
    public void ObjectFormatWithoutValue()
    {
        // A value-less key is reported as a missing value
        this.AppendToRepositoryConfig("[extensions]\n\tobjectformat\n");

        var e = Assert.ThrowsAny<GitException>(this.OpenRepository);

        Assert.Equal("missing value for 'extensions.objectformat'", e.Message);
    }

    [Fact]
    public void ObjectFormatIsIgnoredAtVersionZero()
    {
        this.Repository!.Config.Set("core.repositoryformatversion", 0);
        this.Repository!.Config.Set("extensions.objectformat", "sha256");

        using var other = this.OpenRepository();

        Assert.Equal(GitObjectIDType.SHA1, other.ObjectIdType);
    }

    #endregion

    #region Ref storage (load_refstorage_format)

    [Fact]
    public void RefStorageExtension()
    {
        // The refstorage extension is read when opening the repository
        this.Repository!.Config.Set("extensions.refStorage", "files");

        using (this.OpenRepository())
        {
        }

        this.Repository!.Config.Set("extensions.refStorage", "garbage");

        var e = Assert.ThrowsAny<GitException>(this.OpenRepository);

        Assert.Equal("unknown refstorage format 'garbage'", e.Message);
    }

    [Fact]
    public void RefStorageReftableSelectsTheReftableBackend()
    {
        this.Repository!.Config.Set("extensions.refStorage", "reftable");

        using var other = this.OpenRepository();

        Assert.Equal(GitReferenceDatabaseType.Reftable, other.ReferenceDatabaseType);
        Assert.IsType<GitReferenceDatabaseReftableBackend>(other.ReferenceDatabase.Backend);
    }

    [Fact]
    public void RefStorageFilesSelectsTheFilesBackend()
    {
        this.Repository!.Config.Set("extensions.refStorage", "files");

        using var other = this.OpenRepository();

        Assert.Equal(GitReferenceDatabaseType.Files, other.ReferenceDatabaseType);
        Assert.IsType<GitReferenceDatabaseFileSystemBackend>(other.ReferenceDatabase.Backend);
    }

    [Theory]
    [InlineData("Files")]
    [InlineData("FILES")]
    [InlineData("Reftable")]
    public void RefStorageNamesAreExact(string value)
    {
        this.Repository!.Config.Set("extensions.refStorage", value);

        var e = Assert.ThrowsAny<GitException>(this.OpenRepository);

        Assert.Equal($"unknown refstorage format '{value}'", e.Message);
    }

    [Fact]
    public void RefStorageWithoutValue()
    {
        this.AppendToRepositoryConfig("[extensions]\n\trefStorage\n");

        var e = Assert.ThrowsAny<GitException>(this.OpenRepository);

        Assert.Equal("missing value for 'extensions.refstorage'", e.Message);
    }

    [Fact]
    public void RefStorageIsIgnoredAtVersionZero()
    {
        this.Repository!.Config.Set("core.repositoryformatversion", 0);
        this.Repository!.Config.Set("extensions.refStorage", "garbage");

        using var other = this.OpenRepository();
    }

    #endregion

    #region Port of tests/libgit2/core/opts.c (extensions_*)

    [Fact]
    public void ExtensionsQuery()
    {
        Assert.Equal(
            ["noop", "objectformat", "preciousobjects", "refstorage", "relativeworktrees", "worktreeconfig"],
            GitRepository.SupportedExtensions);
    }

    [Fact]
    public void ExtensionsAdd()
    {
        GitRepository.SetUserExtensions(["foo"]);

        Assert.Equal(
            ["foo", "noop", "objectformat", "preciousobjects", "refstorage", "relativeworktrees", "worktreeconfig"],
            GitRepository.SupportedExtensions);
    }

    [Fact]
    public void ExtensionsRemove()
    {
        GitRepository.SetUserExtensions(["bar", "!negate", "!noop", "baz"]);

        Assert.Equal(
            ["bar", "baz", "objectformat", "preciousobjects", "refstorage", "relativeworktrees", "worktreeconfig"],
            GitRepository.SupportedExtensions);
    }

    [Fact]
    public void ExtensionsUniq()
    {
        GitRepository.SetUserExtensions(["foo", "noop", "bar", "bar", "foo", "objectformat"]);

        Assert.Equal(
            ["bar", "foo", "noop", "objectformat", "preciousobjects", "refstorage", "relativeworktrees", "worktreeconfig"],
            GitRepository.SupportedExtensions);
    }

    #endregion

    #region SetUserExtensions

    [Fact]
    public void SetUserExtensionsReplacesThePreviousList()
    {
        GitRepository.SetUserExtensions(["foo", "!noop"]);
        GitRepository.SetUserExtensions(["bar"]);

        Assert.Contains("noop", GitRepository.SupportedExtensions);
        Assert.Contains("bar", GitRepository.SupportedExtensions);
        Assert.DoesNotContain("foo", GitRepository.SupportedExtensions);

        GitRepository.SetUserExtensions([]);

        Assert.Equal(
            ["noop", "objectformat", "preciousobjects", "refstorage", "relativeworktrees", "worktreeconfig"],
            GitRepository.SupportedExtensions);
    }

    [Fact]
    public void SetUserExtensionsRejectsNullAndEmptyNames()
    {
        GitRepository.SetUserExtensions(["foo"]);

        Assert.Throws<ArgumentNullException>(() => GitRepository.SetUserExtensions(null!));
        Assert.ThrowsAny<ArgumentException>(() => GitRepository.SetUserExtensions(["bar", null!]));
        Assert.Throws<ArgumentException>(() => GitRepository.SetUserExtensions(["bar", ""]));

        // A rejected list doesn't replace the current one
        Assert.Contains("foo", GitRepository.SupportedExtensions);
        Assert.DoesNotContain("bar", GitRepository.SupportedExtensions);
    }

    [Fact]
    public void SupportedExtensionsIsASnapshot()
    {
        var before = GitRepository.SupportedExtensions;

        GitRepository.SetUserExtensions(["foo"]);

        Assert.DoesNotContain("foo", before);
        Assert.Contains("foo", GitRepository.SupportedExtensions);
    }

    [Fact]
    public void UserExtensionsAreCaseSensitive()
    {
        // Configuration keys are stored lowercase, so a name with uppercase letters never matches
        this.Repository!.Config.Set("extensions.newExtension", "foobar");

        GitRepository.SetUserExtensions(["newExtension"]);
        Assert.ThrowsAny<GitException>(this.OpenRepository);

        GitRepository.SetUserExtensions(["newextension"]);
        using var repo = this.OpenRepository();
    }

    [Fact]
    public void CallerSuppliesStorageForItsExtension()
    {
        // The documented workflow: support the extension, open the repository, then hand it the storage that
        // implements the extension.
        this.Repository!.Config.Set("extensions.customstorage", "true");
        Assert.ThrowsAny<GitException>(this.OpenRepository);

        GitRepository.SetUserExtensions(["customstorage"]);

        using var repo = this.OpenRepository();

        var id = GitObjectID.Parse("1385f264afb75a56a5bec74243be9b367ba4ca08", GitObjectIDType.SHA1);
        var backend = (FakeBackend)BuildFakeBackend([new KeyValuePair<GitObjectID, ImmutableArray<byte>>(id, [])], false);
        var odb = new GitObjectDatabase(repo.ObjectIdType);
        odb.AddBackend(backend, 0);

        Assert.False(repo.ObjectDatabase.Exists(in id));

        repo.SetObjectDatabase(odb, repositoryOwns: true);

        Assert.True(repo.ObjectDatabase.Exists(in id));
    }

    #endregion
}
