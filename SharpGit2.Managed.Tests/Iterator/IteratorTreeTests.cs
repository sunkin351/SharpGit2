using SharpGit2.Managed.Internal;
using SharpGit2.Managed.Tree;

using static SharpGit2.Managed.Tests.Iterator.IteratorAssert;

namespace SharpGit2.Managed.Tests.Iterator;

/// <summary>
/// Tests of the tree iterator.
/// </summary>
public class IteratorTreeTests : SharpGit2RepositoryTestBase
{
    private const string BlobSha = "d44e18fb93b7107b5cd1b95d601591d77869a1b6";

    private GitRepository Sandbox(string fixture)
    {
        this.InitSandbox(nameof(IteratorTreeTests), null, fixture);
        return this.Repository;
    }

    private static GitTree ResolveToTree(GitRepository repo, string spec)
    {
        return (GitTree)repo.RevParseSingle(spec)!.Peel(GitObjectType.Tree);
    }

    private void TreeIteratorTest(string sandbox, string treeish, string? start, string? end, int expectedCount, string[]? expectedValues)
    {
        var repo = this.Sandbox(sandbox);
        var i = GitIterator.ForTree(ResolveToTree(repo, treeish), Options(GitIteratorFlags.DontIgnoreCase, start, end));

        int count = 0;

        while (i.Advance(out var entry))
        {
            if (expectedValues != null)
            {
                Assert.Equal(expectedValues[count], entry.Path);
            }

            count++;
        }

        Assert.Equal(expectedCount, count);

        // After a reset
        i.Reset();
        int countPostReset = 0;

        while (i.Advance(out var entry))
        {
            if (expectedValues != null)
            {
                Assert.Equal(expectedValues[countPostReset], entry.Path);
            }

            countPostReset++;
        }

        Assert.Equal(count, countPostReset);
    }

    // git ls-tree -r --name-only 605812a
    private static readonly string[] ExpectedTree0 =
    [
        ".gitattributes", "attr0", "attr1", "attr2", "attr3", "binfile", "macro_test", "root_test1", "root_test2",
        "root_test3", "root_test4.txt", "subdir/.gitattributes", "subdir/abc", "subdir/subdir_test1",
        "subdir/subdir_test2.txt", "subdir2/subdir2_test1"
    ];

    [Fact]
    public void Tree0() => this.TreeIteratorTest("attr", "605812a", null, null, 16, ExpectedTree0);

    // git ls-tree -r --name-only 6bab5c79
    private static readonly string[] ExpectedTree1 =
    [
        ".gitattributes", "attr0", "attr1", "attr2", "attr3", "root_test1", "root_test2", "root_test3",
        "root_test4.txt", "subdir/.gitattributes", "subdir/subdir_test1", "subdir/subdir_test2.txt",
        "subdir2/subdir2_test1"
    ];

    [Fact]
    public void Tree1() => this.TreeIteratorTest("attr", "6bab5c79cd5", null, null, 13, ExpectedTree1);

    // git ls-tree -r --name-only 26a125ee1
    private static readonly string[] ExpectedTree2 =
    [
        "current_file", "file_deleted", "modified_file", "staged_changes", "staged_changes_file_deleted",
        "staged_changes_modified_file", "staged_delete_file_deleted", "staged_delete_modified_file", "subdir.txt",
        "subdir/current_file", "subdir/deleted_file", "subdir/modified_file"
    ];

    [Fact]
    public void Tree2() => this.TreeIteratorTest("status", "26a125ee1", null, null, 12, ExpectedTree2);

    // git ls-tree -r --name-only 0017bd4ab1e
    private static readonly string[] ExpectedTree3 =
    [
        "current_file", "file_deleted", "modified_file", "staged_changes", "staged_changes_file_deleted",
        "staged_changes_modified_file", "staged_delete_file_deleted", "staged_delete_modified_file"
    ];

    [Fact]
    public void Tree3() => this.TreeIteratorTest("status", "0017bd4ab1e", null, null, 8, ExpectedTree3);

    // git ls-tree -r --name-only 24fa9a9fc4e202313e24b648087495441dab432b
    private static readonly string[] ExpectedTree4 =
    [
        "attr0", "attr1", "attr2", "attr3", "binfile", "gitattributes", "macro_bad", "macro_test", "root_test1",
        "root_test2", "root_test3", "root_test4.txt", "sub/abc", "sub/file", "sub/sub/file", "sub/sub/subsub.txt",
        "sub/subdir_test1", "sub/subdir_test2.txt", "subdir/.gitattributes", "subdir/abc", "subdir/subdir_test1",
        "subdir/subdir_test2.txt", "subdir2/subdir2_test1"
    ];

    private const string Tree4Commit = "24fa9a9fc4e202313e24b648087495441dab432b";

    [Fact]
    public void Tree4() => this.TreeIteratorTest("attr", Tree4Commit, null, null, 23, ExpectedTree4);

    [Fact]
    public void Tree4Ranged() => this.TreeIteratorTest("attr", Tree4Commit, "sub", "sub", 11, ExpectedTree4[12..]);

    [Fact]
    public void Ranged0() => this.TreeIteratorTest(
        "attr", Tree4Commit, "git", "root", 7,
        ["gitattributes", "macro_bad", "macro_test", "root_test1", "root_test2", "root_test3", "root_test4.txt"]);

    [Fact]
    public void Ranged1() => this.TreeIteratorTest(
        "attr", Tree4Commit, "sub/subdir_test2.txt", "sub/subdir_test2.txt", 1, ["sub/subdir_test2.txt"]);

    [Fact]
    public void RangeEmpty0() => this.TreeIteratorTest("attr", Tree4Commit, "empty", "empty", 0, null);

    [Fact]
    public void RangeEmpty1() => this.TreeIteratorTest("attr", Tree4Commit, "z_empty_after", null, 0, null);

    [Fact]
    public void RangeEmpty2() => this.TreeIteratorTest("attr", Tree4Commit, null, ".aaa_empty_before", 0, null);

    private static void CheckTreeEntry(GitTreeIterator i, string id, string? parent, string? grandparent, string? greatGrandparent)
    {
        Assert.Equal(id, i.CurrentTreeEntry.ObjectId.ToString());

        Assert.True(i.TryGetCurrent(out _));

        if (parent != null)
        {
            Assert.Equal(parent, i.GetCurrentParentTree(0).ObjectID.ToString());
        }

        if (grandparent != null)
        {
            Assert.Equal(grandparent, i.GetCurrentParentTree(1).ObjectID.ToString());
        }

        if (greatGrandparent != null)
        {
            Assert.Equal(greatGrandparent, i.GetCurrentParentTree(2).ObjectID.ToString());
        }
    }

    [Fact]
    public void SpecialFunctions()
    {
        const string rootId = "ce39a97a7fb1fa90bcf5e711249c1e507476ae0e";

        var repo = this.Sandbox("attr");
        var i = (GitTreeIterator)GitIterator.ForTree(ResolveToTree(repo, Tree4Commit), Options(GitIteratorFlags.DontIgnoreCase));
        int cases = 0;

        while (i.Advance(out var entry))
        {
            switch (entry.Path)
            {
                case "sub/file":
                    cases++;
                    CheckTreeEntry(i, "45b983be36b73c0788dc9cbcb76cbb80fc7bb057", "ecb97df2a174987475ac816e3847fc8e9f6c596b", rootId, null);
                    break;
                case "sub/sub/subsub.txt":
                    cases++;
                    CheckTreeEntry(i, "9e5bdc47d6a80f2be0ea3049ad74231b94609242", "4e49ba8c5b6c32ff28cd9dcb60be34df50fcc485", "ecb97df2a174987475ac816e3847fc8e9f6c596b", rootId);
                    break;
                case "subdir/.gitattributes":
                    cases++;
                    CheckTreeEntry(i, "99eae476896f4907224978b88e5ecaa6c5bb67a9", "9fb40b6675dde60b5697afceae91b66d908c02d9", rootId, null);
                    break;
                case "subdir2/subdir2_test1":
                    cases++;
                    CheckTreeEntry(i, "dccada462d3df8ac6de596fb8c896aba9344f941", "2929de282ce999e95183aedac6451d3384559c4b", rootId, null);
                    break;
            }
        }

        Assert.Equal(4, cases);
    }

    private static void CheckTreeRange(GitRepository repo, string start, string end, bool ignoreCase, int expectedCount)
    {
        var flags = ignoreCase ? GitIteratorFlags.IgnoreCase : GitIteratorFlags.DontIgnoreCase;
        var i = GitIterator.ForTree(repo.GetHeadTree(), Options(flags, start, end));

        int count = 0;

        while (i.Advance(out _))
        {
            count++;
        }

        Assert.True(expectedCount == count, $"{start}..{end} (ignore case: {ignoreCase}): expected {expectedCount}, got {count}");
    }

    [Fact]
    public void RangeIgnoreCase()
    {
        var repo = this.Sandbox("testrepo");

        CheckTreeRange(repo, "B", "C", false, 0);
        CheckTreeRange(repo, "B", "C", true, 1);
        CheckTreeRange(repo, "b", "c", false, 1);
        CheckTreeRange(repo, "b", "c", true, 1);

        CheckTreeRange(repo, "a", "z", false, 3);
        CheckTreeRange(repo, "a", "z", true, 4);
        CheckTreeRange(repo, "A", "Z", false, 1);
        CheckTreeRange(repo, "A", "Z", true, 4);
        CheckTreeRange(repo, "a", "Z", false, 0);
        CheckTreeRange(repo, "a", "Z", true, 4);
        CheckTreeRange(repo, "A", "z", false, 4);
        CheckTreeRange(repo, "A", "z", true, 4);

        CheckTreeRange(repo, "new.txt", "new.txt", true, 1);
        CheckTreeRange(repo, "new.txt", "new.txt", false, 1);
        CheckTreeRange(repo, "README", "README", true, 1);
        CheckTreeRange(repo, "README", "README", false, 1);
    }

    [Fact]
    public void IgnoreCase0()
    {
        var head = this.Sandbox("icase").GetHeadTree();

        // Auto expand with no tree entries
        ExpectItems(GitIterator.ForTree(head, default), 20, null, 20, null);

        // Auto expand with tree entries
        ExpectItems(GitIterator.ForTree(head, Options(GitIteratorFlags.IncludeTrees)), 22, null, 22, null);

        // No auto expand (implies trees included)
        ExpectItems(GitIterator.ForTree(head, Options(GitIteratorFlags.DontAutoExpand)), 12, null, 22, null);
    }

    [Fact]
    public void IgnoreCase1()
    {
        var head = this.Sandbox("icase").GetHeadTree();

        GitIterator Tree(GitIteratorFlags flags, string start, string end) => GitIterator.ForTree(head, Options(flags, start, end));

        const GitIteratorFlags cs = GitIteratorFlags.DontIgnoreCase, ci = GitIteratorFlags.IgnoreCase;

        // Auto expand with no tree entries
        ExpectItems(Tree(cs, "c", "k/D"), 7, null, 7, null);
        ExpectItems(Tree(cs, "k", "k/Z"), 3, null, 3, null);

        // Auto expand with tree entries
        ExpectItems(Tree(cs | GitIteratorFlags.IncludeTrees, "c", "k/Z"), 8, null, 8, null);
        ExpectItems(Tree(cs | GitIteratorFlags.IncludeTrees, "k", "k/Z"), 4, null, 4, null);

        // No auto expand (implies trees included)
        ExpectItems(Tree(cs | GitIteratorFlags.DontAutoExpand, "c", "k/D"), 5, null, 8, null);
        ExpectItems(Tree(cs | GitIteratorFlags.DontAutoExpand, "k", "k/D"), 1, null, 4, null);

        // Auto expand with no tree entries
        ExpectItems(Tree(ci, "c", "k/D"), 13, null, 13, null);
        ExpectItems(Tree(ci, "k", "k/Z"), 5, null, 5, null);

        // Auto expand with tree entries
        ExpectItems(Tree(ci | GitIteratorFlags.IncludeTrees, "c", "k/D"), 14, null, 14, null);
        ExpectItems(Tree(ci | GitIteratorFlags.IncludeTrees, "k", "k/Z"), 6, null, 6, null);

        // No auto expand (implies trees included)
        ExpectItems(Tree(ci | GitIteratorFlags.DontAutoExpand, "c", "k/D"), 9, null, 14, null);
        ExpectItems(Tree(ci | GitIteratorFlags.DontAutoExpand, "k", "k/Z"), 1, null, 6, null);
    }

    [Fact]
    public void IgnoreCase2()
    {
        string[] expectBasic =
        [
            "current_file", "file_deleted", "modified_file", "staged_changes", "staged_changes_file_deleted",
            "staged_changes_modified_file", "staged_delete_file_deleted", "staged_delete_modified_file", "subdir.txt",
            "subdir/current_file", "subdir/deleted_file", "subdir/modified_file"
        ];
        string[] expectTrees =
        [
            "current_file", "file_deleted", "modified_file", "staged_changes", "staged_changes_file_deleted",
            "staged_changes_modified_file", "staged_delete_file_deleted", "staged_delete_modified_file", "subdir.txt",
            "subdir/", "subdir/current_file", "subdir/deleted_file", "subdir/modified_file"
        ];
        string[] expectNoAuto =
        [
            "current_file", "file_deleted", "modified_file", "staged_changes", "staged_changes_file_deleted",
            "staged_changes_modified_file", "staged_delete_file_deleted", "staged_delete_modified_file", "subdir.txt",
            "subdir/"
        ];

        var head = this.Sandbox("status").GetHeadTree();

        ExpectItems(GitIterator.ForTree(head, default), 12, expectBasic, 12, expectBasic);
        ExpectItems(GitIterator.ForTree(head, Options(GitIteratorFlags.IncludeTrees)), 13, expectTrees, 13, expectTrees);
        ExpectItems(GitIterator.ForTree(head, Options(GitIteratorFlags.DontAutoExpand)), 10, expectNoAuto, 13, expectTrees);
    }

    // Test tree entries: "b|name|,t|name|" with the ids
    private static GitObjectID BuildTestTree(GitRepository repo, string format, params GitObjectID[] ids)
    {
        var builder = new GitTree.Builder(repo);
        int idIndex = 0, scan = 0;

        while (scan < format.Length)
        {
            var mode = format[scan++] is 't' or 'T' ? GitFileMode.Tree : GitFileMode.Blob;
            char delimiter = format[scan++];
            int next = format.IndexOf(delimiter, scan);
            string name = format[scan..next];

            for (scan = next; scan < format.Length && (format[scan] == delimiter || format[scan] == ','); ++scan)
            {
            }

            builder.Insert(name, in ids[idIndex++], mode);
        }

        return builder.Write();
    }

    [Fact]
    public void CaseConflicts0()
    {
        string[] expectCs = ["A/1.file", "A/3.file", "a/2.file", "a/4.file"];
        string[] expectCi = ["A/1.file", "a/2.file", "A/3.file", "a/4.file"];
        string[] expectCsTrees = ["A/", "A/1.file", "A/3.file", "a/", "a/2.file", "a/4.file"];
        string[] expectCiTrees = ["A/", "A/1.file", "a/2.file", "A/3.file", "a/4.file"];

        var repo = this.Sandbox("icase");
        var blob = GitObjectID.Parse(BlobSha, GitObjectIDType.SHA1);

        // The paths A/1.file, A/3.file, a/2.file and a/4.file, in that order
        var bigA = BuildTestTree(repo, "b|1.file|,b|3.file|", blob, blob);
        var littleA = BuildTestTree(repo, "b|2.file|,b|4.file|", blob, blob);
        var treeId = BuildTestTree(repo, "t|A|,t|a|", bigA, littleA);
        var tree = repo.Objects.LookupTree(in treeId);

        ExpectItems(GitIterator.ForTree(tree, Options(GitIteratorFlags.DontIgnoreCase)), 4, expectCs, 4, expectCs);
        ExpectItems(GitIterator.ForTree(tree, Options(GitIteratorFlags.IgnoreCase)), 4, expectCi, 4, expectCi);
        ExpectItems(GitIterator.ForTree(tree, Options(GitIteratorFlags.DontIgnoreCase | GitIteratorFlags.IncludeTrees)), 6, expectCsTrees, 6, expectCsTrees);
        ExpectItems(GitIterator.ForTree(tree, Options(GitIteratorFlags.IgnoreCase | GitIteratorFlags.IncludeTrees)), 5, expectCiTrees, 5, expectCiTrees);
    }

    [Fact]
    public void CaseConflicts1()
    {
        string[] expectCs = ["A/a", "A/b/1", "A/c", "a/C", "a/a", "a/b"];
        string[] expectCi = ["A/a", "a/b", "A/b/1", "A/c"];
        string[] expectCsTrees = ["A/", "A/a", "A/b/", "A/b/1", "A/c", "a/", "a/C", "a/a", "a/b"];
        string[] expectCiTrees = ["A/", "A/a", "a/b", "A/b/", "A/b/1", "A/c"];

        var repo = this.Sandbox("icase");
        var blob = GitObjectID.Parse(BlobSha, GitObjectIDType.SHA1);

        // A/a A/b/1 A/c a/a a/b a/C
        var ab = BuildTestTree(repo, "b|1|", blob);
        var bigA = BuildTestTree(repo, "b|a|,t|b|,b|c|", blob, ab, blob);
        var littleA = BuildTestTree(repo, "b|a|,b|b|,b|C|", blob, blob, blob);
        var treeId = BuildTestTree(repo, "t|A|,t|a|", bigA, littleA);
        var tree = repo.Objects.LookupTree(in treeId);

        ExpectItems(GitIterator.ForTree(tree, Options(GitIteratorFlags.DontIgnoreCase)), 6, expectCs, 6, expectCs);
        ExpectItems(GitIterator.ForTree(tree, Options(GitIteratorFlags.IgnoreCase)), 4, expectCi, 4, expectCi);
        ExpectItems(GitIterator.ForTree(tree, Options(GitIteratorFlags.DontIgnoreCase | GitIteratorFlags.IncludeTrees)), 9, expectCsTrees, 9, expectCsTrees);
        ExpectItems(GitIterator.ForTree(tree, Options(GitIteratorFlags.IgnoreCase | GitIteratorFlags.IncludeTrees)), 6, expectCiTrees, 6, expectCiTrees);
    }

    [Fact]
    public void CaseConflicts2()
    {
        string[] expectCs =
        [
            "A/B/C/D/16", "A/B/C/D/foo", "A/B/C/d/15", "A/B/C/d/FOO",
            "A/B/c/D/14", "A/B/c/D/foo", "A/B/c/d/13", "A/B/c/d/FOO",
            "A/b/C/D/12", "A/b/C/D/foo", "A/b/C/d/11", "A/b/C/d/FOO",
            "A/b/c/D/10", "A/b/c/D/foo", "A/b/c/d/09", "A/b/c/d/FOO",
            "a/B/C/D/08", "a/B/C/D/foo", "a/B/C/d/07", "a/B/C/d/FOO",
            "a/B/c/D/06", "a/B/c/D/foo", "a/B/c/d/05", "a/B/c/d/FOO",
            "a/b/C/D/04", "a/b/C/D/foo", "a/b/C/d/03", "a/b/C/d/FOO",
            "a/b/c/D/02", "a/b/c/D/foo", "a/b/c/d/01", "a/b/c/d/FOO"
        ];
        string[] expectCi =
        [
            "a/b/c/d/01", "a/b/c/D/02", "a/b/C/d/03", "a/b/C/D/04",
            "a/B/c/d/05", "a/B/c/D/06", "a/B/C/d/07", "a/B/C/D/08",
            "A/b/c/d/09", "A/b/c/D/10", "A/b/C/d/11", "A/b/C/D/12",
            "A/B/c/d/13", "A/B/c/D/14", "A/B/C/d/15", "A/B/C/D/16",
            "A/B/C/D/foo"
        ];
        string[] expectCiTrees = ["A/", "A/B/", "A/B/C/", "A/B/C/D/", .. expectCi];

        var repo = this.Sandbox("icase");
        var blob = GitObjectID.Parse(BlobSha, GitObjectIDType.SHA1);

        GitObjectID Build(string format, params GitObjectID[] ids) => BuildTestTree(repo, format, ids);

        var d1 = Build("b|16|,b|foo|", blob, blob);
        var d2 = Build("b|15|,b|FOO|", blob, blob);
        var c1 = Build("t|D|,t|d|", d1, d2);
        d1 = Build("b|14|,b|foo|", blob, blob);
        d2 = Build("b|13|,b|FOO|", blob, blob);
        var c2 = Build("t|D|,t|d|", d1, d2);
        var b1 = Build("t|C|,t|c|", c1, c2);

        d1 = Build("b|12|,b|foo|", blob, blob);
        d2 = Build("b|11|,b|FOO|", blob, blob);
        c1 = Build("t|D|,t|d|", d1, d2);
        d1 = Build("b|10|,b|foo|", blob, blob);
        d2 = Build("b|09|,b|FOO|", blob, blob);
        c2 = Build("t|D|,t|d|", d1, d2);
        var b2 = Build("t|C|,t|c|", c1, c2);

        var a1 = Build("t|B|,t|b|", b1, b2);

        d1 = Build("b|08|,b|foo|", blob, blob);
        d2 = Build("b|07|,b|FOO|", blob, blob);
        c1 = Build("t|D|,t|d|", d1, d2);
        d1 = Build("b|06|,b|foo|", blob, blob);
        d2 = Build("b|05|,b|FOO|", blob, blob);
        c2 = Build("t|D|,t|d|", d1, d2);
        b1 = Build("t|C|,t|c|", c1, c2);

        d1 = Build("b|04|,b|foo|", blob, blob);
        d2 = Build("b|03|,b|FOO|", blob, blob);
        c1 = Build("t|D|,t|d|", d1, d2);
        d1 = Build("b|02|,b|foo|", blob, blob);
        d2 = Build("b|01|,b|FOO|", blob, blob);
        c2 = Build("t|D|,t|d|", d1, d2);
        b2 = Build("t|C|,t|c|", c1, c2);

        var a2 = Build("t|B|,t|b|", b1, b2);

        var treeId = Build("t/A/,t/a/", a1, a2);
        var tree = repo.Objects.LookupTree(in treeId);

        ExpectItems(GitIterator.ForTree(tree, Options(GitIteratorFlags.DontIgnoreCase)), 32, expectCs, 32, expectCs);
        ExpectItems(GitIterator.ForTree(tree, Options(GitIteratorFlags.IgnoreCase)), 17, expectCi, 17, expectCi);
        ExpectItems(GitIterator.ForTree(tree, Options(GitIteratorFlags.IgnoreCase | GitIteratorFlags.IncludeTrees)), 21, expectCiTrees, 21, expectCiTrees);
    }

    private static readonly string?[] FileList = ["a", "B", "c", "D", "e", "k.a", "k.b", "k/1", "k/a", "kZZZZZZZ", "L/1"];

    [Fact]
    public void PathList()
    {
        var tree = this.Sandbox("icase").GetHeadTree();

        // The case isn't forced: the default behavior
        ExpectItems(GitIterator.ForTree(tree, Options(pathList: FileList)), 8, null, 8, null);

        var i = GitIterator.ForTree(tree, Options(start: "c", pathList: FileList));
        // (c D e k/1 k/a L ==> 6) vs (c e k/1 k/a ==> 4)
        int expect = i.IgnoreCase ? 6 : 4;
        ExpectItems(i, expect, null, expect, null);

        i = GitIterator.ForTree(tree, Options(end: "e", pathList: FileList));
        // a B c D e (5 items) vs B D L/1 a c e (6 items)
        expect = i.IgnoreCase ? 5 : 6;
        ExpectItems(i, expect, null, expect, null);
    }

    [Fact]
    public void PathListIgnoreCase()
    {
        string?[] fileList = ["a", "B", "c", "D", "e", "k.a", "k.b", "k/1", "k/a", "kZZZZ", "L/1"];

        var tree = this.Sandbox("icase").GetHeadTree();

        ExpectItems(GitIterator.ForTree(tree, Options(GitIteratorFlags.DontIgnoreCase, "c", "k/D", fileList)), 3, null, 3, null);
        ExpectItems(GitIterator.ForTree(tree, Options(GitIteratorFlags.DontIgnoreCase, "k", "k/Z", fileList)), 1, null, 1, null);

        ExpectItems(GitIterator.ForTree(tree, Options(GitIteratorFlags.IgnoreCase, "c", "k/D", fileList)), 5, null, 5, null);
        ExpectItems(GitIterator.ForTree(tree, Options(GitIteratorFlags.IgnoreCase, "k", "k/Z", fileList)), 2, null, 2, null);
    }

    [Fact]
    public void PathListWithDirectory()
    {
        string[] expected = ["subdir/README", "subdir/new.txt", "subdir/subdir2/README", "subdir/subdir2/new.txt"];
        string[] expected2 = ["subdir/subdir2/README", "subdir/subdir2/new.txt"];

        var tree = this.Sandbox("testrepo2").GetHeadTree();

        ExpectItems(GitIterator.ForTree(tree, Options(GitIteratorFlags.DontIgnoreCase, pathList: ["subdir"])), 4, expected, 4, expected);
        ExpectItems(GitIterator.ForTree(tree, Options(GitIteratorFlags.DontIgnoreCase, pathList: ["subdir/"])), 4, expected, 4, expected);
        ExpectItems(GitIterator.ForTree(tree, Options(GitIteratorFlags.DontIgnoreCase, pathList: ["subdir/subdir2"])), 2, expected2, 2, expected2);
    }

    [Fact]
    public void PathListWithDirectoryIncludeTreeNodes()
    {
        string[] expected = ["subdir/", "subdir/README", "subdir/new.txt", "subdir/subdir2/", "subdir/subdir2/README", "subdir/subdir2/new.txt"];

        var tree = this.Sandbox("testrepo2").GetHeadTree();

        ExpectItems(
            GitIterator.ForTree(tree, Options(GitIteratorFlags.DontIgnoreCase | GitIteratorFlags.IncludeTrees, pathList: ["subdir"])),
            6, expected, 6, expected);
    }

    [Fact]
    public void PathListNoMatch()
    {
        var tree = this.Sandbox("testrepo2").GetHeadTree();

        var i = GitIterator.ForTree(tree, Options(pathList: ["nonexistent/"]));
        Assert.False(i.TryGetCurrent(out _));
    }
}
