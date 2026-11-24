using SharpGit2.Managed.Checkout;
using SharpGit2.Managed.Config;
using SharpGit2.Managed.Index;

namespace SharpGit2.Managed.Tests.Checkout;

/// <summary>
/// Tests checkout with conflicts.
/// </summary>
public class CheckoutConflictTests : CheckoutTestBase
{

    private const string ConflictingAncestorOid = "d427e0b2e138501a3d15cc376077a3631e15bd46";
    private const string ConflictingOursOid = "4e886e602529caa9ab11d71f86634bd1b6e0de10";
    private const string ConflictingTheirsOid = "2bd0a343aeef7a2cf0d158478966a6e587ff3863";

    private const string AutomergeableAncestorOid = "6212c31dab5e482247d7977e4f0dd3601decf13b";
    private const string AutomergeableOursOid = "ee3fa1b8c00aff7fe02065fdb50864bb0d932ccf";
    private const string AutomergeableTheirsOid = "058541fc37114bfc1dddf6bd6bffc7fae5c2e6fe";

    private const string LinkAncestorOid = "1a010b1c0f081b2e8901d55307a15c29ff30af0e";
    private const string LinkOursOid = "72ea499e108df5ff0a4a913e7655bbeeb1fb69f2";
    private const string LinkTheirsOid = "8bfb012a6d809e499bd8d3e194a3929bc8995b93";

    private const string LinkOursTarget = "other-file";

    private const string ConflictingOursFile = "this file is changed in master and branch\n";
    private const string ConflictingTheirsFile = "this file is changed in branch and master\n";

    private const string ConflictingDiff3File =
        "<<<<<<< ours\n"
        + "this file is changed in master and branch\n"
        + "=======\n"
        + "this file is changed in branch and master\n"
        + ">>>>>>> theirs\n";

    private const string AutomergeableMergedFile =
        "this file is changed in master\n"
        + "this file is automergeable\n"
        + "this file is automergeable\n"
        + "this file is automergeable\n"
        + "this file is automergeable\n"
        + "this file is automergeable\n"
        + "this file is automergeable\n"
        + "this file is automergeable\n"
        + "this file is changed in branch\n";

    private const uint Blob = 0x81A4; // 0100644
    private const uint Exec = 0x81ED; // 0100755
    private const uint Link = 0xA000; // 0120000

    private readonly GitIndex index;

    public CheckoutConflictTests()
    {
        this.InitSandbox(nameof(CheckoutConflictTests), null, "merge-resolve");

        this.index = this.Repo.Index;

        this.MakeFile("merge-resolve/.gitattributes", "* text eol=lf\n");

        // The user's merge.conflictstyle must not interfere
        this.Repo.Config.Set("merge.conflictstyle", "merge");
    }

    private readonly record struct Entry(uint Mode, string Oid, int Stage, string Path);

    private readonly record struct NameEntry(string Ancestor, string Ours, string Theirs);

    // Creates an index with the given entries
    private void CreateIndex(ReadOnlySpan<Entry> entries)
    {
        for (int i = 0; i < entries.Length; i++)
        {
            var entry = entries[i];

            if (entry.Stage == 3 && (i == 0 || entries[i - 1].Path != entry.Path || entries[i - 1].Stage != 2))
            {
                // Errors from deleting the file are ignored
                try
                {
                    File.Delete(this.P("merge-resolve/" + entry.Path));
                }
                catch (DirectoryNotFoundException)
                {
                }
            }

            this.index.RemoveByPath(entry.Path);
        }

        foreach (var entry in entries)
        {
            var indexEntry = new GitIndexEntry
            {
                Mode = entry.Mode,
                Id = GitObjectID.Parse(entry.Oid),
                Path = entry.Path,
                Stage = entry.Stage
            };

            this.index.Add(in indexEntry);
        }
    }

    // Creates an index with the given name entries
    private void CreateIndexNames(ReadOnlySpan<NameEntry> entries)
    {
        foreach (var entry in entries)
        {
            this.index.AddName(
                entry.Ancestor.Length == 0 ? null : entry.Ancestor,
                entry.Ours.Length == 0 ? null : entry.Ours,
                entry.Theirs.Length == 0 ? null : entry.Theirs);
        }
    }

    // Creates an index with conflicting entries
    private void CreateConflictingIndex()
    {
        this.CreateIndex(
        [
            new(Blob, ConflictingAncestorOid, 1, "conflicting.txt"),
            new(Blob, ConflictingOursOid, 2, "conflicting.txt"),
            new(Blob, ConflictingTheirsOid, 3, "conflicting.txt")
        ]);

        this.index.Write();
    }

    private string WorkDirPath(string path) => Path.Combine(this.Repo.WorkingDirectory!, path);

    // Checks the contents of a working directory file
    private void EnsureWorkdirContents(string path, string contents)
    {
        Assert.Equal(contents, File.ReadAllText(this.WorkDirPath(path)));
    }

    // Checks the object id of a working directory file
    private void EnsureWorkdirOid(string path, string oid)
    {
        Assert.Equal(GitObjectID.Parse(oid), this.Repo.HashFile(path));
    }

    // Checks the mode of a working directory file, only the user bits
    private void EnsureWorkdirMode(string path, uint mode)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var actual = (uint)File.GetUnixFileMode(this.WorkDirPath(path));

        Assert.Equal(mode & 0x1C0, actual & 0x1C0);
    }

    // Checks the mode and object id of a working directory file
    private void EnsureWorkdir(string path, uint mode, string oid)
    {
        this.EnsureWorkdirMode(path, mode);
        this.EnsureWorkdirOid(path, oid);
    }

    // Checks that a working directory path is a link to the target
    private void EnsureWorkdirLink(string path, string target)
    {
        if (this.Repo.ConfigMapLookup(GitConfigMapItem.Symlinks) == 0)
        {
            this.EnsureWorkdirContents(path, target);
        }
        else
        {
            var info = new FileInfo(this.WorkDirPath(path));

            Assert.True(info.Attributes.HasFlag(FileAttributes.ReparsePoint));
            Assert.Equal(target, info.LinkTarget);
        }
    }

    private static readonly Entry[] DirectoryFileEntries =
    [
        new(Blob, ConflictingAncestorOid, 1, "df-1"),
        new(Blob, ConflictingOursOid, 2, "df-1"),
        new(Blob, ConflictingTheirsOid, 0, "df-1/file"),

        new(Blob, ConflictingAncestorOid, 1, "df-2"),
        new(Blob, ConflictingTheirsOid, 3, "df-2"),
        new(Blob, ConflictingOursOid, 0, "df-2/file"),

        new(Blob, ConflictingTheirsOid, 3, "df-3"),
        new(Blob, ConflictingAncestorOid, 1, "df-3/file"),
        new(Blob, ConflictingOursOid, 2, "df-3/file"),

        new(Blob, ConflictingOursOid, 2, "df-4"),
        new(Blob, ConflictingAncestorOid, 1, "df-4/file"),
        new(Blob, ConflictingTheirsOid, 3, "df-4/file")
    ];

    private static readonly Entry[] RenameEntries =
    [
        new(Blob, "68c6c84b091926c7d90aa6a79b2bc3bb6adccd8e", 0, "0a-no-change.txt"),
        new(Blob, "f0ce2b8e4986084d9b308fb72709e414c23eb5e6", 0, "0b-duplicated-in-ours.txt"),
        new(Blob, "f0ce2b8e4986084d9b308fb72709e414c23eb5e6", 1, "0b-rewritten-in-ours.txt"),
        new(Blob, "e376fbdd06ebf021c92724da9f26f44212734e3e", 2, "0b-rewritten-in-ours.txt"),
        new(Blob, "b2d399ae15224e1d58066e3c8df70ce37de7a656", 3, "0b-rewritten-in-ours.txt"),
        new(Blob, "2f56120107d680129a5d9791b521cb1e73a2ed31", 0, "0c-duplicated-in-theirs.txt"),
        new(Blob, "2f56120107d680129a5d9791b521cb1e73a2ed31", 1, "0c-rewritten-in-theirs.txt"),
        new(Blob, "efc9121fdedaf08ba180b53ebfbcf71bd488ed09", 2, "0c-rewritten-in-theirs.txt"),
        new(Blob, "712ebba6669ea847d9829e4f1059d6c830c8b531", 3, "0c-rewritten-in-theirs.txt"),
        new(Blob, "0d872f8e871a30208305978ecbf9e66d864f1638", 0, "1a-newname-in-ours-edited-in-theirs.txt"),
        new(Blob, "d0d4594e16f2e19107e3fa7ea63e7aaaff305ffb", 0, "1a-newname-in-ours.txt"),
        new(Blob, "ed9523e62e453e50dd9be1606af19399b96e397a", 0, "1b-newname-in-theirs-edited-in-ours.txt"),
        new(Blob, "2b5f1f181ee3b58ea751f5dd5d8f9b445520a136", 0, "1b-newname-in-theirs.txt"),
        new(Blob, "178940b450f238a56c0d75b7955cb57b38191982", 0, "2-newname-in-both.txt"),
        new(Blob, "18cb316b1cefa0f8a6946f0e201a8e1a6f845ab9", 2, "3a-newname-in-ours-deleted-in-theirs.txt"),
        new(Blob, "18cb316b1cefa0f8a6946f0e201a8e1a6f845ab9", 1, "3a-renamed-in-ours-deleted-in-theirs.txt"),
        new(Blob, "36219b49367146cb2e6a1555b5a9ebd4d0328495", 3, "3b-newname-in-theirs-deleted-in-ours.txt"),
        new(Blob, "36219b49367146cb2e6a1555b5a9ebd4d0328495", 1, "3b-renamed-in-theirs-deleted-in-ours.txt"),
        new(Blob, "227792b52aaa0b238bea00ec7e509b02623f168c", 2, "4a-newname-in-ours-added-in-theirs.txt"),
        new(Blob, "8b5b53cb2aa9ceb1139f5312fcfa3cc3c5a47c9a", 3, "4a-newname-in-ours-added-in-theirs.txt"),
        new(Blob, "227792b52aaa0b238bea00ec7e509b02623f168c", 1, "4a-renamed-in-ours-added-in-theirs.txt"),
        new(Blob, "de872ee3618b894992e9d1e18ba2ebe256a112f9", 2, "4b-newname-in-theirs-added-in-ours.txt"),
        new(Blob, "98d52d07c0b0bbf2b46548f6aa521295c2cb55db", 3, "4b-newname-in-theirs-added-in-ours.txt"),
        new(Blob, "98d52d07c0b0bbf2b46548f6aa521295c2cb55db", 1, "4b-renamed-in-theirs-added-in-ours.txt"),
        new(Blob, "d3719a5ae8e4d92276b5313ce976f6ee5af2b436", 2, "5a-newname-in-ours-added-in-theirs.txt"),
        new(Blob, "98ba4205fcf31f5dd93c916d35fe3f3b3d0e6714", 3, "5a-newname-in-ours-added-in-theirs.txt"),
        new(Blob, "d3719a5ae8e4d92276b5313ce976f6ee5af2b436", 1, "5a-renamed-in-ours-added-in-theirs.txt"),
        new(Blob, "d3719a5ae8e4d92276b5313ce976f6ee5af2b436", 3, "5a-renamed-in-ours-added-in-theirs.txt"),
        new(Blob, "385c8a0f26ddf79e9041e15e17dc352ed2c4cced", 2, "5b-newname-in-theirs-added-in-ours.txt"),
        new(Blob, "63247125386de9ec90a27ad36169307bf8a11a38", 3, "5b-newname-in-theirs-added-in-ours.txt"),
        new(Blob, "63247125386de9ec90a27ad36169307bf8a11a38", 1, "5b-renamed-in-theirs-added-in-ours.txt"),
        new(Blob, "63247125386de9ec90a27ad36169307bf8a11a38", 2, "5b-renamed-in-theirs-added-in-ours.txt"),
        new(Blob, "d8fa77b6833082c1ea36b7828a582d4c43882450", 2, "6-both-renamed-1-to-2-ours.txt"),
        new(Blob, "d8fa77b6833082c1ea36b7828a582d4c43882450", 3, "6-both-renamed-1-to-2-theirs.txt"),
        new(Blob, "d8fa77b6833082c1ea36b7828a582d4c43882450", 1, "6-both-renamed-1-to-2.txt"),
        new(Blob, "b42712cfe99a1a500b2a51fe984e0b8a7702ba11", 1, "7-both-renamed-side-1.txt"),
        new(Blob, "b42712cfe99a1a500b2a51fe984e0b8a7702ba11", 3, "7-both-renamed-side-1.txt"),
        new(Blob, "b69fe837e4cecfd4c9a40cdca7c138468687df07", 1, "7-both-renamed-side-2.txt"),
        new(Blob, "b69fe837e4cecfd4c9a40cdca7c138468687df07", 2, "7-both-renamed-side-2.txt"),
        new(Blob, "b42712cfe99a1a500b2a51fe984e0b8a7702ba11", 2, "7-both-renamed.txt"),
        new(Blob, "b69fe837e4cecfd4c9a40cdca7c138468687df07", 3, "7-both-renamed.txt")
    ];

    private static readonly NameEntry[] RenameNameEntries =
    [
        new("3a-renamed-in-ours-deleted-in-theirs.txt", "3a-newname-in-ours-deleted-in-theirs.txt", ""),
        new("3b-renamed-in-theirs-deleted-in-ours.txt", "", "3b-newname-in-theirs-deleted-in-ours.txt"),
        new("4a-renamed-in-ours-added-in-theirs.txt", "4a-newname-in-ours-added-in-theirs.txt", ""),
        new("4b-renamed-in-theirs-added-in-ours.txt", "", "4b-newname-in-theirs-added-in-ours.txt"),
        new("5a-renamed-in-ours-added-in-theirs.txt", "5a-newname-in-ours-added-in-theirs.txt", "5a-renamed-in-ours-added-in-theirs.txt"),
        new("5b-renamed-in-theirs-added-in-ours.txt", "5b-renamed-in-theirs-added-in-ours.txt", "5b-newname-in-theirs-added-in-ours.txt"),
        new("6-both-renamed-1-to-2.txt", "6-both-renamed-1-to-2-ours.txt", "6-both-renamed-1-to-2-theirs.txt"),
        new("7-both-renamed-side-1.txt", "7-both-renamed.txt", "7-both-renamed-side-1.txt"),
        new("7-both-renamed-side-2.txt", "7-both-renamed-side-2.txt", "7-both-renamed.txt")
    ];

    private static readonly Entry[] FourConflictEntries =
    [
        new(Blob, ConflictingAncestorOid, 1, "conflicting-1.txt"),
        new(Blob, ConflictingOursOid, 2, "conflicting-1.txt"),
        new(Blob, ConflictingTheirsOid, 3, "conflicting-1.txt"),

        new(Blob, ConflictingAncestorOid, 1, "conflicting-2.txt"),
        new(Blob, ConflictingOursOid, 2, "conflicting-2.txt"),
        new(Blob, ConflictingTheirsOid, 3, "conflicting-2.txt"),

        new(Blob, AutomergeableAncestorOid, 1, "conflicting-3.txt"),
        new(Blob, AutomergeableOursOid, 2, "conflicting-3.txt"),
        new(Blob, AutomergeableTheirsOid, 3, "conflicting-3.txt"),

        new(Blob, AutomergeableAncestorOid, 1, "conflicting-4.txt"),
        new(Blob, AutomergeableOursOid, 2, "conflicting-4.txt"),
        new(Blob, AutomergeableTheirsOid, 3, "conflicting-4.txt")
    ];

    [Fact]
    public void Ignored()
    {
        var options = new GitCheckoutOptions { Strategy = GitCheckoutStrategy.Safe | GitCheckoutStrategy.SkipUnmerged };

        this.CreateConflictingIndex();
        File.Delete(this.P("merge-resolve/conflicting.txt"));

        this.Repo.CheckoutIndex(this.index, options);

        Assert.False(this.Exists("merge-resolve/conflicting.txt"));
    }

    [Fact]
    public void Ours()
    {
        var options = new GitCheckoutOptions { Strategy = GitCheckoutStrategy.Safe | GitCheckoutStrategy.UseOurs };

        this.CreateConflictingIndex();

        this.Repo.CheckoutIndex(this.index, options);

        this.EnsureWorkdirContents("conflicting.txt", ConflictingOursFile);
    }

    [Fact]
    public void Theirs()
    {
        var options = new GitCheckoutOptions { Strategy = GitCheckoutStrategy.Safe | GitCheckoutStrategy.UseTheirs };

        this.CreateConflictingIndex();

        this.Repo.CheckoutIndex(this.index, options);

        this.EnsureWorkdirContents("conflicting.txt", ConflictingTheirsFile);
    }

    [Fact]
    public void Diff3()
    {
        this.CreateConflictingIndex();

        this.Repo.CheckoutIndex(this.index, new GitCheckoutOptions());

        this.EnsureWorkdirContents("conflicting.txt", ConflictingDiff3File);
    }

    [Fact]
    public void Automerge()
    {
        this.CreateIndex(
        [
            new(Blob, AutomergeableAncestorOid, 1, "automergeable.txt"),
            new(Blob, AutomergeableOursOid, 2, "automergeable.txt"),
            new(Blob, AutomergeableTheirsOid, 3, "automergeable.txt")
        ]);

        this.index.Write();

        this.Repo.CheckoutIndex(this.index, new GitCheckoutOptions());

        this.EnsureWorkdirContents("automergeable.txt", AutomergeableMergedFile);
    }

    [Fact]
    public void DirectoryFile()
    {
        this.CreateIndex(DirectoryFileEntries);
        this.index.Write();

        this.Repo.CheckoutIndex(this.index, new GitCheckoutOptions());

        this.EnsureWorkdirOid("df-1/file", ConflictingTheirsOid);
        this.EnsureWorkdirOid("df-1~ours", ConflictingOursOid);
        this.EnsureWorkdirOid("df-2/file", ConflictingOursOid);
        this.EnsureWorkdirOid("df-2~theirs", ConflictingTheirsOid);
        this.EnsureWorkdirOid("df-3/file", ConflictingOursOid);
        this.EnsureWorkdirOid("df-3~theirs", ConflictingTheirsOid);
        this.EnsureWorkdirOid("df-4~ours", ConflictingOursOid);
        this.EnsureWorkdirOid("df-4/file", ConflictingTheirsOid);
    }

    [Fact]
    public void DirectoryFileWithCustomLabels()
    {
        var options = new GitCheckoutOptions { OurLabel = "HEAD", TheirLabel = "branch" };

        this.CreateIndex(DirectoryFileEntries);
        this.index.Write();

        this.Repo.CheckoutIndex(this.index, options);

        this.EnsureWorkdirOid("df-1/file", ConflictingTheirsOid);
        this.EnsureWorkdirOid("df-1~HEAD", ConflictingOursOid);
        this.EnsureWorkdirOid("df-2/file", ConflictingOursOid);
        this.EnsureWorkdirOid("df-2~branch", ConflictingTheirsOid);
        this.EnsureWorkdirOid("df-3/file", ConflictingOursOid);
        this.EnsureWorkdirOid("df-3~branch", ConflictingTheirsOid);
        this.EnsureWorkdirOid("df-4~HEAD", ConflictingOursOid);
        this.EnsureWorkdirOid("df-4/file", ConflictingTheirsOid);
    }

    [Fact]
    public void LinkFile()
    {
        this.CreateIndex(
        [
            new(Blob, ConflictingAncestorOid, 1, "link-1"),
            new(Blob, ConflictingOursOid, 2, "link-1"),
            new(Link, LinkTheirsOid, 3, "link-1"),

            new(Blob, ConflictingAncestorOid, 1, "link-2"),
            new(Link, LinkOursOid, 2, "link-2"),
            new(Blob, ConflictingTheirsOid, 3, "link-2"),

            new(Link, LinkAncestorOid, 1, "link-3"),
            new(Blob, ConflictingOursOid, 2, "link-3"),
            new(Link, LinkTheirsOid, 3, "link-3"),

            new(Link, LinkAncestorOid, 1, "link-4"),
            new(Link, LinkOursOid, 2, "link-4"),
            new(Blob, ConflictingTheirsOid, 3, "link-4")
        ]);

        this.index.Write();

        this.Repo.CheckoutIndex(this.index, new GitCheckoutOptions());

        // A typechange conflict always keeps the file in the working directory
        this.EnsureWorkdirOid("link-1", ConflictingOursOid);
        this.EnsureWorkdirOid("link-2", ConflictingTheirsOid);
        this.EnsureWorkdirOid("link-3", ConflictingOursOid);
        this.EnsureWorkdirOid("link-4", ConflictingTheirsOid);
    }

    [Fact]
    public void Links()
    {
        this.CreateIndex(
        [
            new(Link, LinkAncestorOid, 1, "link-1"),
            new(Link, LinkOursOid, 2, "link-1"),
            new(Link, LinkTheirsOid, 3, "link-1"),

            new(Link, LinkOursOid, 2, "link-2"),
            new(Link, LinkTheirsOid, 3, "link-2")
        ]);

        this.index.Write();

        this.Repo.CheckoutIndex(this.index, new GitCheckoutOptions());

        // A conflict with a link always keeps the "ours" side, even with -Xtheirs
        this.EnsureWorkdirLink("link-1", LinkOursTarget);
        this.EnsureWorkdirLink("link-2", LinkOursTarget);
    }

    [Fact]
    public void AddAdd()
    {
        this.CreateIndex(
        [
            new(Blob, ConflictingOursOid, 2, "conflicting.txt"),
            new(Blob, ConflictingTheirsOid, 3, "conflicting.txt")
        ]);

        this.index.Write();

        this.Repo.CheckoutIndex(this.index, new GitCheckoutOptions());

        // Add/add writes diff3 files
        this.EnsureWorkdirContents("conflicting.txt", ConflictingDiff3File);
    }

    [Fact]
    public void ModeChange()
    {
        this.CreateIndex(
        [
            new(Blob, ConflictingAncestorOid, 1, "executable-1"),
            new(Exec, ConflictingAncestorOid, 2, "executable-1"),
            new(Blob, ConflictingTheirsOid, 3, "executable-1"),

            new(Blob, ConflictingAncestorOid, 1, "executable-2"),
            new(Blob, ConflictingOursOid, 2, "executable-2"),
            new(Exec, ConflictingAncestorOid, 3, "executable-2"),

            new(Exec, ConflictingAncestorOid, 1, "executable-3"),
            new(Blob, ConflictingAncestorOid, 2, "executable-3"),
            new(Exec, ConflictingTheirsOid, 3, "executable-3"),

            new(Exec, ConflictingAncestorOid, 1, "executable-4"),
            new(Exec, ConflictingOursOid, 2, "executable-4"),
            new(Blob, ConflictingAncestorOid, 3, "executable-4"),

            new(Blob, ConflictingAncestorOid, 1, "executable-5"),
            new(Exec, ConflictingOursOid, 2, "executable-5"),
            new(Blob, ConflictingTheirsOid, 3, "executable-5"),

            new(Exec, ConflictingAncestorOid, 1, "executable-6"),
            new(Blob, ConflictingOursOid, 2, "executable-6"),
            new(Exec, ConflictingTheirsOid, 3, "executable-6")
        ]);

        this.index.Write();

        this.Repo.CheckoutIndex(this.index, new GitCheckoutOptions());

        // Keep the modified mode
        this.EnsureWorkdirOid("executable-1", ConflictingTheirsOid);
        this.EnsureWorkdirMode("executable-1", Exec);

        this.EnsureWorkdirOid("executable-2", ConflictingOursOid);
        this.EnsureWorkdirMode("executable-2", Exec);

        this.EnsureWorkdirOid("executable-3", ConflictingTheirsOid);
        this.EnsureWorkdirMode("executable-3", Blob);

        this.EnsureWorkdirOid("executable-4", ConflictingOursOid);
        this.EnsureWorkdirMode("executable-4", Blob);

        this.EnsureWorkdirContents("executable-5", ConflictingDiff3File);
        this.EnsureWorkdirMode("executable-5", Exec);

        this.EnsureWorkdirContents("executable-6", ConflictingDiff3File);
        this.EnsureWorkdirMode("executable-6", Blob);
    }

    [Fact]
    public void Renames()
    {
        this.CreateIndex(RenameEntries);
        this.CreateIndexNames(RenameNameEntries);
        this.index.Write();

        this.Repo.CheckoutIndex(this.index, new GitCheckoutOptions());

        this.EnsureWorkdir("0a-no-change.txt", Blob, "68c6c84b091926c7d90aa6a79b2bc3bb6adccd8e");
        this.EnsureWorkdir("0b-duplicated-in-ours.txt", Blob, "f0ce2b8e4986084d9b308fb72709e414c23eb5e6");
        this.EnsureWorkdir("0b-rewritten-in-ours.txt", Blob, "4c7e515d6d52d820496858f2f059ece69e99e2e3");
        this.EnsureWorkdir("0c-duplicated-in-theirs.txt", Blob, "2f56120107d680129a5d9791b521cb1e73a2ed31");
        this.EnsureWorkdir("0c-rewritten-in-theirs.txt", Blob, "4648d658682d1155c2a3db5b0c53305e26884ea5");
        this.EnsureWorkdir("1a-newname-in-ours-edited-in-theirs.txt", Blob, "0d872f8e871a30208305978ecbf9e66d864f1638");
        this.EnsureWorkdir("1a-newname-in-ours.txt", Blob, "d0d4594e16f2e19107e3fa7ea63e7aaaff305ffb");
        this.EnsureWorkdir("1b-newname-in-theirs-edited-in-ours.txt", Blob, "ed9523e62e453e50dd9be1606af19399b96e397a");
        this.EnsureWorkdir("1b-newname-in-theirs.txt", Blob, "2b5f1f181ee3b58ea751f5dd5d8f9b445520a136");
        this.EnsureWorkdir("2-newname-in-both.txt", Blob, "178940b450f238a56c0d75b7955cb57b38191982");
        this.EnsureWorkdir("3a-newname-in-ours-deleted-in-theirs.txt", Blob, "18cb316b1cefa0f8a6946f0e201a8e1a6f845ab9");
        this.EnsureWorkdir("3b-newname-in-theirs-deleted-in-ours.txt", Blob, "36219b49367146cb2e6a1555b5a9ebd4d0328495");
        this.EnsureWorkdir("4a-newname-in-ours-added-in-theirs.txt~ours", Blob, "227792b52aaa0b238bea00ec7e509b02623f168c");
        this.EnsureWorkdir("4a-newname-in-ours-added-in-theirs.txt~theirs", Blob, "8b5b53cb2aa9ceb1139f5312fcfa3cc3c5a47c9a");
        this.EnsureWorkdir("4b-newname-in-theirs-added-in-ours.txt~ours", Blob, "de872ee3618b894992e9d1e18ba2ebe256a112f9");
        this.EnsureWorkdir("4b-newname-in-theirs-added-in-ours.txt~theirs", Blob, "98d52d07c0b0bbf2b46548f6aa521295c2cb55db");
        this.EnsureWorkdir("5a-newname-in-ours-added-in-theirs.txt~ours", Blob, "d3719a5ae8e4d92276b5313ce976f6ee5af2b436");
        this.EnsureWorkdir("5a-newname-in-ours-added-in-theirs.txt~theirs", Blob, "98ba4205fcf31f5dd93c916d35fe3f3b3d0e6714");
        this.EnsureWorkdir("5b-newname-in-theirs-added-in-ours.txt~ours", Blob, "385c8a0f26ddf79e9041e15e17dc352ed2c4cced");
        this.EnsureWorkdir("5b-newname-in-theirs-added-in-ours.txt~theirs", Blob, "63247125386de9ec90a27ad36169307bf8a11a38");
        this.EnsureWorkdir("6-both-renamed-1-to-2-ours.txt", Blob, "d8fa77b6833082c1ea36b7828a582d4c43882450");
        this.EnsureWorkdir("6-both-renamed-1-to-2-theirs.txt", Blob, "d8fa77b6833082c1ea36b7828a582d4c43882450");
        this.EnsureWorkdir("7-both-renamed.txt~ours", Blob, "b42712cfe99a1a500b2a51fe984e0b8a7702ba11");
        this.EnsureWorkdir("7-both-renamed.txt~theirs", Blob, "b69fe837e4cecfd4c9a40cdca7c138468687df07");
    }

    [Fact]
    public void RenameKeepOurs()
    {
        var options = new GitCheckoutOptions { Strategy = GitCheckoutStrategy.Safe | GitCheckoutStrategy.UseOurs };

        this.CreateIndex(RenameEntries);
        this.CreateIndexNames(RenameNameEntries);
        this.index.Write();

        this.Repo.CheckoutIndex(this.index, options);

        this.EnsureWorkdir("0a-no-change.txt", Blob, "68c6c84b091926c7d90aa6a79b2bc3bb6adccd8e");
        this.EnsureWorkdir("0b-duplicated-in-ours.txt", Blob, "f0ce2b8e4986084d9b308fb72709e414c23eb5e6");
        this.EnsureWorkdir("0b-rewritten-in-ours.txt", Blob, "e376fbdd06ebf021c92724da9f26f44212734e3e");
        this.EnsureWorkdir("0c-duplicated-in-theirs.txt", Blob, "2f56120107d680129a5d9791b521cb1e73a2ed31");
        this.EnsureWorkdir("0c-rewritten-in-theirs.txt", Blob, "efc9121fdedaf08ba180b53ebfbcf71bd488ed09");
        this.EnsureWorkdir("1a-newname-in-ours-edited-in-theirs.txt", Blob, "0d872f8e871a30208305978ecbf9e66d864f1638");
        this.EnsureWorkdir("1a-newname-in-ours.txt", Blob, "d0d4594e16f2e19107e3fa7ea63e7aaaff305ffb");
        this.EnsureWorkdir("1b-newname-in-theirs-edited-in-ours.txt", Blob, "ed9523e62e453e50dd9be1606af19399b96e397a");
        this.EnsureWorkdir("1b-newname-in-theirs.txt", Blob, "2b5f1f181ee3b58ea751f5dd5d8f9b445520a136");
        this.EnsureWorkdir("2-newname-in-both.txt", Blob, "178940b450f238a56c0d75b7955cb57b38191982");
        this.EnsureWorkdir("3a-newname-in-ours-deleted-in-theirs.txt", Blob, "18cb316b1cefa0f8a6946f0e201a8e1a6f845ab9");
        this.EnsureWorkdir("3b-newname-in-theirs-deleted-in-ours.txt", Blob, "36219b49367146cb2e6a1555b5a9ebd4d0328495");
        this.EnsureWorkdir("4a-newname-in-ours-added-in-theirs.txt", Blob, "227792b52aaa0b238bea00ec7e509b02623f168c");
        this.EnsureWorkdir("4b-newname-in-theirs-added-in-ours.txt", Blob, "de872ee3618b894992e9d1e18ba2ebe256a112f9");
        this.EnsureWorkdir("5a-newname-in-ours-added-in-theirs.txt", Blob, "d3719a5ae8e4d92276b5313ce976f6ee5af2b436");
        this.EnsureWorkdir("5b-newname-in-theirs-added-in-ours.txt", Blob, "385c8a0f26ddf79e9041e15e17dc352ed2c4cced");
        this.EnsureWorkdir("6-both-renamed-1-to-2-ours.txt", Blob, "d8fa77b6833082c1ea36b7828a582d4c43882450");
        this.EnsureWorkdir("7-both-renamed.txt", Blob, "b42712cfe99a1a500b2a51fe984e0b8a7702ba11");
    }

    [Fact]
    public void NameMangledFileExistsInWorkdir()
    {
        this.CreateIndex(
        [
            new(Blob, "b42712cfe99a1a500b2a51fe984e0b8a7702ba11", 1, "test-one-side-one.txt"),
            new(Blob, "b42712cfe99a1a500b2a51fe984e0b8a7702ba11", 3, "test-one-side-one.txt"),
            new(Blob, "b69fe837e4cecfd4c9a40cdca7c138468687df07", 1, "test-one-side-two.txt"),
            new(Blob, "b69fe837e4cecfd4c9a40cdca7c138468687df07", 2, "test-one-side-two.txt"),
            new(Blob, "b42712cfe99a1a500b2a51fe984e0b8a7702ba11", 2, "test-one.txt"),
            new(Blob, "b69fe837e4cecfd4c9a40cdca7c138468687df07", 3, "test-one.txt"),

            new(Blob, "b42712cfe99a1a500b2a51fe984e0b8a7702ba11", 1, "test-two-side-one.txt"),
            new(Blob, "b42712cfe99a1a500b2a51fe984e0b8a7702ba11", 3, "test-two-side-one.txt"),
            new(Blob, "b69fe837e4cecfd4c9a40cdca7c138468687df07", 1, "test-two-side-two.txt"),
            new(Blob, "b69fe837e4cecfd4c9a40cdca7c138468687df07", 2, "test-two-side-two.txt"),
            new(Blob, "b42712cfe99a1a500b2a51fe984e0b8a7702ba11", 2, "test-two.txt"),
            new(Blob, "b69fe837e4cecfd4c9a40cdca7c138468687df07", 3, "test-two.txt"),

            new(Blob, "b42712cfe99a1a500b2a51fe984e0b8a7702ba11", 1, "test-three-side-one.txt"),
            new(Blob, "b42712cfe99a1a500b2a51fe984e0b8a7702ba11", 3, "test-three-side-one.txt"),
            new(Blob, "b69fe837e4cecfd4c9a40cdca7c138468687df07", 1, "test-three-side-two.txt"),
            new(Blob, "b69fe837e4cecfd4c9a40cdca7c138468687df07", 2, "test-three-side-two.txt"),
            new(Blob, "b42712cfe99a1a500b2a51fe984e0b8a7702ba11", 2, "test-three.txt"),
            new(Blob, "b69fe837e4cecfd4c9a40cdca7c138468687df07", 3, "test-three.txt"),

            new(Blob, ConflictingAncestorOid, 1, "directory_file-one"),
            new(Blob, ConflictingOursOid, 2, "directory_file-one"),
            new(Blob, ConflictingTheirsOid, 0, "directory_file-one/file"),

            new(Blob, ConflictingAncestorOid, 1, "directory_file-two"),
            new(Blob, ConflictingOursOid, 0, "directory_file-two/file"),
            new(Blob, ConflictingTheirsOid, 3, "directory_file-two")
        ]);

        this.CreateIndexNames(
        [
            new("test-one-side-one.txt", "test-one.txt", "test-one-side-one.txt"),
            new("test-one-side-two.txt", "test-one-side-two.txt", "test-one.txt"),

            new("test-two-side-one.txt", "test-two.txt", "test-two-side-one.txt"),
            new("test-two-side-two.txt", "test-two-side-two.txt", "test-two.txt"),

            new("test-three-side-one.txt", "test-three.txt", "test-three-side-one.txt"),
            new("test-three-side-two.txt", "test-three-side-two.txt", "test-three.txt")
        ]);

        this.index.Write();

        // Adds files that clash with the names chosen for the files written for each side
        this.MakeFile("merge-resolve/test-one.txt~ours", "Expect index contents to be written to ~ours_0");
        this.MakeFile("merge-resolve/test-one.txt~theirs", "Expect index contents to be written to ~theirs_0");

        this.MakeFile("merge-resolve/test-two.txt~ours", "Expect index contents to be written to ~ours_3");
        this.MakeFile("merge-resolve/test-two.txt~theirs", "Expect index contents to be written to ~theirs_3");
        this.MakeFile("merge-resolve/test-two.txt~ours_0", "Expect index contents to be written to ~ours_3");
        this.MakeFile("merge-resolve/test-two.txt~theirs_0", "Expect index contents to be written to ~theirs_3");
        this.MakeFile("merge-resolve/test-two.txt~ours_1", "Expect index contents to be written to ~ours_3");
        this.MakeFile("merge-resolve/test-two.txt~theirs_1", "Expect index contents to be written to ~theirs_3");
        this.MakeFile("merge-resolve/test-two.txt~ours_2", "Expect index contents to be written to ~ours_3");
        this.MakeFile("merge-resolve/test-two.txt~theirs_2", "Expect index contents to be written to ~theirs_3");

        this.MakeFile("merge-resolve/test-three.txt~Ours", "Expect case insensitive filesystems to create ~ours_0");
        this.MakeFile("merge-resolve/test-three.txt~THEIRS", "Expect case insensitive filesystems to create ~theirs_0");

        this.MakeFile("merge-resolve/directory_file-one~ours", "Index contents written to ~ours_0 in this D/F conflict");
        this.MakeFile("merge-resolve/directory_file-two~theirs", "Index contents written to ~theirs_0 in this D/F conflict");

        this.Repo.CheckoutIndex(this.index, new GitCheckoutOptions());

        this.EnsureWorkdir("test-one.txt~ours_0", Blob, "b42712cfe99a1a500b2a51fe984e0b8a7702ba11");
        this.EnsureWorkdir("test-one.txt~theirs_0", Blob, "b69fe837e4cecfd4c9a40cdca7c138468687df07");

        this.EnsureWorkdir("test-two.txt~ours_3", Blob, "b42712cfe99a1a500b2a51fe984e0b8a7702ba11");
        this.EnsureWorkdir("test-two.txt~theirs_3", Blob, "b69fe837e4cecfd4c9a40cdca7c138468687df07");

        // Name is mangled on case insensitive only
        if (this.Repo.Config.GetBoolean("core.ignorecase") == true)
        {
            this.EnsureWorkdir("test-three.txt~ours_0", Blob, "b42712cfe99a1a500b2a51fe984e0b8a7702ba11");
            this.EnsureWorkdir("test-three.txt~theirs_0", Blob, "b69fe837e4cecfd4c9a40cdca7c138468687df07");
        }
        else
        {
            this.EnsureWorkdir("test-three.txt~ours", Blob, "b42712cfe99a1a500b2a51fe984e0b8a7702ba11");
            this.EnsureWorkdir("test-three.txt~theirs", Blob, "b69fe837e4cecfd4c9a40cdca7c138468687df07");
        }

        this.EnsureWorkdir("directory_file-one~ours_0", Blob, ConflictingOursOid);
        this.EnsureWorkdir("directory_file-two~theirs_0", Blob, ConflictingTheirsOid);
    }

    [Fact]
    public void UpdateOnly()
    {
        var options = new GitCheckoutOptions { Strategy = GitCheckoutStrategy.Safe | GitCheckoutStrategy.UpdateOnly };

        // Only the first three entries are added
        this.CreateIndex(
        [
            new(Blob, AutomergeableAncestorOid, 1, "automergeable.txt"),
            new(Blob, AutomergeableOursOid, 2, "automergeable.txt"),
            new(Blob, AutomergeableTheirsOid, 3, "automergeable.txt")
        ]);

        this.index.Write();

        Directory.CreateDirectory(this.P("merge-resolve/directory_file-two"));
        this.MakeFile("merge-resolve/directory_file-two/file", ConflictingOursFile);

        this.Repo.CheckoutIndex(this.index, options);

        this.EnsureWorkdirContents("automergeable.txt", AutomergeableMergedFile);
        this.EnsureWorkdir("directory_file-two/file", Blob, ConflictingOursOid);

        Assert.False(this.Exists("merge-resolve/modify-delete"));
        Assert.False(this.Exists("merge-resolve/test-one.txt"));
        Assert.False(this.Exists("merge-resolve/test-one-side-one.txt"));
        Assert.False(this.Exists("merge-resolve/test-one-side-two.txt"));
        Assert.False(this.Exists("merge-resolve/test-one.txt~ours"));
        Assert.False(this.Exists("merge-resolve/test-one.txt~theirs"));
        Assert.False(this.Exists("merge-resolve/directory_file-one/file"));
        Assert.False(this.Exists("merge-resolve/directory_file-one~ours"));
        Assert.False(this.Exists("merge-resolve/directory_file-two~theirs"));
    }

    [Fact]
    public void PathFilters()
    {
        var options = new GitCheckoutOptions { Paths = ["conflicting-1.txt", "conflicting-3.txt"] };

        this.CreateIndex(FourConflictEntries);
        this.index.Write();

        this.Repo.CheckoutIndex(this.index, options);

        this.EnsureWorkdirContents("conflicting-1.txt", ConflictingDiff3File);
        Assert.False(this.Exists("merge-resolve/conflicting-2.txt"));
        this.EnsureWorkdirContents("conflicting-3.txt", AutomergeableMergedFile);
        Assert.False(this.Exists("merge-resolve/conflicting-4.txt"));
    }

    [Fact]
    public void ReportProgress()
    {
        var paths = new List<string>();

        var options = new GitCheckoutOptions
        {
            Progress = (path, _, _) =>
            {
                if (path != null)
                {
                    paths.Add(path);
                }
            }
        };

        this.CreateIndex(FourConflictEntries);
        this.index.Write();

        this.Repo.CheckoutIndex(this.index, options);

        Assert.Equal(["conflicting-1.txt", "conflicting-2.txt", "conflicting-3.txt", "conflicting-4.txt"], paths);
    }
}
