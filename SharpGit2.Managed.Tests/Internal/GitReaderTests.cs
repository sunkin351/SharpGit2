using System.Text;

using SharpGit2.Managed.Index;
using SharpGit2.Managed.Internal;
using SharpGit2.Managed.ObjectDB;

namespace SharpGit2.Managed.Tests.Internal;

/// <summary>
/// Tests of <see cref="GitReader"/>, which apply also uses.
/// </summary>
public class GitReaderTests : SharpGit2RepositoryTestBase
{
    private GitRepository Repo => this.Repository!;

    public GitReaderTests()
    {
        this.InitSandbox(nameof(GitReaderTests), null, "merge-recursive");
    }

    private GitObjectID BlobId(string text) => GitObjectDatabase.Hash(Encoding.UTF8.GetBytes(text), GitObjectType.Blob, this.Repo.ObjectIdType);

    private string WorkdirFile(string path) => Path.Combine(this.SandboxPath, path);

    [Fact]
    public void TreeReader()
    {
        var tree = this.Repo.GetHeadTree();
        var entry = tree.GetEntryByPath("asparagus.txt");
        var reader = GitReader.ForTree(tree);

        Assert.Equal(GitReaderResult.Found, reader.Read("asparagus.txt", out var contents, out var id, out var mode));
        Assert.Equal(entry.ObjectId, id);
        Assert.Equal(GitFileMode.Blob, mode);
        Assert.Equal(this.Repo.Objects.LookupBlob(id).GetRawContent().ToArray(), contents.ToArray());

        Assert.Equal(GitReaderResult.NotFound, reader.Read("nope.txt", out _, out _, out _));

        // Through something that isn't a tree: also not found
        Assert.Equal(GitReaderResult.NotFound, reader.Read("asparagus.txt/nope", out _, out _, out _));
    }

    [Fact]
    public void IndexReader()
    {
        var reader = GitReader.ForIndex(this.Repo, null);

        Assert.True(this.Repo.Index.TryGetByPath("beef.txt", 0, out var entry));
        Assert.Equal(GitReaderResult.Found, reader.Read("beef.txt", out var contents, out var id, out var mode));
        Assert.Equal(entry.Id, id);
        Assert.Equal((GitFileMode)entry.Mode, mode);
        Assert.Equal(this.Repo.Objects.LookupBlob(id).GetRawContent().ToArray(), contents.ToArray());

        Assert.Equal(GitReaderResult.NotFound, reader.Read("nope.txt", out _, out _, out _));
    }

    [Fact]
    public void IndexReaderOfAnotherIndex()
    {
        var index = new GitIndex(this.Repo.ObjectIdType);
        var blobId = this.Repo.CreateBlob("new contents\n"u8);

        index.Add(new GitIndexEntry { Path = "new.txt", Mode = (uint)GitFileMode.BlobExecutable, Id = blobId });

        var reader = GitReader.ForIndex(this.Repo, index);

        Assert.Equal(GitReaderResult.Found, reader.Read("new.txt", out var contents, out var id, out var mode));
        Assert.Equal(blobId, id);
        Assert.Equal(GitFileMode.BlobExecutable, mode);
        Assert.Equal("new contents\n"u8.ToArray(), contents.ToArray());

        // The repository's index isn't used
        Assert.Equal(GitReaderResult.NotFound, reader.Read("beef.txt", out _, out _, out _));
    }

    [Fact]
    public void WorkdirReader()
    {
        var reader = GitReader.ForWorkdir(this.Repo, validateIndex: false);
        var validating = GitReader.ForWorkdir(this.Repo, validateIndex: true);
        string text = File.ReadAllText(this.WorkdirFile("veal.txt"));

        Assert.Equal(GitReaderResult.Found, reader.Read("veal.txt", out var contents, out var id, out var mode));
        Assert.Equal(text, Encoding.UTF8.GetString(contents.Span));
        Assert.Equal(this.BlobId(text), id);
        Assert.Equal(GitFileMode.Blob, mode);

        // Unchanged from the index
        Assert.Equal(GitReaderResult.Found, validating.Read("veal.txt", out _, out var validatedId, out _));
        Assert.Equal(id, validatedId);

        Assert.Equal(GitReaderResult.NotFound, reader.Read("nope.txt", out _, out _, out _));
        Assert.Equal(GitReaderResult.NotFound, validating.Read("nope.txt", out _, out _, out _));
    }

    [Fact]
    public void WorkdirReaderMismatch()
    {
        File.WriteAllText(this.WorkdirFile("veal.txt"), "changed\n");
        File.WriteAllText(this.WorkdirFile("untracked.txt"), "untracked\n");

        var reader = GitReader.ForWorkdir(this.Repo, validateIndex: false);
        var validating = GitReader.ForWorkdir(this.Repo, validateIndex: true);

        Assert.Equal(GitReaderResult.Found, reader.Read("veal.txt", out var contents, out var id, out _));
        Assert.Equal("changed\n"u8.ToArray(), contents.ToArray());
        Assert.Equal(this.BlobId("changed\n"), id);

        Assert.Equal(GitReaderResult.Mismatch, validating.Read("veal.txt", out _, out _, out _));

        // Not in the index at all
        Assert.Equal(GitReaderResult.Found, reader.Read("untracked.txt", out _, out _, out _));
        Assert.Equal(GitReaderResult.Mismatch, validating.Read("untracked.txt", out _, out _, out _));
    }

    [FactOnUnix]
    public void WorkdirReaderModeMismatch()
    {
        File.SetUnixFileMode(this.WorkdirFile("veal.txt"), File.GetUnixFileMode(this.WorkdirFile("veal.txt")) | UnixFileMode.UserExecute);

        var reader = GitReader.ForWorkdir(this.Repo, validateIndex: false);
        var validating = GitReader.ForWorkdir(this.Repo, validateIndex: true);

        Assert.Equal(GitReaderResult.Found, reader.Read("veal.txt", out _, out _, out var mode));
        Assert.Equal(GitFileMode.BlobExecutable, mode);
        Assert.Equal(GitReaderResult.Mismatch, validating.Read("veal.txt", out _, out _, out _));
    }

    [Fact]
    public void WorkdirReaderAppliesFilters()
    {
        this.Repo.Config.Set("core.autocrlf", true);
        File.WriteAllText(this.WorkdirFile("crlf.txt"), "one\r\ntwo\r\n");

        var reader = GitReader.ForWorkdir(this.Repo, validateIndex: false);

        Assert.Equal(GitReaderResult.Found, reader.Read("crlf.txt", out var contents, out var id, out _));
        Assert.Equal("one\ntwo\n"u8.ToArray(), contents.ToArray());
        Assert.Equal(this.BlobId("one\ntwo\n"), id);
    }

    [FactOnUnix]
    public void WorkdirReaderReadsSymlinkText()
    {
        // The link's own text is what the reader returns, not the file the link points to
        File.CreateSymbolicLink(this.WorkdirFile("link"), "veal.txt");

        var reader = GitReader.ForWorkdir(this.Repo, validateIndex: false);

        Assert.Equal(GitReaderResult.Found, reader.Read("link", out var contents, out var id, out var mode));
        Assert.Equal(GitFileMode.Link, mode);
        Assert.Equal("veal.txt"u8.ToArray(), contents.ToArray());
        Assert.Equal(this.BlobId("veal.txt"), id);
    }

    [Fact]
    public void WorkdirReaderDirectory()
    {
        Directory.CreateDirectory(this.WorkdirFile("dir"));

        var reader = GitReader.ForWorkdir(this.Repo, validateIndex: false);

        Assert.Throws<GitOSException>(() => reader.Read("dir", out _, out _, out _));
    }
}
