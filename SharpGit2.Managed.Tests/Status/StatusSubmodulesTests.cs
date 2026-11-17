using SharpGit2.Managed.Diff;
using SharpGit2.Managed.Status;
using SharpGit2.Managed.Tests.Submodule;

namespace SharpGit2.Managed.Tests.Status;

/// <summary>
/// The status of a superproject with submodules.
/// </summary>
public class StatusSubmodulesTests : SubmoduleTestBase
{
    private static readonly (string Path, GitStatusFlags Status)[] ExpectedFiles =
    [
        (".gitmodules", GitStatusFlags.WorkTreeModified),
        ("added", GitStatusFlags.IndexNew),
        ("deleted", GitStatusFlags.IndexDeleted),
        ("ignored", GitStatusFlags.Ignored),
        ("modified", GitStatusFlags.WorkTreeModified),
        ("untracked", GitStatusFlags.WorkTreeNew)
    ];

    private static readonly (string Path, GitStatusFlags Status)[] ExpectedFilesWithSubmodule =
    [
        (".gitmodules", GitStatusFlags.WorkTreeModified),
        ("added", GitStatusFlags.IndexNew),
        ("deleted", GitStatusFlags.IndexDeleted),
        ("ignored", GitStatusFlags.Ignored),
        ("modified", GitStatusFlags.WorkTreeModified),
        ("testrepo", GitStatusFlags.WorkTreeModified),
        ("untracked", GitStatusFlags.WorkTreeNew)
    ];

    // Checks each status entry as it's reported
    private static void AssertStatuses(GitRepository repo, GitStatusOptions? options, (string Path, GitStatusFlags Status)[] expected)
    {
        Assert.Equal(expected, repo.GetStatus(options).Select(static e => (e.Path, e.Status)).ToArray());
    }

    [Fact]
    public void Api()
    {
        this.SetupFixtureSubmodules();

        Assert.False(this.Repo.Submodules.TryLookup("nonexistent", out _));
        Assert.Throws<GitSubmoduleNotFoundException>(() => this.Repo.Submodules.Lookup("nonexistent"));

        Assert.Throws<GitSubmoduleNotFoundException>(() => this.Repo.Submodules.Lookup("modified"));

        var sm = this.Repo.Submodules.Lookup("testrepo");
        Assert.Equal("testrepo", sm.Name);
        Assert.Equal("testrepo", sm.Path);
    }

    [Fact]
    public void Zero()
    {
        this.SetupFixtureSubmodules();

        Assert.True(Directory.Exists(this.R("submodules/.git")));
        Assert.True(Directory.Exists(this.R("submodules/testrepo/.git")));
        Assert.True(File.Exists(this.R("submodules/.gitmodules")));

        Assert.Equal(6, this.Repo.GetStatus().Count);
    }

    [Fact]
    public void One()
    {
        this.SetupFixtureSubmodules();

        Assert.True(Directory.Exists(this.R("submodules/.git")));
        Assert.True(Directory.Exists(this.R("submodules/testrepo/.git")));
        Assert.True(File.Exists(this.R("submodules/.gitmodules")));

        AssertStatuses(this.Repo, null, ExpectedFiles);
    }

    [Fact]
    public void SingleFile()
    {
        this.SetupFixtureSubmodules();

        Assert.Equal(GitStatusFlags.Current, this.Repo.GetFileStatus("testrepo"));
    }

    [Fact]
    public void MovedHead()
    {
        this.SetupFixtureSubmodules();

        var sm = this.Repo.Submodules.Lookup("testrepo");
        using var smrepo = sm.Open();

        // move submodule HEAD to c47800c7266a2be04c571c04d5a6614691ea99bd
        smrepo.SetHeadDetached(GitObjectID.Parse("c47800c7266a2be04c571c04d5a6614691ea99bd", GitObjectIDType.SHA1));

        // A normal status should now include the submodule
        AssertStatuses(this.Repo, new GitStatusOptions { Flags = GitStatusOptionFlags.Defaults }, ExpectedFilesWithSubmodule);

        // try again with ExcludeSubmodules which should skip it
        AssertStatuses(
            this.Repo,
            new GitStatusOptions { Flags = GitStatusOptionFlags.Defaults | GitStatusOptionFlags.ExcludeSubmodules },
            ExpectedFiles);
    }

    [Fact]
    public void DirtyWorkdirOnly()
    {
        this.SetupFixtureSubmodules();

        this.MakeFile("submodules/testrepo/README", "heyheyhey");
        this.MakeFile("submodules/testrepo/all_new.txt", "never seen before");

        // A normal status should now include the submodule
        AssertStatuses(this.Repo, new GitStatusOptions { Flags = GitStatusOptionFlags.Defaults }, ExpectedFilesWithSubmodule);

        // try again with ExcludeSubmodules which should skip it
        AssertStatuses(
            this.Repo,
            new GitStatusOptions { Flags = GitStatusOptionFlags.Defaults | GitStatusOptionFlags.ExcludeSubmodules },
            ExpectedFiles);
    }

    [Fact]
    public async Task Uninitialized()
    {
        this.InitSandbox("submod2");

        using var clonedRepo = await GitRepository.CloneAsync(this.R("submod2"), this.R("submod2-clone"));

        Assert.Empty(clonedRepo.GetStatus(new GitStatusOptions()));
    }

    [Fact]
    public void ContainedUntrackedRepo()
    {
        (string, GitStatusFlags)[] expectedNotIgnored =
        [
            (".gitmodules", GitStatusFlags.WorkTreeModified),
            ("added", GitStatusFlags.IndexNew),
            ("deleted", GitStatusFlags.IndexDeleted),
            ("modified", GitStatusFlags.WorkTreeModified),
            ("untracked", GitStatusFlags.WorkTreeNew)
        ];
        (string, GitStatusFlags)[] expectedWithUntracked =
        [
            (".gitmodules", GitStatusFlags.WorkTreeModified),
            ("added", GitStatusFlags.IndexNew),
            ("deleted", GitStatusFlags.IndexDeleted),
            ("dir/file.md", GitStatusFlags.WorkTreeNew),
            ("modified", GitStatusFlags.WorkTreeModified),
            ("untracked", GitStatusFlags.WorkTreeNew)
        ];
        (string, GitStatusFlags)[] expectedWithUntrackedDir =
        [
            (".gitmodules", GitStatusFlags.WorkTreeModified),
            ("added", GitStatusFlags.IndexNew),
            ("deleted", GitStatusFlags.IndexDeleted),
            ("dir/", GitStatusFlags.WorkTreeNew),
            ("modified", GitStatusFlags.WorkTreeModified),
            ("untracked", GitStatusFlags.WorkTreeNew)
        ];

        this.SetupFixtureSubmodules();

        var untracked = new GitStatusOptions { Flags = GitStatusOptionFlags.IncludeUntracked };
        var recurse = new GitStatusOptions
        {
            Flags = GitStatusOptionFlags.IncludeUntracked | GitStatusOptionFlags.RecurseUntrackedDirectories
        };

        // skip empty directory
        Directory.CreateDirectory(this.R("submodules/dir"));
        AssertStatuses(this.Repo, untracked, expectedNotIgnored);

        // still skipping because empty == ignored
        AssertStatuses(this.Repo, recurse, expectedNotIgnored);

        // find non-ignored contents of directory
        this.MakeFile("submodules/dir/file.md", "hello");
        AssertStatuses(this.Repo, recurse, expectedWithUntracked);

        // but skip if all content is ignored
        this.AppendFile("submodules/.git/info/exclude", "\n*.md\n\n");
        AssertStatuses(this.Repo, recurse, expectedNotIgnored);

        // Same result when it contains a gitlink
        this.MakeFile("submodules/dir/.git", "gitlink: ../.git");
        AssertStatuses(this.Repo, recurse, expectedNotIgnored);

        // With tracked files, it shows up as a directory, and the files in it are excluded
        this.MakeFile("submodules/dir/another_file", "hello");
        AssertStatuses(this.Repo, recurse, expectedWithUntrackedDir);

        // The same applies to a repository with a .git directory
        File.Delete(this.R("submodules/dir/.git"));
        GitRepository.InitRepository(this.R("submodules/dir"), false).Dispose();
        AssertStatuses(this.Repo, recurse, expectedWithUntrackedDir);

        // Same result without recursing into subdirectories
        AssertStatuses(this.Repo, untracked, expectedWithUntrackedDir);

        // Removing the untracked file makes it ignored again
        File.Delete(this.R("submodules/dir/another_file"));
        AssertStatuses(this.Repo, untracked, expectedNotIgnored);
    }

    [Fact]
    public void BrokenStuffThatGitAllows()
    {
        (string, GitStatusFlags)[] expectedWithBroken =
        [
            (".gitmodules", GitStatusFlags.WorkTreeModified),
            ("added", GitStatusFlags.IndexNew),
            ("broken/tracked", GitStatusFlags.IndexNew),
            ("deleted", GitStatusFlags.IndexDeleted),
            ("ignored", GitStatusFlags.Ignored),
            ("modified", GitStatusFlags.WorkTreeModified),
            ("untracked", GitStatusFlags.WorkTreeNew)
        ];

        this.SetupFixtureSubmodules();

        var options = new GitStatusOptions
        {
            Flags = GitStatusOptionFlags.IncludeUntracked | GitStatusOptionFlags.RecurseUntrackedDirectories
                    | GitStatusOptionFlags.IncludeIgnored
        };

        // Make a directory and add a tracked item to the index
        Directory.CreateDirectory(this.R("submodules/broken"));
        this.MakeFile("submodules/broken/tracked", "tracked content");
        this.Repo.Index.AddByPath("broken/tracked");
        this.Repo.Index.Write();

        AssertStatuses(this.Repo, options, expectedWithBroken);

        // Directory with tracked items that looks a little like a repository
        Directory.CreateDirectory(this.R("submodules/broken/.git/info"));
        this.MakeFile("submodules/broken/.git/info/exclude", "# bogus");

        AssertStatuses(this.Repo, options, expectedWithBroken);

        // Directory with tracked items that is a repository
        Directory.Delete(this.R("submodules/broken/.git"), true);
        GitRepository.InitRepository(this.R("submodules/broken"), false).Dispose();

        AssertStatuses(this.Repo, options, expectedWithBroken);

        // A tracked directory that is claimed to be a submodule, but is not one
        Directory.Delete(this.R("submodules/broken/.git"), true);
        this.AppendFile(
            "submodules/.gitmodules",
            "\n[submodule \"broken\"]\n" +
            "\tpath = broken\n" +
            "\turl = https://github.com/not/used\n\n");

        AssertStatuses(this.Repo, options, expectedWithBroken);
    }

    [Fact]
    public void EntryButDirTracked()
    {
        using var repo = GitRepository.InitRepository(this.R("mixed-submodule"), false);
        this.MakeFile("mixed-submodule/.gitmodules", "[submodule \"sub\"]\n path = sub\n url = ../foo\n");
        Directory.CreateDirectory(this.R("mixed-submodule/sub"));
        this.MakeFile("mixed-submodule/sub/file", "");

        // Commit sub/file as a file, with an entry for sub in .gitmodules
        var index = repo.Index;
        index.AddByPath(".gitmodules");
        index.AddByPath("sub/file");
        index.Write();

        var treeId = index.WriteTree();
        var tree = repo.Objects.LookupTree(in treeId);
        var signature = new GitSignature("Sloppy Submoduler", "sloppy@example.com", DateTimeOffset.Now);
        var commitId = repo.CreateCommitInternal(null, signature, signature, "message", null, in treeId, [], true);
        repo.References.Create("refs/heads/master", in commitId, true, "commit: foo");

        Assert.Equal(0, GitDiff.TreeToIndex(repo, tree, index).Count);
        Assert.Equal(0, GitDiff.IndexToWorkDir(repo, index).Count);
        Assert.Empty(repo.GetStatus(new GitStatusOptions()));
    }

    [Fact]
    public void MixedCase()
    {
        var options = new GitStatusOptions
        {
            Flags = GitStatusOptionFlags.IncludeUntracked | GitStatusOptionFlags.IncludeIgnored
                    | GitStatusOptionFlags.IncludeUnmodified | GitStatusOptionFlags.RecurseUntrackedDirectories
                    | GitStatusOptionFlags.RecurseIgnoredDirectories | GitStatusOptionFlags.RenamesHeadToIndex
                    | GitStatusOptionFlags.RenamesIndexToWorkDir | GitStatusOptionFlags.RenamesFromRewrites
                    | GitStatusOptionFlags.IncludeUnreadable | GitStatusOptionFlags.IncludeUnreadableAsUntracked
        };

        this.SetupFixtureSubmod3();

        foreach (var entry in this.Repo.GetStatus(options))
        {
            if (entry.HeadToIndex is { } headToIndex && headToIndex.OldFile.Path == ".gitmodules")
            {
                continue;
            }

            Assert.Equal(GitStatusFlags.Current, entry.Status);
        }
    }
}
