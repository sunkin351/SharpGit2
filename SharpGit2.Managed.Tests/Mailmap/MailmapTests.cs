using System.Text;

using SharpGit2.Managed.Blame;

namespace SharpGit2.Managed.Tests.Mailmap;

internal sealed record MailmapEntry(string? RealName, string? RealEmail, string? ReplaceName, string ReplaceEmail);

/// <summary>
/// Tests of mailmap parsing and lookups.
/// </summary>
public sealed class MailmapBasicTests
{
    private const string TestMailmap =
        "Foo bar <foo@bar.com> <foo@baz.com>  \n" +
        "Blatantly invalid line\n" +
        "Foo bar <foo@bar.com> <foo@bal.com>\n" +
        "<email@foo.com> <otheremail@foo.com>\n" +
        "<email@foo.com> Other Name <yetanotheremail@foo.com>\n";

    private static readonly MailmapEntry[] Expected =
    [
        new("Foo bar", "foo@bar.com", null, "foo@baz.com"),
        new("Foo bar", "foo@bar.com", null, "foo@bal.com"),
        new(null, "email@foo.com", null, "otheremail@foo.com"),
        new(null, "email@foo.com", "Other Name", "yetanotheremail@foo.com"),
    ];

    private readonly GitMailmap mailmap = GitMailmap.FromBuffer(TestMailmap);

    [Fact]
    public void Entry()
    {
        // Check that the expected number of entries was parsed
        Assert.Equal(Expected.Length, this.mailmap.Entries.Count);

        foreach (var expected in Expected)
        {
            // Look up each entry and make sure they match
            var entry = this.mailmap.Lookup(expected.ReplaceName, expected.ReplaceEmail);

            Assert.NotNull(entry);
            Assert.Equal(expected, new MailmapEntry(entry.RealName, entry.RealEmail, entry.ReplaceName, entry.ReplaceEmail));
        }
    }

    [Fact]
    public void LookupNotFound()
    {
        Assert.Null(this.mailmap.Lookup("Whoever", "doesnotexist@fo.com"));
    }

    [Fact]
    public void Lookup()
    {
        var entry = this.mailmap.Lookup("Typoed the name once", "foo@baz.com");

        Assert.NotNull(entry);
        Assert.Equal("Foo bar", entry.RealName);
    }

    [Fact]
    public void EmptyEmailQuery()
    {
        Assert.Equal(("Author name", "email@foo.com"), this.mailmap.Resolve("Author name", "otheremail@foo.com"));
    }

    [Fact]
    public void NameMatching()
    {
        Assert.Equal(("Other Name", "email@foo.com"), this.mailmap.Resolve("Other Name", "yetanotheremail@foo.com"));

        Assert.Equal(
            ("Other Name That Doesn't Match", "yetanotheremail@foo.com"),
            this.mailmap.Resolve("Other Name That Doesn't Match", "yetanotheremail@foo.com"));
    }

    // Later entries replace earlier ones for the same name and email, and empty strings are no value
    [Fact]
    public void AddEntryReplacesDuplicates()
    {
        var map = new GitMailmap();

        map.AddEntry("First", "first@x.xx", "Commit", "commit@x.xx");
        map.AddEntry("Second", "", "Commit", "commit@x.xx");

        var entry = Assert.Single(map.Entries);
        Assert.Equal("Second", entry.RealName);
        Assert.Null(entry.RealEmail);
        Assert.Equal(("Second", "commit@x.xx"), map.Resolve("Commit", "commit@x.xx"));

        Assert.Throws<ArgumentException>(() => map.AddEntry("Name", null, null, ""));
    }

    // A line with an empty email to replace is skipped, and a NUL is rejected
    [Fact]
    public void InvalidLinesAndNul()
    {
        var map = GitMailmap.FromBuffer("Empty <>\nReal <real@x.xx> <commit@x.xx>\n");

        Assert.Equal(("Real", "real@x.xx"), map.Resolve("any", "commit@x.xx"));
        Assert.Single(map.Entries);

        Assert.Throws<ArgumentException>(() => GitMailmap.FromBuffer("Real <real@x.xx> <commit\0@x.xx>\n"));
    }

    // Resolving a signature through the mailmap keeps the time, and so do the commit variants that use it
    [Fact]
    public void ResolveSignatureKeepsTheTime()
    {
        var when = new DateTimeOffset(2011, 12, 14, 8, 29, 3, TimeSpan.FromHours(1));

        var resolved = this.mailmap.ResolveSignature(new GitSignature("Typo", "foo@baz.com", when));
        Assert.Equal("Foo bar", resolved.Name);
        Assert.Equal("foo@bar.com", resolved.Email);
        Assert.Equal(when, resolved.When);

        var unmapped = new GitSignature("Someone", "some@one.xx", when);
        Assert.Equal(unmapped, this.mailmap.ResolveSignature(unmapped));
    }
}

/// <summary>
/// Tests of the mailmap parser, with the expected results in <see cref="Resolved"/>. The bare repository is the
/// ".git" folder, opened as bare.
/// </summary>
public sealed class MailmapParsingTests : SharpGit2RepositoryTestBase
{
    private static readonly MailmapEntry[] Resolved =
    [
        new("Brad", "cto@company.xx", "Brad", "cto@coompany.xx"),
        new("Brad L", "cto@company.xx", "Brad L", "cto@coompany.xx"),
        new("Some Dude", "some@dude.xx", "nick1", "bugs@company.xx"),
        new("Other Author", "other@author.xx", "nick2", "bugs@company.xx"),
        new("nick3", "bugs@company.xx", "nick3", "bugs@company.xx"),
        new("Other Author", "other@author.xx", "Some Garbage", "nick2@company.xx"),
        new("Phil Hill", "phil@company.xx", "unknown", "phil@company.xx"),
        new("Joseph", "joseph@company.xx", "Joseph", "bugs@company.xx"),
        new("Santa Claus", "santa.claus@northpole.xx", "Clause", "me@company.xx"),
        new("Charles", "charles@charles.xx", "Charles", "charles@charles.xx"),
    ];

    private const string StringMailmap =
        "# Simple Comment line\n" +
        "<cto@company.xx>                       <cto@coompany.xx>\n" +
        "Some Dude <some@dude.xx>         nick1 <bugs@company.xx>\n" +
        "Other Author <other@author.xx>   nick2 <bugs@company.xx>\n" +
        "Other Author <other@author.xx>         <nick2@company.xx>\n" +
        "Phil Hill <phil@company.xx>  # Comment at end of line\n" +
        "<joseph@company.xx>             Joseph <bugs@company.xx>\n" +
        "Santa Claus <santa.claus@northpole.xx> <me@company.xx>\n" +
        "Untracked <untracked@company.xx>";

    private static readonly MailmapEntry[] Entries =
    [
        new(null, "cto@company.xx", null, "cto@coompany.xx"),
        new("Some Dude", "some@dude.xx", "nick1", "bugs@company.xx"),
        new("Other Author", "other@author.xx", "nick2", "bugs@company.xx"),
        new("Other Author", "other@author.xx", null, "nick2@company.xx"),
        new("Phil Hill", null, null, "phil@company.xx"),
        new(null, "joseph@company.xx", "Joseph", "bugs@company.xx"),
        new("Santa Claus", "santa.claus@northpole.xx", null, "me@company.xx"),
        // The bare repository doesn't have this entry
        new("Untracked", null, null, "untracked@company.xx"),
    ];

    private static readonly MailmapEntry[] ResolvedUntracked = [new("Untracked", "untracked@company.xx", "xx", "untracked@company.xx")];

    private static void CheckMailmapEntries(GitMailmap mailmap, ReadOnlySpan<MailmapEntry> entries)
    {
        // Check the correct # of entries were parsed
        Assert.Equal(entries.Length, mailmap.Entries.Count);

        // Make sure looking up each entry succeeds
        foreach (var expected in entries)
        {
            var parsed = mailmap.Lookup(expected.ReplaceName, expected.ReplaceEmail);

            Assert.NotNull(parsed);
            Assert.Equal(expected, new MailmapEntry(parsed.RealName, parsed.RealEmail, parsed.ReplaceName, parsed.ReplaceEmail));
        }
    }

    private static void CheckMailmapResolve(GitMailmap mailmap, IEnumerable<MailmapEntry> resolved)
    {
        // Check that the resolver behaves correctly
        foreach (var expected in resolved)
        {
            Assert.Equal((expected.RealName, expected.RealEmail), mailmap.Resolve(expected.ReplaceName!, expected.ReplaceEmail));
        }
    }

    private GitRepository OpenBare()
    {
        this.InitSandbox(nameof(MailmapParsingTests), null, "mailmap");
        string gitDir = this.Repository.RepositoryPath;
        this.Repository.Dispose();

        this.Repository = GitRepository.Open(gitDir, GitRepositoryOpenFlags.Bare);
        Assert.True(this.Repository.IsBare);

        return this.Repository;
    }

    [Fact]
    public void String()
    {
        var mailmap = GitMailmap.FromBuffer(StringMailmap);

        // All of the entries should have been parsed
        CheckMailmapEntries(mailmap, Entries);

        // Check that resolving the entries works
        CheckMailmapResolve(mailmap, Resolved);
        CheckMailmapResolve(mailmap, ResolvedUntracked);
    }

    [Fact]
    public void WindowsString()
    {
        // Parse with windows-style line endings
        var mailmap = GitMailmap.FromBuffer(Encoding.UTF8.GetBytes(StringMailmap.Replace("\n", "\r\n")));

        CheckMailmapEntries(mailmap, Entries);
        CheckMailmapResolve(mailmap, Resolved);
        CheckMailmapResolve(mailmap, ResolvedUntracked);
    }

    [Fact]
    public void FromRepo()
    {
        this.InitSandbox(nameof(MailmapParsingTests), null, "mailmap");
        Assert.False(this.Repository.IsBare);

        var mailmap = this.Repository.GetMailmap();

        CheckMailmapEntries(mailmap, Entries);
        CheckMailmapResolve(mailmap, Resolved);
        CheckMailmapResolve(mailmap, ResolvedUntracked);
    }

    private static readonly MailmapEntry[] ResolvedBare = [new("xx", "untracked@company.xx", "xx", "untracked@company.xx")];

    [Fact]
    public void FromBare()
    {
        var mailmap = this.OpenBare().GetMailmap();

        // All of the entries should have been parsed, except the untracked one
        CheckMailmapEntries(mailmap, Entries.AsSpan(0, Entries.Length - 1));

        CheckMailmapResolve(mailmap, Resolved);
        CheckMailmapResolve(mailmap, ResolvedBare);
    }

    private static readonly MailmapEntry[] ResolvedWithFileOverride =
    [
        .. Resolved.Where(e => e.ReplaceEmail != "phil@company.xx"),

        // This name is overridden by the file override
        new("File Override", "phil@company.xx", "unknown", "phil@company.xx"),
        new("Other Name", "fileoverridename@company.xx", "override", "fileoverridename@company.xx"),
    ];

    [Fact]
    public void FileConfig()
    {
        this.InitSandbox(nameof(MailmapParsingTests), null, "mailmap");
        this.Repository.Config.Set("mailmap.file", Fixture("mailmap/file_override"));

        var mailmap = this.Repository.GetMailmap();

        // Check we don't have duplicate entries
        Assert.Equal(9, mailmap.Entries.Count);

        CheckMailmapResolve(mailmap, ResolvedWithFileOverride);
    }

    private static readonly MailmapEntry[] ResolvedWithBlobOverride =
    [
        .. Resolved.Where(e => e.ReplaceEmail != "phil@company.xx"),

        // This name is overridden by the blob override
        new("Blob Override", "phil@company.xx", "unknown", "phil@company.xx"),
        new("Other Name", "bloboverridename@company.xx", "override", "bloboverridename@company.xx"),
    ];

    [Fact]
    public void BlobConfig()
    {
        this.InitSandbox(nameof(MailmapParsingTests), null, "mailmap");
        this.Repository.Config.Set("mailmap.blob", "HEAD:blob_override");

        var mailmap = this.Repository.GetMailmap();

        // Check we don't have duplicate entries
        Assert.Equal(9, mailmap.Entries.Count);

        CheckMailmapResolve(mailmap, ResolvedWithBlobOverride);
    }

    private static readonly MailmapEntry[] BareResolvedWithBlobOverride =
    [
        // Since mailmap.blob is set, HEAD:.mailmap isn't loaded
        new("Brad", "cto@coompany.xx", "Brad", "cto@coompany.xx"),
        new("Brad L", "cto@coompany.xx", "Brad L", "cto@coompany.xx"),
        new("nick1", "bugs@company.xx", "nick1", "bugs@company.xx"),
        new("nick2", "bugs@company.xx", "nick2", "bugs@company.xx"),
        new("nick3", "bugs@company.xx", "nick3", "bugs@company.xx"),
        new("Some Garbage", "nick2@company.xx", "Some Garbage", "nick2@company.xx"),
        new("Joseph", "bugs@company.xx", "Joseph", "bugs@company.xx"),
        new("Clause", "me@company.xx", "Clause", "me@company.xx"),
        new("Charles", "charles@charles.xx", "Charles", "charles@charles.xx"),

        // This name is overridden by the blob override
        new("Blob Override", "phil@company.xx", "unknown", "phil@company.xx"),
        new("Other Name", "bloboverridename@company.xx", "override", "bloboverridename@company.xx"),
    ];

    [Fact]
    public void BareBlobConfig()
    {
        var repo = this.OpenBare();
        repo.Config.Set("mailmap.blob", "HEAD:blob_override");

        var mailmap = repo.GetMailmap();

        // Only the 2 entries should be present
        Assert.Equal(2, mailmap.Entries.Count);

        CheckMailmapResolve(mailmap, BareResolvedWithBlobOverride);
    }

    // The commit signatures through a mailmap, as blame uses them
    [Fact]
    public void CommitSignaturesWithMailmap()
    {
        this.InitSandbox(nameof(MailmapParsingTests), null, "mailmap");
        var mailmap = this.Repository.GetMailmap();

        var commit = (GitCommit)this.Repository.RevParseSingle("HEAD")!;

        Assert.Equal(mailmap.ResolveSignature(commit.Author), commit.GetAuthor(mailmap));
        Assert.Equal(mailmap.ResolveSignature(commit.Committer), commit.GetCommitter(mailmap));
        Assert.Equal(commit.Author, commit.GetAuthor(null));
    }
}

/// <summary>
/// Tests of blame's use of the mailmap (<see cref="Managed.Blame.GitBlameFlags.UseMailmap"/>).
/// </summary>
public sealed class MailmapBlameTests : SharpGit2RepositoryTestBase
{
    private static readonly MailmapEntry[] Resolved =
    [
        new("Brad", "cto@company.xx", "Brad", "cto@coompany.xx"),
        new("Brad L", "cto@company.xx", "Brad L", "cto@coompany.xx"),
        new("Some Dude", "some@dude.xx", "nick1", "bugs@company.xx"),
        new("Other Author", "other@author.xx", "nick2", "bugs@company.xx"),
        new("nick3", "bugs@company.xx", "nick3", "bugs@company.xx"),
        new("Other Author", "other@author.xx", "Some Garbage", "nick2@company.xx"),
        new("Phil Hill", "phil@company.xx", "unknown", "phil@company.xx"),
        new("Joseph", "joseph@company.xx", "Joseph", "bugs@company.xx"),
        new("Santa Claus", "santa.claus@northpole.xx", "Clause", "me@company.xx"),
        new("Charles", "charles@charles.xx", "Charles", "charles@charles.xx"),
    ];

    [Fact]
    public void Hunks()
    {
        this.InitSandbox(nameof(MailmapBlameTests), null, "mailmap");
        var blame = this.Repository.BlameFile("file.txt", new GitBlameOptions { Flags = GitBlameFlags.UseMailmap });

        for (int idx = 0; idx < Resolved.Length; ++idx)
        {
            var hunk = blame.GetHunkByLine(idx + 1)!;

            Assert.NotNull(hunk.FinalSignature);
            Assert.NotNull(hunk.OrigSignature);
            Assert.Equal(Resolved[idx].RealName, hunk.FinalSignature.Value.Name);
            Assert.Equal(Resolved[idx].RealEmail, hunk.FinalSignature.Value.Email);
        }
    }

    [Fact]
    public void HunksNoMailmap()
    {
        this.InitSandbox(nameof(MailmapBlameTests), null, "mailmap");
        var blame = this.Repository.BlameFile("file.txt");

        for (int idx = 0; idx < Resolved.Length; ++idx)
        {
            var hunk = blame.GetHunkByLine(idx + 1)!;

            Assert.NotNull(hunk.FinalSignature);
            Assert.NotNull(hunk.OrigSignature);
            Assert.Equal(Resolved[idx].ReplaceName, hunk.FinalSignature.Value.Name);
            Assert.Equal(Resolved[idx].ReplaceEmail, hunk.FinalSignature.Value.Email);
        }
    }
}
