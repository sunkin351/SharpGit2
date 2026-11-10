using System.Text;

using SharpGit2.Managed.Diff;
using SharpGit2.Managed.Tree;

using static SharpGit2.Managed.Tests.Diff.DiffHelpers;

namespace SharpGit2.Managed.Tests.Diff;

/// <summary>
/// Tests of rename detection.
/// </summary>
/// <remarks>
/// The options version check doesn't apply. Checkout isn't available yet, so the forced checkouts of HEAD
/// are emulated (see <see cref="ForceCheckoutHead"/>).
/// </remarks>
public class DiffRenameTests : SharpGit2RepositoryTestBase
{
    private const string InitialCommit = "31e47d8c1fa36d7f8d537b96158e3f024de0a9f2";
    private const string CopyRenameCommit = "2bc7f351d20b53f1c72c16c4b036e491c478c49a";
    private const string RewriteCopyCommit = "1c068dee5790ef1580cfc4cd670915b48d790084";
    private const string RenameModificationCommit = "19dd32dfb1520a64e5bbaae8dce6ef423dfa2f13";
    private const string RewriteDeleteCommit = "84d8efa38af7ace2b302de0adbda16b1f1cd2e1b";
    private const string DeleteRenameCommit = "be053a189b0bbde545e0a3f59ce00b46ad29ce0d";
    private const string BreakRewriteBaseCommit = "db98035f715427eef1f5e17f03e1801c05301e9e";
    private const string BreakRewriteCommit = "7e7bfb88ba9bc65fd700fee1819cf1c317aafa56";

    // Commit history of the renames fixture, one block per commit:
    //
    // commit 31e47d8c1fa36d7f8d537b96158e3f024de0a9f2 -
    //   serving.txt     (25 lines)
    //   sevencities.txt (50 lines)
    // commit 2bc7f351d20b53f1c72c16c4b036e491c478c49a -
    //   serving.txt     -> sixserving.txt  (rename, no change, 100% match)
    //   sevencities.txt -> sevencities.txt (no change)
    //   sevencities.txt -> songofseven.txt (copy, no change, 100% match)
    // commit 1c068dee5790ef1580cfc4cd670915b48d790084
    //   songofseven.txt -> songofseven.txt (major rewrite, <20% match - split)
    //   sixserving.txt  -> sixserving.txt  (indentation change)
    //   sixserving.txt  -> ikeepsix.txt    (copy, add title, >80% match)
    //   sevencities.txt                    (no change)
    // commit 19dd32dfb1520a64e5bbaae8dce6ef423dfa2f13
    //   songofseven.txt -> untimely.txt    (rename, convert to crlf)
    //   ikeepsix.txt    -> ikeepsix.txt    (reorder sections in file)
    //   sixserving.txt  -> sixserving.txt  (whitespace change - not just indent)
    //   sevencities.txt -> songof7cities.txt (rename, small text changes)
    // commit 84d8efa38af7ace2b302de0adbda16b1f1cd2e1b
    //   songof7cities.txt -> songof7citie.txt (major rewrite, <20% match)
    //   ikeepsix.txt      ->                  (deleted)
    //   untimely.txt                          (no change)
    //   sixserving.txt                        (no change)
    // commit be053a189b0bbde545e0a3f59ce00b46ad29ce0d
    //   ikeepsix.txt      ->              (deleted)
    //   songof7cities.txt -> ikeepsix.txt (rename, 100% match)
    //   untimely.txt                      (no change)
    //   sixserving.txt                    (no change)

    public DiffRenameTests()
    {
        this.InitSandbox(nameof(DiffRenameTests), null, "renames");

        this.Repository!.Config.Set("core.autocrlf", false);
    }

    private string Sandboxed(string path) => Path.Combine(this.SandboxPath, path);

    private byte[] ReadFile(string path) => File.ReadAllBytes(this.Sandboxed(path));

    private void WriteFile(string path, byte[] content) => File.WriteAllBytes(this.Sandboxed(path), content);

    private void WriteFile(string path, string content) => File.WriteAllText(this.Sandboxed(path), content);

    private GitTree HeadTree() => (GitTree)this.Repository!.RevParseSingle("HEAD^{tree}")!;

    private GitTree Tree(string commit) => ResolveCommitToTree(this.Repository!, commit);

    /// <summary>
    /// Forces a checkout of HEAD, for the flat trees of the renames repository: the index gets the tree of
    /// HEAD, and the working directory its files (without the files of the index that HEAD doesn't have).
    /// </summary>
    private void ForceCheckoutHead()
    {
        var repo = this.Repository!;
        var tree = this.HeadTree();
        var index = repo.Index;

        foreach (var entry in index.ToArray())
        {
            if (tree.GetByName(entry.Path) == null)
            {
                File.Delete(this.Sandboxed(entry.Path));
            }
        }

        for (int i = 0; i < tree.EntryCount; i++)
        {
            var entry = tree[i];
            this.WriteFile(entry.FileName, repo.Objects.LookupBlob(in entry.ObjectId).GetRawContent().ToArray());
        }

        index.ReadTree(tree);
        index.Write();
    }

    // The file callback: the status and paths of each delta, in order
    private static int AssertDeltas(GitDiff diff, GitDeltaType[] statuses, string[] sources, string[] targets)
    {
        int index = 0;

        foreach (var patch in diff.EnumeratePatches())
        {
            var delta = patch.Delta;

            Assert.True(index < statuses.Length);
            Assert.Equal(statuses[index], delta.Status);
            Assert.Equal(sources[index], delta.OldFile.Path);
            Assert.Equal(targets[index], delta.NewFile.Path);

            index++;
        }

        return index;
    }

    private static byte[] LfToCrlf(byte[] content)
    {
        var output = new List<byte>(content.Length * 2);

        for (int i = 0; i < content.Length; i++)
        {
            if (content[i] == '\n' && (i == 0 || content[i - 1] != '\r'))
            {
                output.Add((byte)'\r');
            }

            output.Add(content[i]);
        }

        return [.. output];
    }

    [Fact]
    public void MatchOid()
    {
        // One options object for all the steps (its thresholds carry over)
        var opts = new GitDiffFindOptions();

        var repo = this.Repository!;
        var oldTree = this.Tree(InitialCommit);
        var newTree = this.Tree(CopyRenameCommit);

        // The include-unmodified option is needed to emulate --find-copies-harder during the rename transformation
        var diffOptions = new GitDiffOptions { Flags = GitDiffOptionFlags.IncludeUnmodified };

        var diff = GitDiff.TreeToTree(repo, oldTree, newTree, diffOptions);

        // git diff --no-renames 31e47d8c 2bc7f351
        AssertCounts(ForEach(diff), 4, unmodified: 1, added: 2, deleted: 1);

        // git diff 31e47d8c 2bc7f351 (not with null options, which would follow diff.renames)
        opts.Flags = GitDiffFindFlags.FindRenames;
        diff.FindSimilar(opts);
        AssertCounts(ForEach(diff), 3, unmodified: 1, added: 1, renamed: 1);

        // git diff --find-copies-harder 31e47d8c 2bc7f351
        diff = GitDiff.TreeToTree(repo, oldTree, newTree, diffOptions);
        opts.Flags = GitDiffFindFlags.FindCopiesFromUnmodified;
        diff.FindSimilar(opts);
        AssertCounts(ForEach(diff), 3, unmodified: 1, copied: 1, renamed: 1);

        // git diff --find-copies-harder -M100 -B100 31e47d8c 2bc7f351
        diff = GitDiff.TreeToTree(repo, oldTree, newTree, diffOptions);
        opts.Flags = GitDiffFindFlags.FindCopiesFromUnmodified | GitDiffFindFlags.ExactMatchOnly;
        diff.FindSimilar(opts);
        AssertCounts(ForEach(diff), 3, unmodified: 1, copied: 1, renamed: 1);
    }

    [Fact]
    public void NotExactMatch()
    {
        // One options object for all the steps (its thresholds carry over)
        var opts = new GitDiffFindOptions();

        var repo = this.Repository!;

        // Expected: songofseven.txt is rewritten (under 20% match, so it is split), sixserving.txt has an indentation
        // change, sixserving.txt is copied to ikeepsix.txt (title added, over 80% match), and sevencities.txt is
        // unchanged.
        var oldTree = this.Tree(CopyRenameCommit);
        var newTree = this.Tree(RewriteCopyCommit);

        var diffOptions = new GitDiffOptions { Flags = GitDiffOptionFlags.IncludeUnmodified };

        var diff = GitDiff.TreeToTree(repo, oldTree, newTree, diffOptions);

        // git diff --no-renames 2bc7f351 1c068dee
        AssertCounts(ForEach(diff), 4, unmodified: 1, modified: 2, added: 1);

        // git diff -M 2bc7f351 1c068dee
        opts.Flags = GitDiffFindFlags.FindRenames;
        diff.FindSimilar(opts);
        AssertCounts(ForEach(diff), 4, unmodified: 1, modified: 2, added: 1);

        // git diff -M -C 2bc7f351 1c068dee
        diff = GitDiff.TreeToTree(repo, oldTree, newTree, diffOptions);
        opts.Flags = GitDiffFindFlags.FindRenames | GitDiffFindFlags.FindCopies;
        diff.FindSimilar(opts);
        AssertCounts(ForEach(diff), 4, unmodified: 1, modified: 2, copied: 1);

        // Expected result of: git diff -M -C --find-copies-harder --break-rewrites 2bc7f351 1c068dee
        diff = GitDiff.TreeToTree(repo, oldTree, newTree, diffOptions);
        opts.Flags = GitDiffFindFlags.FindAll;
        opts.BreakRewriteThreshold = 70;
        diff.FindSimilar(opts);
        AssertCounts(ForEach(diff), 5, unmodified: 1, modified: 1, added: 1, deleted: 1, copied: 1);

        // Expected: songofseven.txt becomes untimely.txt (renamed, converted to CRLF); ikeepsix.txt is kept with its
        // sections reordered; sixserving.txt is kept with whitespace changes beyond indentation; sevencities.txt
        // becomes songof7cities.txt (renamed, small text changes).
        oldTree = newTree;
        newTree = this.Tree(RenameModificationCommit);

        diff = GitDiff.TreeToTree(repo, oldTree, newTree, diffOptions);

        // git diff --no-renames 1c068dee 19dd32df
        AssertCounts(ForEach(diff), 6, modified: 2, added: 2, deleted: 2);

        // git diff -M -C 1c068dee 19dd32df
        diff = GitDiff.TreeToTree(repo, oldTree, newTree, diffOptions);
        opts.Flags = GitDiffFindFlags.FindRenames | GitDiffFindFlags.FindCopies;
        diff.FindSimilar(opts);
        AssertCounts(ForEach(diff), 4, modified: 2, renamed: 2);

        // Expected result of: git diff -M -C --find-copies-harder --break-rewrites 1c068dee 19dd32df, with the default
        // similarity: the whitespace changes inside the lines of sixserving.txt are significant enough to split it
        // into an added and a deleted file
        diff = GitDiff.TreeToTree(repo, oldTree, newTree, diffOptions);
        opts.Flags = GitDiffFindFlags.FindAll;
        diff.FindSimilar(opts);
        AssertCounts(ForEach(diff), 5, modified: 1, added: 1, deleted: 1, renamed: 2);

        // The same with whitespace ignored, which no longer splits sixserving.txt
        diff = GitDiff.TreeToTree(repo, oldTree, newTree, diffOptions);
        opts.Flags = GitDiffFindFlags.FindAll | GitDiffFindFlags.IgnoreWhitespace;
        diff.FindSimilar(opts);
        AssertCounts(ForEach(diff), 4, modified: 2, renamed: 2);
    }

    [Fact]
    public void TestSmallFiles()
    {
        var repo = this.Repository!;
        var index = repo.Index;

        this.WriteFile("small.txt", "Hello World!\n");
        index.AddByPath("small.txt");

        var headCommit = (GitCommit)repo.RevParseSingle("HEAD")!;
        var treeId = index.WriteTree();
        var commitTree = repo.Objects.LookupTree(in treeId);
        var signature = new GitSignature("Rename", "rename@example.com", DateTimeOffset.FromUnixTimeSeconds(1404157834));
        repo.CreateCommitInternal(Constants.GitHeadFile, signature, signature, "Test commit", null, in treeId, [headCommit.ObjectID], true);

        this.WriteFile("copy.txt", "Hello World!\n");
        File.Delete(this.Sandboxed("small.txt"));

        var diff = GitDiff.TreeToWorkDir(repo, commitTree, new GitDiffOptions { Flags = GitDiffOptionFlags.IncludeUntracked });
        diff.FindSimilar(new GitDiffFindOptions { Flags = GitDiffFindFlags.FindRenames | GitDiffFindFlags.FindForUntracked });

        var delta = Assert.Single(diff);
        Assert.Equal(GitDeltaType.Renamed, delta.Status);
        Assert.Equal("small.txt", delta.OldFile.Path);
        Assert.Equal("copy.txt", delta.NewFile.Path);
    }

    [Fact]
    public void WorkingDirectoryChanges()
    {
        // One options object for all the steps (its thresholds carry over)
        var opts = new GitDiffFindOptions();

        var repo = this.Repository!;
        var tree = this.Tree(CopyRenameCommit);
        var diffOptions = new GitDiffOptions { Flags = GitDiffOptionFlags.IncludeUnmodified | GitDiffOptionFlags.IncludeUntracked };

        // $ git cat-file -p 2bc7f351d20b53f1c72c16c4b036e491c478c49a^{tree}
        //
        // 100644 blob 66311f5cfbe7836c27510a3ba2f43e282e2c8bba	sevencities.txt
        // 100644 blob ad0a8e55a104ac54a8a29ed4b84b49e76837a113	sixserving.txt
        // 100644 blob 66311f5cfbe7836c27510a3ba2f43e282e2c8bba	songofseven.txt
        //
        // $ for f in *.txt; do echo `git hash-object -t blob $f` $f; done
        //
        // eaf4a3e3bfe68585e90cada20736ace491cd100b ikeepsix.txt
        // f90d4fc20ecddf21eebe6a37e9225d244339d2b5 sixserving.txt
        // 4210ffd5c390b21dd5483375e75288dea9ede512 songof7cities.txt
        // 9a69d960ae94b060f56c2a8702545e2bb1abb935 untimely.txt
        var diff = GitDiff.TreeToWorkDir(repo, tree, diffOptions);

        // git diff --no-renames 2bc7f351
        AssertCounts(ForEach(diff), 6, modified: 1, deleted: 2, untracked: 3);

        // git diff -M 2bc7f351
        opts.Flags = GitDiffFindFlags.FindAll;
        diff.FindSimilar(opts);
        AssertCounts(ForEach(diff), 5, renamed: 2, deleted: 1, untracked: 2);

        // Rewrite the working directory files, with and without CRLF changes
        byte[] oldContent = this.ReadFile("songof7cities.txt");
        this.WriteFile("songof7cities.txt", LfToCrlf(oldContent));

        // git diff -M 2bc7f351
        diff = GitDiff.TreeToWorkDir(repo, tree, diffOptions);
        opts.Flags = GitDiffFindFlags.FindAll;
        diff.FindSimilar(opts);
        AssertCounts(ForEach(diff), 5, renamed: 2, deleted: 1, untracked: 2);

        // A different whitespace option
        diff = GitDiff.TreeToWorkDir(repo, tree, diffOptions);
        opts.Flags = GitDiffFindFlags.FindAll | GitDiffFindFlags.DontIgnoreWhitespace;
        opts.RenameThreshold = 70;
        diff.FindSimilar(opts);
        AssertCounts(ForEach(diff), 6, renamed: 1, deleted: 2, untracked: 3);

        // A different matching option
        diff = GitDiff.TreeToWorkDir(repo, tree, diffOptions);
        opts.Flags = GitDiffFindFlags.FindAll | GitDiffFindFlags.ExactMatchOnly;
        diff.FindSimilar(opts);
        AssertCounts(ForEach(diff), 6, modified: 1, untracked: 3, deleted: 2);

        // Again with an exact match blob
        var blob = repo.Objects.LookupBlob(GitObjectID.Parse("66311f5cfbe7836c27510a3ba2f43e282e2c8bba", GitObjectIDType.SHA1));
        this.WriteFile("songof7cities.txt", blob.GetRawContent().ToArray());

        diff = GitDiff.TreeToWorkDir(repo, tree, diffOptions);
        opts.Flags = GitDiffFindFlags.FindAll | GitDiffFindFlags.ExactMatchOnly;
        diff.FindSimilar(opts);
        AssertCounts(ForEach(diff), 5, modified: 1, deleted: 1, renamed: 1, untracked: 2);
    }

    [Fact]
    public void Patch()
    {
        const string expected =
            "diff --git a/sixserving.txt b/ikeepsix.txt\nindex ad0a8e5..36020db 100644\n--- a/sixserving.txt\n+++ b/ikeepsix.txt\n@@ -1,3 +1,6 @@\n+I Keep Six Honest Serving-Men\n+=============================\n+\n I KEEP six honest serving-men\n  (They taught me all I knew);\n Their names are What and Why and When\n@@ -21,4 +24,4 @@ She sends'em abroad on her own affairs,\n One million Hows, two million Wheres,\n And seven million Whys!\n \n-                -- Rudyard Kipling\n+  -- Rudyard Kipling\n";

        var repo = this.Repository!;
        var diff = GitDiff.TreeToTree(
            repo,
            this.Tree(CopyRenameCommit),
            this.Tree(RewriteCopyCommit),
            new GitDiffOptions { Flags = GitDiffOptionFlags.IncludeUnmodified });

        diff.FindSimilar(new GitDiffFindOptions { Flags = GitDiffFindFlags.FindRenames | GitDiffFindFlags.FindCopies });

        // Expected: sixserving.txt is copied to ikeepsix.txt (title added, over 80% match); sevencities.txt is
        // unchanged; sixserving.txt has an indentation change; songofseven.txt is rewritten (under 20% match,
        // so it is split).
        Assert.Equal(4, diff.Count);

        var patch = diff.GetPatch(0)!;
        Assert.Equal(GitDeltaType.Copied, patch.Delta.Status);
        Assert.Equal(expected, patch.ToText());

        Assert.Equal(GitDeltaType.Unmodified, diff[1].Status);
        Assert.Equal(GitDeltaType.Modified, diff[2].Status);
        Assert.Equal(GitDeltaType.Modified, diff[3].Status);
    }

    [Fact]
    public void FileExchange()
    {
        var repo = this.Repository!;

        byte[] c1 = this.ReadFile("untimely.txt");
        byte[] c2 = this.ReadFile("songof7cities.txt");
        this.WriteFile("songof7cities.txt", c1);
        this.WriteFile("untimely.txt", c2);

        var tree = this.HeadTree();
        var index = repo.Index;
        index.ReadTree(tree);
        index.AddByPath("songof7cities.txt");
        index.AddByPath("untimely.txt");

        var diff = GitDiff.TreeToIndex(repo, tree, index, new GitDiffOptions());
        AssertCounts(ForEach(diff), 2, modified: 2);

        diff.FindSimilar(new GitDiffFindOptions { Flags = GitDiffFindFlags.FindAll });
        AssertCounts(ForEach(diff), 2, renamed: 2);
    }

    [Fact]
    public void FileExchangeThree()
    {
        var repo = this.Repository!;

        byte[] c1 = this.ReadFile("untimely.txt");
        byte[] c2 = this.ReadFile("songof7cities.txt");
        byte[] c3 = this.ReadFile("ikeepsix.txt");
        this.WriteFile("ikeepsix.txt", c1);
        this.WriteFile("untimely.txt", c2);
        this.WriteFile("songof7cities.txt", c3);

        var tree = this.HeadTree();
        var index = repo.Index;
        index.ReadTree(tree);
        index.AddByPath("songof7cities.txt");
        index.AddByPath("untimely.txt");
        index.AddByPath("ikeepsix.txt");

        var diff = GitDiff.TreeToIndex(repo, tree, index, new GitDiffOptions());
        AssertCounts(ForEach(diff), 3, modified: 3);

        diff.FindSimilar(new GitDiffFindOptions { Flags = GitDiffFindFlags.FindAll });
        AssertCounts(ForEach(diff), 3, renamed: 3);
    }

    [Fact]
    public void FilePartialExchange()
    {
        var repo = this.Repository!;

        this.WriteFile("songof7cities.txt", this.ReadFile("untimely.txt"));
        this.WriteFile("untimely.txt", string.Concat(Enumerable.Repeat("this is not the content you are looking for\n", 100)));

        var tree = this.HeadTree();
        var index = repo.Index;
        index.ReadTree(tree);
        index.AddByPath("songof7cities.txt");
        index.AddByPath("untimely.txt");

        var diff = GitDiff.TreeToIndex(repo, tree, index, new GitDiffOptions());
        AssertCounts(ForEach(diff), 2, modified: 2);

        diff.FindSimilar(new GitDiffFindOptions { Flags = GitDiffFindFlags.FindAll });
        AssertCounts(ForEach(diff), 3, renamed: 1, added: 1, deleted: 1);
    }

    [Fact]
    public void RenameAndCopyFromSameSource()
    {
        var repo = this.Repository!;

        // The first 2/3 of the file ends up in one new place, and the second 2/3 in another
        byte[] content = this.ReadFile("songof7cities.txt");
        this.WriteFile("song_a.txt", content[..(content.Length * 2 / 3)]);
        this.WriteFile("song_b.txt", content[(content.Length / 3)..]);

        var tree = this.HeadTree();
        var index = repo.Index;
        index.ReadTree(tree);
        index.AddByPath("song_a.txt");
        index.AddByPath("song_b.txt");

        var diff = GitDiff.TreeToIndex(repo, tree, index, new GitDiffOptions { Flags = GitDiffOptionFlags.IncludeUnmodified });
        AssertCounts(ForEach(diff), 6, added: 2, unmodified: 4);

        diff.FindSimilar(new GitDiffFindOptions { Flags = GitDiffFindFlags.FindAll });
        AssertCounts(ForEach(diff), 6, copied: 2, unmodified: 4);
    }

    [Fact]
    public void FromDeletedToSplit()
    {
        var repo = this.Repository!;

        // The old file is missing, and the new file is actually the old file renamed
        this.WriteFile("untimely.txt", this.ReadFile("songof7cities.txt"));

        var tree = this.HeadTree();
        var index = repo.Index;
        index.ReadTree(tree);
        index.RemoveByPath("songof7cities.txt");
        index.AddByPath("untimely.txt");

        var diff = GitDiff.TreeToIndex(repo, tree, index, new GitDiffOptions { Flags = GitDiffOptionFlags.IncludeUnmodified });
        AssertCounts(ForEach(diff), 4, deleted: 1, modified: 1, unmodified: 2);

        diff.FindSimilar(new GitDiffFindOptions { Flags = GitDiffFindFlags.FindAll });
        AssertCounts(ForEach(diff), 4, deleted: 1, renamed: 1, unmodified: 2);
    }

    [Fact]
    public void RejectedMatchCanMatchOthers()
    {
        var repo = this.Repository!;

        repo.References.Lookup(Constants.GitHeadFile).SetTarget("refs/heads/renames_similar");
        this.ForceCheckoutHead();
        var index = repo.Index;

        string one = Encoding.UTF8.GetString(this.ReadFile("Class1.cs"));
        string two = Encoding.UTF8.GetString(this.ReadFile("Class2.cs"));

        File.Delete(this.Sandboxed("Class1.cs"));
        File.Delete(this.Sandboxed("Class2.cs"));

        index.RemoveByPath("Class1.cs");
        index.RemoveByPath("Class2.cs");

        int position = one.IndexOf("Class1", StringComparison.Ordinal);
        Assert.True(position >= 0);
        one = string.Concat(one.AsSpan(0, position + 5), "A", one.AsSpan(position + 6));

        position = two.IndexOf("Class2", StringComparison.Ordinal);
        Assert.True(position >= 0);
        two = string.Concat(two.AsSpan(0, position + 5), "B", two.AsSpan(position + 6));

        this.WriteFile("ClassA.cs", Encoding.UTF8.GetBytes(one));
        this.WriteFile("ClassB.cs", Encoding.UTF8.GetBytes(two));

        index.AddByPath("ClassA.cs");
        index.AddByPath("ClassB.cs");
        index.Write();

        var diff = GitDiff.TreeToIndex(repo, this.HeadTree(), index, new GitDiffOptions());
        diff.FindSimilar(new GitDiffFindOptions { Flags = GitDiffFindFlags.FindRenames });

        AssertDeltas(diff, [GitDeltaType.Renamed, GitDeltaType.Renamed], ["Class1.cs", "Class2.cs"], ["ClassA.cs", "ClassB.cs"]);
    }

    private void WriteSimilarityFileTwo(string filename, int bLines)
    {
        var contents = new StringBuilder();

        for (int i = 0; i < bLines; i++)
        {
            contents.Append($"{i + 1:D2} - bbbbb\r\n");
        }

        for (int i = bLines; i < 50; i++)
        {
            contents.Append($"{i + 1:D2} - aaaaa{(i == 49 ? "" : "\r\n")}");
        }

        this.WriteFile(filename, contents.ToString());
    }

    [Fact]
    public void RejectedMatchCanMatchOthersTwo()
    {
        var repo = this.Repository!;

        repo.References.Lookup(Constants.GitHeadFile).SetTarget("refs/heads/renames_similar_two");
        this.ForceCheckoutHead();
        var index = repo.Index;

        File.Delete(this.Sandboxed("a.txt"));
        File.Delete(this.Sandboxed("b.txt"));

        index.RemoveByPath("a.txt");
        index.RemoveByPath("b.txt");

        this.WriteSimilarityFileTwo("c.txt", 7);
        this.WriteSimilarityFileTwo("d.txt", 8);

        index.AddByPath("c.txt");
        index.AddByPath("d.txt");
        index.Write();

        var diff = GitDiff.TreeToIndex(repo, this.HeadTree(), index, new GitDiffOptions());
        diff.FindSimilar(new GitDiffFindOptions { Flags = GitDiffFindFlags.FindRenames });

        int count = AssertDeltas(diff, [GitDeltaType.Renamed, GitDeltaType.Renamed], ["a.txt", "b.txt"], ["c.txt", "d.txt"]);
        Assert.True(count > 0);
    }

    [Fact]
    public void RejectedMatchCanMatchOthersThree()
    {
        var repo = this.Repository!;

        repo.References.Lookup(Constants.GitHeadFile).SetTarget("refs/heads/renames_similar_two");
        this.ForceCheckoutHead();
        var index = repo.Index;

        File.Delete(this.Sandboxed("a.txt"));

        index.RemoveByPath("a.txt");

        this.WriteSimilarityFileTwo("0001.txt", 7);
        this.WriteSimilarityFileTwo("0002.txt", 0);

        index.AddByPath("0001.txt");
        index.AddByPath("0002.txt");
        index.Write();

        var diff = GitDiff.TreeToIndex(repo, this.HeadTree(), index, new GitDiffOptions());
        diff.FindSimilar(new GitDiffFindOptions { Flags = GitDiffFindFlags.FindRenames });

        // Both can't be renames from a.txt
        int count = AssertDeltas(diff, [GitDeltaType.Added, GitDeltaType.Renamed], ["0001.txt", "a.txt"], ["0001.txt", "0002.txt"]);
        Assert.Equal(2, count);
    }

    [Fact]
    public void CanRenameFromRewrite()
    {
        var repo = this.Repository!;
        var index = repo.Index;

        File.Move(this.Sandboxed("songof7cities.txt"), this.Sandboxed("this-is-a-rename.txt"));
        File.Move(this.Sandboxed("ikeepsix.txt"), this.Sandboxed("songof7cities.txt"));

        index.RemoveByPath("ikeepsix.txt");
        index.AddByPath("songof7cities.txt");
        index.AddByPath("this-is-a-rename.txt");
        index.Write();

        var diff = GitDiff.TreeToIndex(repo, this.HeadTree(), index, new GitDiffOptions());
        diff.FindSimilar(new GitDiffFindOptions
        {
            Flags = GitDiffFindFlags.FindAndBreakRewrites | GitDiffFindFlags.FindRewrites | GitDiffFindFlags.FindRenamesFromRewrites
        });

        int count = AssertDeltas(
            diff,
            [GitDeltaType.Renamed, GitDeltaType.Renamed],
            ["ikeepsix.txt", "songof7cities.txt"],
            ["songof7cities.txt", "this-is-a-rename.txt"]);
        Assert.Equal(2, count);
    }

    [Fact]
    public void CaseChangesAreSplit()
    {
        var repo = this.Repository!;
        var index = repo.Index;
        var tree = this.HeadTree();

        File.Move(this.Sandboxed("ikeepsix.txt"), this.Sandboxed("IKEEPSIX.txt"));

        index.RemoveByPath("ikeepsix.txt");
        index.AddByPath("IKEEPSIX.txt");
        index.Write();

        var diff = GitDiff.TreeToIndex(repo, tree, index);
        AssertCounts(ForEach(diff), 2, deleted: 1, added: 1);

        diff.FindSimilar(new GitDiffFindOptions { Flags = GitDiffFindFlags.FindAll });
        AssertCounts(ForEach(diff), 1, renamed: 1);
    }

    [Fact]
    public void UnmodifiedCanBeRenamed()
    {
        var repo = this.Repository!;
        var index = repo.Index;
        var tree = this.HeadTree();

        File.Move(this.Sandboxed("ikeepsix.txt"), this.Sandboxed("ikeepsix2.txt"));

        index.RemoveByPath("ikeepsix.txt");
        index.AddByPath("ikeepsix2.txt");
        index.Write();

        var diff = GitDiff.TreeToIndex(repo, tree, index, new GitDiffOptions());
        AssertCounts(ForEach(diff), 2, deleted: 1, added: 1);

        diff.FindSimilar(new GitDiffFindOptions { Flags = GitDiffFindFlags.FindAll });
        AssertCounts(ForEach(diff), 1, renamed: 1);
        AssertCounts(ForEach(diff), 1, renamed: 1);
    }

    [Fact]
    public void RewriteOnSingleFile()
    {
        var repo = this.Repository!;

        this.WriteFile("ikeepsix.txt", string.Concat(Enumerable.Repeat("This is enough content for the file to be rewritten.\n", 16)));

        var diff = GitDiff.IndexToWorkDir(repo, repo.Index, new GitDiffOptions { Flags = GitDiffOptionFlags.IncludeUntracked });
        diff.FindSimilar(new GitDiffFindOptions
        {
            Flags = GitDiffFindFlags.FindForUntracked | GitDiffFindFlags.FindAndBreakRewrites | GitDiffFindFlags.FindRenamesFromRewrites
        });

        AssertCounts(ForEach(diff), 2, deleted: 1, untracked: 1);
    }

    [Fact]
    public void CanFindCopyToSplit()
    {
        var repo = this.Repository!;

        this.WriteFile("untimely.txt", this.ReadFile("songof7cities.txt"));

        var tree = this.HeadTree();
        var index = repo.Index;
        index.ReadTree(tree);
        index.AddByPath("untimely.txt");

        var diff = GitDiff.TreeToIndex(repo, tree, index, new GitDiffOptions { Flags = GitDiffOptionFlags.IncludeUnmodified });
        AssertCounts(ForEach(diff), 4, modified: 1, unmodified: 3);

        diff.FindSimilar(new GitDiffFindOptions { Flags = GitDiffFindFlags.FindAll });
        AssertCounts(ForEach(diff), 5, deleted: 1, copied: 1, unmodified: 3);
    }

    [Fact]
    public void CanDeleteUnmodifiedDeltas()
    {
        var repo = this.Repository!;

        this.WriteFile("untimely.txt", this.ReadFile("songof7cities.txt"));

        var tree = this.HeadTree();
        var index = repo.Index;
        index.ReadTree(tree);
        index.AddByPath("untimely.txt");

        var diff = GitDiff.TreeToIndex(repo, tree, index, new GitDiffOptions { Flags = GitDiffOptionFlags.IncludeUnmodified });
        AssertCounts(ForEach(diff), 4, modified: 1, unmodified: 3);

        diff.FindSimilar(new GitDiffFindOptions { Flags = GitDiffFindFlags.FindAll | GitDiffFindFlags.RemoveUnmodified });
        AssertCounts(ForEach(diff), 2, deleted: 1, copied: 1);
    }

    [Fact]
    public void CanDeleteUnmodifiedDeltasIncludingSubmodule()
    {
        // Not the renames repository
        this.CleanupSandbox();
        this.InitSandbox(nameof(DiffRenameTests), null, "submodules");

        var repo = this.Repository!;
        repo.Config.Set("core.autocrlf", false);

        var tree = this.HeadTree();
        var index = repo.Index;
        index.ReadTree(tree);

        var diff = GitDiff.TreeToIndex(repo, tree, index, new GitDiffOptions { Flags = GitDiffOptionFlags.IncludeUnmodified });
        AssertCounts(ForEach(diff), 5, unmodified: 5);

        diff.FindSimilar(new GitDiffFindOptions { Flags = GitDiffFindFlags.FindAll | GitDiffFindFlags.RemoveUnmodified });
        AssertCounts(ForEach(diff), 0);
    }

    [Fact]
    public void MatchesConfigBehavior()
    {
        var repo = this.Repository!;
        var tree0 = this.Tree(InitialCommit);
        var tree1 = this.Tree(CopyRenameCommit);
        var tree2 = this.Tree(RewriteCopyCommit);

        var diffOptions = new GitDiffOptions { Flags = GitDiffOptionFlags.IncludeUnmodified };
        var findOptions = new GitDiffFindOptions { Flags = GitDiffFindFlags.FindByConfig };

        // diff.renames = false: no rename detection
        repo.Config.Set("diff.renames", false);
        var diff = GitDiff.TreeToTree(repo, tree0, tree1, diffOptions);
        diff.FindSimilar(findOptions);
        AssertCounts(ForEach(diff), 4, unmodified: 1, added: 2, deleted: 1);

        // diff.renames = true: like -M
        repo.Config.Set("diff.renames", true);
        diff = GitDiff.TreeToTree(repo, tree0, tree1, diffOptions);
        diff.FindSimilar(findOptions);
        AssertCounts(ForEach(diff), 3, unmodified: 1, added: 1, renamed: 1);

        // diff.renames = copies: like -M -C
        repo.Config.Set("diff.renames", "copies");
        diff = GitDiff.TreeToTree(repo, tree1, tree2, diffOptions);
        diff.FindSimilar(findOptions);
        AssertCounts(ForEach(diff), 4, unmodified: 1, modified: 2, copied: 1);

        // Null options are the same as the find-by-config options
        diff = GitDiff.TreeToTree(repo, tree1, tree2, diffOptions);
        diff.FindSimilar(null);
        AssertCounts(ForEach(diff), 4, unmodified: 1, modified: 2, copied: 1);
    }

    [Fact]
    public void CanOverrideThresholdsWhenObeyingConfig()
    {
        var repo = this.Repository!;
        var tree1 = this.Tree(CopyRenameCommit);
        var tree2 = this.Tree(RewriteCopyCommit);

        var diffOptions = new GitDiffOptions { Flags = GitDiffOptionFlags.IncludeUnmodified };
        var findOptions = new GitDiffFindOptions { Flags = GitDiffFindFlags.FindByConfig };

        repo.Config.Set("diff.renames", "copies");

        // A copy threshold of 96%: ikeepsix.txt is created
        findOptions.CopyThreshold = 96;
        var diff = GitDiff.TreeToTree(repo, tree1, tree2, diffOptions);
        diff.FindSimilar(findOptions);
        AssertCounts(ForEach(diff), 4, unmodified: 1, modified: 2, added: 1);

        // A copy threshold of 20%: sixserving.txt => ikeepsix.txt
        findOptions.CopyThreshold = 20;
        diff = GitDiff.TreeToTree(repo, tree1, tree2, diffOptions);
        diff.FindSimilar(findOptions);
        AssertCounts(ForEach(diff), 4, unmodified: 1, modified: 2, copied: 1);
    }

    [Fact]
    public void ByConfigDoesntMessWithWhitespaceSettings()
    {
        var repo = this.Repository!;
        var tree1 = this.Tree(RewriteCopyCommit);
        var tree2 = this.Tree(RenameModificationCommit);

        var diffOptions = new GitDiffOptions { Flags = GitDiffOptionFlags.IncludeUnmodified };

        repo.Config.Set("diff.renames", "copies");

        // Whitespace not ignored: a change in sixserving.txt is found
        var findOptions = new GitDiffFindOptions { Flags = GitDiffFindFlags.FindByConfig | GitDiffFindFlags.DontIgnoreWhitespace };
        var diff = GitDiff.TreeToTree(repo, tree1, tree2, diffOptions);
        diff.FindSimilar(findOptions);
        AssertCounts(ForEach(diff), 5, modified: 2, renamed: 1, deleted: 1, added: 1);
    }

    private void ExpectFilesRenamed(string one, string two, GitDiffFindFlags whitespaceFlags)
    {
        var repo = this.Repository!;
        var index = repo.Index;

        this.WriteFile("ikeepsix.txt", one);
        index.AddByPath("ikeepsix.txt");

        File.Delete(this.Sandboxed("ikeepsix.txt"));
        this.WriteFile("ikeepsix2.txt", two);

        var diff = GitDiff.IndexToWorkDir(repo, index, new GitDiffOptions { Flags = GitDiffOptionFlags.IncludeUntracked });
        diff.FindSimilar(new GitDiffFindOptions
        {
            Flags = GitDiffFindFlags.FindForUntracked
                | GitDiffFindFlags.FindAndBreakRewrites
                | GitDiffFindFlags.FindRenamesFromRewrites
                | whitespaceFlags
        });

        AssertCounts(ForEach(diff), 1, renamed: 1);
    }

    [Fact]
    public void EmptyFilesRenamed()
    {
        // Empty files are identical, whether or not whitespace is ignored
        this.ExpectFilesRenamed("", "", GitDiffFindFlags.DontIgnoreWhitespace);
        this.ExpectFilesRenamed("", "", GitDiffFindFlags.IgnoreWhitespace);
    }

    [Fact]
    public void BlankFilesRenamedWhenIgnoringWhitespace()
    {
        this.ExpectFilesRenamed("", "\n\n", GitDiffFindFlags.IgnoreWhitespace);
        this.ExpectFilesRenamed("", "\r\n\r\n", GitDiffFindFlags.IgnoreWhitespace);
        this.ExpectFilesRenamed("\r\n\r\n", "\n\n\n", GitDiffFindFlags.IgnoreWhitespace);

        this.ExpectFilesRenamed("    ", "\n\n", GitDiffFindFlags.IgnoreWhitespace);
        this.ExpectFilesRenamed("   \n   \n", "\n\n", GitDiffFindFlags.IgnoreWhitespace);
    }

    private void ExpectFilesNotRenamed(string one, string two, GitDiffFindFlags whitespaceFlags)
    {
        var repo = this.Repository!;
        var index = repo.Index;

        this.WriteFile("ikeepsix.txt", one);
        index.AddByPath("ikeepsix.txt");

        File.Delete(this.Sandboxed("ikeepsix.txt"));
        this.WriteFile("ikeepsix2.txt", two);

        var diff = GitDiff.IndexToWorkDir(repo, index, new GitDiffOptions { Flags = GitDiffOptionFlags.IncludeUntracked });
        diff.FindSimilar(new GitDiffFindOptions { Flags = GitDiffFindFlags.FindForUntracked | whitespaceFlags });

        AssertCounts(ForEach(diff), 2, deleted: 1, untracked: 1);
    }

    [Fact]
    public void BlankFilesNotRenamedWhenNotIgnoringWhitespace()
    {
        this.ExpectFilesNotRenamed("", "\r\n\r\n\r\n", GitDiffFindFlags.DontIgnoreWhitespace);
        this.ExpectFilesNotRenamed("", "\n\n\n\n", GitDiffFindFlags.DontIgnoreWhitespace);
        this.ExpectFilesNotRenamed("\n\n\n\n", "\r\n\r\n\r\n", GitDiffFindFlags.DontIgnoreWhitespace);
    }

    [Fact]
    public void Identical()
    {
        // 100% renames and copies print the right patch:
        // git diff --find-copies-harder -M100 -B100 31e47d8c 2bc7f351
        const string expected =
            "diff --git a/serving.txt b/sixserving.txt\n"
            + "similarity index 100%\n"
            + "rename from serving.txt\n"
            + "rename to sixserving.txt\n"
            + "diff --git a/sevencities.txt b/songofseven.txt\n"
            + "similarity index 100%\n"
            + "copy from sevencities.txt\n"
            + "copy to songofseven.txt\n";

        var diff = GitDiff.TreeToTree(
            this.Repository!,
            this.Tree(InitialCommit),
            this.Tree(CopyRenameCommit),
            new GitDiffOptions { Flags = GitDiffOptionFlags.IncludeUnmodified });

        diff.FindSimilar(new GitDiffFindOptions { Flags = GitDiffFindFlags.FindCopiesFromUnmodified | GitDiffFindFlags.ExactMatchOnly });

        Assert.Equal(expected, diff.ToText());
    }

    [Fact]
    public void RewriteAndDelete()
    {
        const string expected =
            "diff --git a/ikeepsix.txt b/ikeepsix.txt\n"
            + "deleted file mode 100644\n"
            + "index eaf4a3e..0000000\n"
            + "--- a/ikeepsix.txt\n"
            + "+++ /dev/null\n"
            + "@@ -1,27 +0,0 @@\n"
            + "-I Keep Six Honest Serving-Men\n"
            + "-=============================\n"
            + "-\n"
            + "-She sends'em abroad on her own affairs,\n"
            + "- From the second she opens her eyes—\n"
            + "-One million Hows, two million Wheres,\n"
            + "-And seven million Whys!\n"
            + "-\n"
            + "-I let them rest from nine till five,\n"
            + "- For I am busy then,\n"
            + "-As well as breakfast, lunch, and tea,\n"
            + "- For they are hungry men.\n"
            + "-But different folk have different views;\n"
            + "-I know a person small—\n"
            + "-She keeps ten million serving-men,\n"
            + "-Who get no rest at all!\n"
            + "-\n"
            + "-  -- Rudyard Kipling\n"
            + "-\n"
            + "-I KEEP six honest serving-men\n"
            + "- (They taught me all I knew);\n"
            + "-Their names are What and Why and When\n"
            + "- And How and Where and Who.\n"
            + "-I send them over land and sea,\n"
            + "- I send them east and west;\n"
            + "-But after they have worked for me,\n"
            + "- I give them all a rest.\n"
            + "diff --git a/songof7cities.txt b/songof7cities.txt\n"
            + "index 4210ffd..95ceb12 100644\n"
            + "--- a/songof7cities.txt\n"
            + "+++ b/songof7cities.txt\n"
            + "@@ -1,45 +1,45 @@\n"
            + "-The Song of Seven Cities\n"
            + "+THE SONG OF SEVEN CITIES\n"
            + " ------------------------\n"
            + " \n"
            + "-I WAS Lord of Cities very sumptuously builded.\n"
            + "-Seven roaring Cities paid me tribute from afar.\n"
            + "-Ivory their outposts were--the guardrooms of them gilded,\n"
            + "-And garrisoned with Amazons invincible in war.\n"
            + "-\n"
            + "-All the world went softly when it walked before my Cities--\n"
            + "-Neither King nor Army vexed my peoples at their toil,\n"
            + "-Never horse nor chariot irked or overbore my Cities,\n"
            + "-Never Mob nor Ruler questioned whence they drew their spoil.\n"
            + "-\n"
            + "-Banded, mailed and arrogant from sunrise unto sunset;\n"
            + "-Singing while they sacked it, they possessed the land at large.\n"
            + "-Yet when men would rob them, they resisted, they made onset\n"
            + "-And pierced the smoke of battle with a thousand-sabred charge.\n"
            + "-\n"
            + "-So they warred and trafficked only yesterday, my Cities.\n"
            + "-To-day there is no mark or mound of where my Cities stood.\n"
            + "-For the River rose at midnight and it washed away my Cities.\n"
            + "-They are evened with Atlantis and the towns before the Flood.\n"
            + "-\n"
            + "-Rain on rain-gorged channels raised the water-levels round them,\n"
            + "-Freshet backed on freshet swelled and swept their world from sight,\n"
            + "-Till the emboldened floods linked arms and, flashing forward, drowned them--\n"
            + "-Drowned my Seven Cities and their peoples in one night!\n"
            + "-\n"
            + "-Low among the alders lie their derelict foundations,\n"
            + "-The beams wherein they trusted and the plinths whereon they built--\n"
            + "-My rulers and their treasure and their unborn populations,\n"
            + "-Dead, destroyed, aborted, and defiled with mud and silt!\n"
            + "-\n"
            + "-The Daughters of the Palace whom they cherished in my Cities,\n"
            + "-My silver-tongued Princesses, and the promise of their May--\n"
            + "-Their bridegrooms of the June-tide--all have perished in my Cities,\n"
            + "-With the harsh envenomed virgins that can neither love nor play.\n"
            + "-\n"
            + "-I was Lord of Cities--I will build anew my Cities,\n"
            + "-Seven, set on rocks, above the wrath of any flood.\n"
            + "-Nor will I rest from search till I have filled anew my Cities\n"
            + "-With peoples undefeated of the dark, enduring blood.\n"
            + "+I WAS LORD OF CITIES VERY SUMPTUOUSLY BUILDED.\n"
            + "+SEVEN ROARING CITIES PAID ME TRIBUTE FROM AFAR.\n"
            + "+IVORY THEIR OUTPOSTS WERE--THE GUARDROOMS OF THEM GILDED,\n"
            + "+AND GARRISONED WITH AMAZONS INVINCIBLE IN WAR.\n"
            + "+\n"
            + "+ALL THE WORLD WENT SOFTLY WHEN IT WALKED BEFORE MY CITIES--\n"
            + "+NEITHER KING NOR ARMY VEXED MY PEOPLES AT THEIR TOIL,\n"
            + "+NEVER HORSE NOR CHARIOT IRKED OR OVERBORE MY CITIES,\n"
            + "+NEVER MOB NOR RULER QUESTIONED WHENCE THEY DREW THEIR SPOIL.\n"
            + "+\n"
            + "+BANDED, MAILED AND ARROGANT FROM SUNRISE UNTO SUNSET;\n"
            + "+SINGING WHILE THEY SACKED IT, THEY POSSESSED THE LAND AT LARGE.\n"
            + "+YET WHEN MEN WOULD ROB THEM, THEY RESISTED, THEY MADE ONSET\n"
            + "+AND PIERCED THE SMOKE OF BATTLE WITH A THOUSAND-SABRED CHARGE.\n"
            + "+\n"
            + "+SO THEY WARRED AND TRAFFICKED ONLY YESTERDAY, MY CITIES.\n"
            + "+TO-DAY THERE IS NO MARK OR MOUND OF WHERE MY CITIES STOOD.\n"
            + "+FOR THE RIVER ROSE AT MIDNIGHT AND IT WASHED AWAY MY CITIES.\n"
            + "+THEY ARE EVENED WITH ATLANTIS AND THE TOWNS BEFORE THE FLOOD.\n"
            + "+\n"
            + "+RAIN ON RAIN-GORGED CHANNELS RAISED THE WATER-LEVELS ROUND THEM,\n"
            + "+FRESHET BACKED ON FRESHET SWELLED AND SWEPT THEIR WORLD FROM SIGHT,\n"
            + "+TILL THE EMBOLDENED FLOODS LINKED ARMS AND, FLASHING FORWARD, DROWNED THEM--\n"
            + "+DROWNED MY SEVEN CITIES AND THEIR PEOPLES IN ONE NIGHT!\n"
            + "+\n"
            + "+LOW AMONG THE ALDERS LIE THEIR DERELICT FOUNDATIONS,\n"
            + "+THE BEAMS WHEREIN THEY TRUSTED AND THE PLINTHS WHEREON THEY BUILT--\n"
            + "+MY RULERS AND THEIR TREASURE AND THEIR UNBORN POPULATIONS,\n"
            + "+DEAD, DESTROYED, ABORTED, AND DEFILED WITH MUD AND SILT!\n"
            + "+\n"
            + "+THE DAUGHTERS OF THE PALACE WHOM THEY CHERISHED IN MY CITIES,\n"
            + "+MY SILVER-TONGUED PRINCESSES, AND THE PROMISE OF THEIR MAY--\n"
            + "+THEIR BRIDEGROOMS OF THE JUNE-TIDE--ALL HAVE PERISHED IN MY CITIES,\n"
            + "+WITH THE HARSH ENVENOMED VIRGINS THAT CAN NEITHER LOVE NOR PLAY.\n"
            + "+\n"
            + "+I WAS LORD OF CITIES--I WILL BUILD ANEW MY CITIES,\n"
            + "+SEVEN, SET ON ROCKS, ABOVE THE WRATH OF ANY FLOOD.\n"
            + "+NOR WILL I REST FROM SEARCH TILL I HAVE FILLED ANEW MY CITIES\n"
            + "+WITH PEOPLES UNDEFEATED OF THE DARK, ENDURING BLOOD.\n"
            + " \n"
            + " To the sound of trumpets shall their seed restore my Cities\n"
            + " Wealthy and well-weaponed, that once more may I behold\n";

        var diff = GitDiff.TreeToTree(this.Repository!, this.Tree(RenameModificationCommit), this.Tree(RewriteDeleteCommit));
        diff.FindSimilar(new GitDiffFindOptions { Flags = GitDiffFindFlags.FindRenamesFromRewrites });

        Assert.Equal(expected, diff.ToText());
    }

    [Fact]
    public void DeleteAndRename()
    {
        const string expected =
            "diff --git a/sixserving.txt b/sixserving.txt\n"
            + "deleted file mode 100644\n"
            + "index f90d4fc..0000000\n"
            + "--- a/sixserving.txt\n"
            + "+++ /dev/null\n"
            + "@@ -1,25 +0,0 @@\n"
            + "-I  KEEP  six  honest  serving-men\n"
            + "-  (They  taught  me  all  I  knew);\n"
            + "-Their  names  are  What  and  Why  and  When\n"
            + "-  And  How  and  Where  and  Who.\n"
            + "-I  send  them  over  land  and  sea,\n"
            + "-  I  send  them  east  and  west;\n"
            + "-But  after  they  have  worked  for  me,\n"
            + "-  I  give  them  all  a  rest.\n"
            + "-\n"
            + "-I  let  them  rest  from  nine  till  five,\n"
            + "-  For  I  am  busy  then,\n"
            + "-As  well  as  breakfast,  lunch,  and  tea,\n"
            + "-  For  they  are  hungry  men.\n"
            + "-But  different  folk  have  different  views;\n"
            + "-I  know  a  person  small—\n"
            + "-She  keeps  ten  million  serving-men,\n"
            + "-Who  get  no  rest  at  all!\n"
            + "-\n"
            + "-She  sends'em  abroad  on  her  own  affairs,\n"
            + "-  From  the  second  she  opens  her  eyes—\n"
            + "-One  million  Hows,  two  million  Wheres,\n"
            + "-And  seven  million  Whys!\n"
            + "-\n"
            + "-    --  Rudyard  Kipling\n"
            + "-\n"
            + "diff --git a/songof7cities.txt b/sixserving.txt\n"
            + "similarity index 100%\n"
            + "rename from songof7cities.txt\n"
            + "rename to sixserving.txt\n";

        var diff = GitDiff.TreeToTree(this.Repository!, this.Tree(RenameModificationCommit), this.Tree(DeleteRenameCommit));
        diff.FindSimilar(new GitDiffFindOptions { Flags = GitDiffFindFlags.FindRenamesFromRewrites });

        Assert.Equal(expected, diff.ToText());
    }

    /// <summary>
    /// The break_rewrite branch has a test case from a real-world scenario: two commits on top of the initial
    /// commit. The base commit clears out the files of the initial commit and adds four files (AAA, BBB, CCC,
    /// and DDD identical to BBB), and a commit that deletes CCC and slightly changes AAA, BBB and DDD.
    /// Rewriting the deltas resolved the BBB &lt;-&gt; DDD moves, but then left BBB as a rename target for the
    /// deleted CCC, which (with BBB's split flag cleared) failed an assertion.
    /// </summary>
    [Fact]
    public void BreakRewrite()
    {
        var diff = GitDiff.TreeToTree(this.Repository!, this.Tree(BreakRewriteBaseCommit), this.Tree(BreakRewriteCommit));

        diff.FindSimilar(new GitDiffFindOptions
        {
            Flags = GitDiffFindFlags.FindRenames
                | GitDiffFindFlags.FindCopies
                | GitDiffFindFlags.BreakRewrites
                | GitDiffFindFlags.BreakRewritesForRenamesOnly
        });
    }
}
