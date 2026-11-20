namespace SharpGit2.Managed.Tests.References;

/// <summary>
/// Resolving revision specs that name references.
/// </summary>
/// <remarks>
/// <para>
/// The range tests are in <see cref="RevParseRangeTests"/>.
/// </para>
/// <para>
/// An invalid spec throws <see cref="GitInvalidRevSpecException"/>, and a missing reference throws
/// <see cref="GitReferenceNotFoundException"/>. There's no dedicated exception for an ambiguous spec or a peel
/// failure yet, so those only check that a <see cref="GitException"/> is thrown.
/// </para>
/// </remarks>
public class RevParseTests : SharpGit2RepositoryTestBase
{
    public RevParseTests()
    {
        this.InitSandbox(nameof(RevParseTests), null, "testrepo.git");
    }

    private static void TestObjectAndRefInRepo(
        string spec,
        string? expectedOid,
        string? expectedRefName,
        GitRepository repo,
        bool assertReferenceRetrieval)
    {
        if (expectedOid == null)
        {
            Assert.ThrowsAny<GitException>(() => GitRevParse.RevParse(repo, spec));
            return;
        }

        var (obj, reference) = GitRevParse.RevParse(repo, spec);

        Assert.Equal(expectedOid, obj.ObjectID.ToString());

        if (assertReferenceRetrieval)
        {
            Assert.Equal(expectedRefName, reference?.ReferenceName);
        }
    }

    private void TestObject(string spec, string? expectedOid)
    {
        TestObjectAndRefInRepo(spec, expectedOid, null, this.Repository!, false);
    }

    private void TestObjectAndRef(string spec, string expectedOid, string? expectedRefName)
    {
        TestObjectAndRefInRepo(spec, expectedOid, expectedRefName, this.Repository!, true);
    }

    private void TestId(string spec, string? expectedLeft, string? expectedRight, GitRevSpecFlags expectedFlags)
    {
        if (expectedLeft == null)
        {
            Assert.Throws<GitReferenceNotFoundException>(() => GitRevParse.Parse(this.Repository!, spec));
            return;
        }

        var revSpec = GitRevParse.Parse(this.Repository!, spec);

        Assert.Equal(expectedLeft, revSpec.From.ObjectID.ToString());

        if (expectedRight != null)
        {
            Assert.Equal(expectedRight, revSpec.To?.ObjectID.ToString());
        }

        if (expectedFlags != 0)
        {
            Assert.Equal(expectedFlags, revSpec.Flags);
        }
    }

    private void AssertInvalidSingleSpec(string invalidSpec)
    {
        Assert.Throws<GitInvalidRevSpecException>(() => GitRevParse.RevParseSingle(this.Repository!, invalidSpec));
    }

    [Fact]
    public void NonexistantObject()
    {
        this.TestObject("this-does-not-exist", null);
        this.TestObject("this-does-not-exist^1", null);
        this.TestObject("this-does-not-exist~2", null);
    }

    [Fact]
    public void InvalidReferenceName()
    {
        this.AssertInvalidSingleSpec("this doesn't make sense");
        this.AssertInvalidSingleSpec("Inv@{id");
        this.AssertInvalidSingleSpec("");
    }

    [Fact]
    public void Shas()
    {
        this.TestObject("c47800c7266a2be04c571c04d5a6614691ea99bd", "c47800c7266a2be04c571c04d5a6614691ea99bd");
        this.TestObject("c47800c", "c47800c7266a2be04c571c04d5a6614691ea99bd");
    }

    [Fact]
    public void Head()
    {
        this.TestObject("HEAD", "a65fedf39aefe402d3bb6e24df4d4f5fe4547750");
        this.TestObject("HEAD^0", "a65fedf39aefe402d3bb6e24df4d4f5fe4547750");
        this.TestObject("HEAD~0", "a65fedf39aefe402d3bb6e24df4d4f5fe4547750");
        this.TestObject("master", "a65fedf39aefe402d3bb6e24df4d4f5fe4547750");
    }

    [Fact]
    public void HeadAbbrev()
    {
        this.TestObject("@", "a65fedf39aefe402d3bb6e24df4d4f5fe4547750");
        this.TestObject("@^0", "a65fedf39aefe402d3bb6e24df4d4f5fe4547750");
        this.TestObject("@~0", "a65fedf39aefe402d3bb6e24df4d4f5fe4547750");
        this.TestObject("master", "a65fedf39aefe402d3bb6e24df4d4f5fe4547750");
    }

    [Fact]
    public void FullRefs()
    {
        this.TestObject("refs/heads/master", "a65fedf39aefe402d3bb6e24df4d4f5fe4547750");
        this.TestObject("refs/heads/test", "e90810b8df3e80c413d903f631643c716887138d");
        this.TestObject("refs/tags/test", "b25fa35b38051e4ae45d4222e795f9df2e43f1d1");
    }

    [Fact]
    public void PartialRefs()
    {
        this.TestObject("point_to_blob", "1385f264afb75a56a5bec74243be9b367ba4ca08");
        this.TestObject("packed-test", "4a202b346bb0fb0db7eff3cffeb3c70babbd2045");
        this.TestObject("br2", "a4a7dce85cf63874e984719f4fdd239f5145052f");
    }

    [Fact]
    public void DescribeOutput()
    {
        this.TestObject("blah-7-gc47800c", "c47800c7266a2be04c571c04d5a6614691ea99bd");
        this.TestObject("not-good", "a65fedf39aefe402d3bb6e24df4d4f5fe4547750");
    }

    [Fact]
    public void NthParent()
    {
        this.AssertInvalidSingleSpec("be3563a^-1");
        this.AssertInvalidSingleSpec("^");
        this.AssertInvalidSingleSpec("be3563a^{tree}^");
        this.AssertInvalidSingleSpec("point_to_blob^{blob}^");
        this.AssertInvalidSingleSpec("this doesn't make sense^1");

        this.TestObject("be3563a^1", "9fd738e8f7967c078dceed8190330fc8648ee56a");
        this.TestObject("be3563a^", "9fd738e8f7967c078dceed8190330fc8648ee56a");
        this.TestObject("be3563a^2", "c47800c7266a2be04c571c04d5a6614691ea99bd");
        this.TestObject("be3563a^1^1", "4a202b346bb0fb0db7eff3cffeb3c70babbd2045");
        this.TestObject("be3563a^^", "4a202b346bb0fb0db7eff3cffeb3c70babbd2045");
        this.TestObject("be3563a^2^1", "5b5b025afb0b4c913b4c338a42934a3863bf3644");
        this.TestObject("be3563a^0", "be3563ae3f795b2b4353bcce3a527ad0a4f7f644");
        this.TestObject("be3563a^{commit}^", "9fd738e8f7967c078dceed8190330fc8648ee56a");

        this.TestObject("be3563a^42", null);
    }

    [Fact]
    public void NotTag()
    {
        this.TestObject("point_to_blob^{}", "1385f264afb75a56a5bec74243be9b367ba4ca08");
        this.TestObject("wrapped_tag^{}", "a65fedf39aefe402d3bb6e24df4d4f5fe4547750");
        this.TestObject("master^{}", "a65fedf39aefe402d3bb6e24df4d4f5fe4547750");
        this.TestObject("master^{tree}^{}", "944c0f6e4dfa41595e6eb3ceecdb14f50fe18162");
        this.TestObject("e90810b^{}", "e90810b8df3e80c413d903f631643c716887138d");
        this.TestObject("tags/e90810b^{}", "e90810b8df3e80c413d903f631643c716887138d");
        this.TestObject("e908^{}", "e90810b8df3e80c413d903f631643c716887138d");
    }

    [Fact]
    public void ToType()
    {
        this.AssertInvalidSingleSpec("wrapped_tag^{trip}");
        this.TestObject("point_to_blob^{commit}", null);
        // Peeling to the requested type fails
        Assert.ThrowsAny<GitException>(() => GitRevParse.RevParseSingle(this.Repository!, "wrapped_tag^{blob}"));

        this.TestObject("wrapped_tag^{commit}", "a65fedf39aefe402d3bb6e24df4d4f5fe4547750");
        this.TestObject("wrapped_tag^{tree}", "944c0f6e4dfa41595e6eb3ceecdb14f50fe18162");
        this.TestObject("point_to_blob^{blob}", "1385f264afb75a56a5bec74243be9b367ba4ca08");
        this.TestObject("master^{commit}^{commit}", "a65fedf39aefe402d3bb6e24df4d4f5fe4547750");
    }

    [Fact]
    public void LinearHistory()
    {
        this.AssertInvalidSingleSpec("~");
        this.TestObject("foo~bar", null);

        this.AssertInvalidSingleSpec("master~bar");
        this.AssertInvalidSingleSpec("master~-1");
        this.AssertInvalidSingleSpec("master~0bar");
        this.AssertInvalidSingleSpec("this doesn't make sense~2");
        this.AssertInvalidSingleSpec("be3563a^{tree}~");
        this.AssertInvalidSingleSpec("point_to_blob^{blob}~");

        this.TestObject("master~0", "a65fedf39aefe402d3bb6e24df4d4f5fe4547750");
        this.TestObject("master~1", "be3563ae3f795b2b4353bcce3a527ad0a4f7f644");
        this.TestObject("master~2", "9fd738e8f7967c078dceed8190330fc8648ee56a");
        this.TestObject("master~1~1", "9fd738e8f7967c078dceed8190330fc8648ee56a");
        this.TestObject("master~~", "9fd738e8f7967c078dceed8190330fc8648ee56a");
    }

    [Fact]
    public void Chaining()
    {
        this.AssertInvalidSingleSpec("master@{0}@{0}");
        this.AssertInvalidSingleSpec("@{u}@{-1}");
        this.AssertInvalidSingleSpec("@{-1}@{-1}");
        this.AssertInvalidSingleSpec("@{-3}@{0}");

        this.TestObject("master@{0}~1^1", "9fd738e8f7967c078dceed8190330fc8648ee56a");
        this.TestObject("@{u}@{0}", "be3563ae3f795b2b4353bcce3a527ad0a4f7f644");
        this.TestObject("@{-1}@{0}", "a4a7dce85cf63874e984719f4fdd239f5145052f");
        this.TestObject("@{-4}@{1}", "be3563ae3f795b2b4353bcce3a527ad0a4f7f644");
        this.TestObject("master~1^1", "9fd738e8f7967c078dceed8190330fc8648ee56a");
        this.TestObject("master~1^2", "c47800c7266a2be04c571c04d5a6614691ea99bd");
        this.TestObject("master^1^2~1", "5b5b025afb0b4c913b4c338a42934a3863bf3644");
        this.TestObject("master^^2^", "5b5b025afb0b4c913b4c338a42934a3863bf3644");
        this.TestObject("master^1^1^1^1^1", "8496071c1b46c854b31185ea97743be6a8774479");
        this.TestObject("master^^1^2^1", null);
    }

    [Fact]
    public void Upstream()
    {
        this.AssertInvalidSingleSpec("e90810b@{u}");
        this.AssertInvalidSingleSpec("refs/tags/e90810b@{u}");
        this.TestObject("refs/heads/e90810b@{u}", null);

        this.TestObject("master@{upstream}", "be3563ae3f795b2b4353bcce3a527ad0a4f7f644");
        this.TestObject("@{u}", "be3563ae3f795b2b4353bcce3a527ad0a4f7f644");
        this.TestObject("master@{u}", "be3563ae3f795b2b4353bcce3a527ad0a4f7f644");
        this.TestObject("heads/master@{u}", "be3563ae3f795b2b4353bcce3a527ad0a4f7f644");
        this.TestObject("refs/heads/master@{u}", "be3563ae3f795b2b4353bcce3a527ad0a4f7f644");
    }

    [Fact]
    public void Ordinal()
    {
        this.AssertInvalidSingleSpec("master@{-2}");

        // TODO: make "master@{1a}" actually fail

        this.TestObject("nope@{0}", null);
        this.TestObject("master@{31415}", null);
        this.TestObject("@{1000}", null);
        this.TestObject("@{2}", null);

        this.TestObject("@{0}", "a65fedf39aefe402d3bb6e24df4d4f5fe4547750");
        this.TestObject("@{1}", "be3563ae3f795b2b4353bcce3a527ad0a4f7f644");

        this.TestObject("HEAD@{0}", "a65fedf39aefe402d3bb6e24df4d4f5fe4547750");
        this.TestObject("HEAD@{4}", "5b5b025afb0b4c913b4c338a42934a3863bf3644");

        this.TestObject("master@{0}", "a65fedf39aefe402d3bb6e24df4d4f5fe4547750");
        this.TestObject("master@{1}", "be3563ae3f795b2b4353bcce3a527ad0a4f7f644");
        this.TestObject("heads/master@{1}", "be3563ae3f795b2b4353bcce3a527ad0a4f7f644");
        this.TestObject("refs/heads/master@{1}", "be3563ae3f795b2b4353bcce3a527ad0a4f7f644");
    }

    [Fact]
    public void PreviousHead()
    {
        this.AssertInvalidSingleSpec("@{-xyz}");
        this.AssertInvalidSingleSpec("@{-0}");
        this.AssertInvalidSingleSpec("@{-1b}");

        this.TestObject("@{-42}", null);

        this.TestObject("@{-2}", "a65fedf39aefe402d3bb6e24df4d4f5fe4547750");
        this.TestObject("@{-1}", "a4a7dce85cf63874e984719f4fdd239f5145052f");
    }

    private void CreateFakeStashReferenceAndReflog()
    {
        var repo = this.Repository!;
        string logPath = Path.Combine(repo.RepositoryPath!, "logs/refs/fakestash");

        Assert.False(File.Exists(logPath));

        var master = repo.References.Lookup("refs/heads/master");
        master.Rename("refs/fakestash", false);

        if (RepositoryHasRefFormat(repo, "files"))
        {
            Assert.True(File.Exists(logPath));
        }
    }

    [Fact]
    public void ReflogOfARefUnderRefs()
    {
        this.TestObject("refs/fakestash", null);

        this.CreateFakeStashReferenceAndReflog();

        // Output of git reflog for these, in turn:
        // $ git reflog -1 refs/fakestash
        // a65fedf refs/fakestash@{0}: commit: checking in
        //
        // $ git reflog -1 refs/fakestash@{0}
        // a65fedf refs/fakestash@{0}: commit: checking in
        //
        // $ git reflog -1 fakestash
        // a65fedf fakestash@{0}: commit: checking in
        //
        // $ git reflog -1 fakestash@{0}
        // a65fedf fakestash@{0}: commit: checking in
        this.TestObject("refs/fakestash", "a65fedf39aefe402d3bb6e24df4d4f5fe4547750");
        this.TestObject("refs/fakestash@{0}", "a65fedf39aefe402d3bb6e24df4d4f5fe4547750");
        this.TestObject("fakestash", "a65fedf39aefe402d3bb6e24df4d4f5fe4547750");
        this.TestObject("fakestash@{0}", "a65fedf39aefe402d3bb6e24df4d4f5fe4547750");
    }

    [Fact]
    public void Revwalk()
    {
        this.TestObject("master^{/not found in any commit}", null);
        this.TestObject("master^{/merge}", null);
        this.AssertInvalidSingleSpec("master^{/((}");

        this.TestObject("master^{/anoth}", "5b5b025afb0b4c913b4c338a42934a3863bf3644");
        this.TestObject("master^{/Merge}", "be3563ae3f795b2b4353bcce3a527ad0a4f7f644");
        this.TestObject("br2^{/Merge}", "a4a7dce85cf63874e984719f4fdd239f5145052f");
        this.TestObject("master^{/fo.rth}", "9fd738e8f7967c078dceed8190330fc8648ee56a");
    }

    [Fact]
    public void Date()
    {
        // $ git reflog HEAD --date=iso
        // a65fedf HEAD@{2012-04-30 08:23:41 -0900}: checkout: moving from br2 to master
        // a4a7dce HEAD@{2012-04-30 08:23:37 -0900}: commit: checking in
        // c47800c HEAD@{2012-04-30 08:23:28 -0900}: checkout: moving from master to br2
        // a65fedf HEAD@{2012-04-30 08:23:23 -0900}: commit:
        // be3563a HEAD@{2012-04-30 10:22:43 -0700}: clone: from <source path>
        //
        // $ git reflog HEAD --date=raw
        // a65fedf HEAD@{1335806621 -0900}: checkout: moving from br2 to master
        // a4a7dce HEAD@{1335806617 -0900}: commit: checking in
        // c47800c HEAD@{1335806608 -0900}: checkout: moving from master to br2
        // a65fedf HEAD@{1335806603 -0900}: commit:
        // be3563a HEAD@{1335806563 -0700}: clone: from <source path>
        this.TestObject("HEAD@{1 second}", "a65fedf39aefe402d3bb6e24df4d4f5fe4547750");
        this.TestObject("HEAD@{1 second ago}", "a65fedf39aefe402d3bb6e24df4d4f5fe4547750");
        this.TestObject("HEAD@{2 days ago}", "a65fedf39aefe402d3bb6e24df4d4f5fe4547750");

        // $ git reflog master --date=iso
        // a65fedf master@{2012-04-30 09:23:23 -0800}: commit: checking in
        // be3563a master@{2012-04-30 09:22:43 -0800}: clone: from <source path>
        //
        // $ git reflog master --date=raw
        // a65fedf master@{1335806603 -0800}: commit: checking in
        // be3563a master@{1335806563 -0800}: clone: from <source path>

        // $ git rev-parse "master@{2012-04-30 17:22:42 +0000}"
        // warning: log for 'master' only goes back to Mon, 30 Apr 2012 09:22:43 -0800
        // be3563ae3f795b2b4353bcce3a527ad0a4f7f644
        this.TestObject("master@{2012-04-30 17:22:42 +0000}", "be3563ae3f795b2b4353bcce3a527ad0a4f7f644");
        this.TestObject("master@{2012-04-30 09:22:42 -0800}", "be3563ae3f795b2b4353bcce3a527ad0a4f7f644");

        // $ git reflog -1 "master@{2012-04-30 17:22:43 +0000}"
        // be3563a master@{Mon Apr 30 09:22:43 2012 -0800}: clone: from <source path>
        this.TestObject("master@{2012-04-30 17:22:43 +0000}", "be3563ae3f795b2b4353bcce3a527ad0a4f7f644");
        this.TestObject("master@{2012-04-30 09:22:43 -0800}", "be3563ae3f795b2b4353bcce3a527ad0a4f7f644");

        // $ git reflog -1 "master@{2012-4-30 09:23:27 -0800}"
        // a65fedf master@{Mon Apr 30 09:23:23 2012 -0800}: commit: checking in
        this.TestObject("master@{2012-4-30 09:23:27 -0800}", "a65fedf39aefe402d3bb6e24df4d4f5fe4547750");

        // $ git reflog -1 master@{2012-05-03}
        // a65fedf master@{Mon Apr 30 09:23:23 2012 -0800}: commit: checking in
        this.TestObject("master@{2012-05-03}", "a65fedf39aefe402d3bb6e24df4d4f5fe4547750");

        // $ git reflog -1 "master@{1335806603}"
        // a65fedf
        //
        // $ git reflog -1 "master@{1335806602}"
        // be3563a
        this.TestObject("master@{1335806603}", "a65fedf39aefe402d3bb6e24df4d4f5fe4547750");
        this.TestObject("master@{1335806602}", "be3563ae3f795b2b4353bcce3a527ad0a4f7f644");

        // $ git rev-parse "with-empty-log@{2 days ago}" --
        // fatal: log for refs/heads/with-empty-log is empty
        this.TestObject("with-empty-log@{2 days ago}", null);
    }

    [Fact]
    public void InvalidDate()
    {
        // $ git rev-parse HEAD@{} --
        // fatal: bad revision 'HEAD@{}'
        //
        // $ git rev-parse HEAD@{NEITHER_INTEGER_NOR_DATETIME} --
        // fatal: bad revision 'HEAD@{NEITHER_INTEGER_NOR_DATETIME}'
        this.TestObject("HEAD@{}", null);
        this.TestObject("HEAD@{NEITHER_INTEGER_NOR_DATETIME}", null);
    }

    [Fact]
    public void Colon()
    {
        this.AssertInvalidSingleSpec(":/");
        this.AssertInvalidSingleSpec("point_to_blob:readme.txt");
        // Not implemented
        Assert.ThrowsAny<GitException>(() => GitRevParse.RevParseSingle(this.Repository!, ":2:README"));

        this.TestObject(":/not found in any commit", null);
        this.TestObject("subtrees:ab/42.txt", null);
        this.TestObject("subtrees:ab/4.txt/nope", null);
        this.TestObject("subtrees:nope", null);
        this.TestObject("test/master^1:branch_file.txt", null);

        // From tags
        this.TestObject("test:readme.txt", "0266163a49e280c4f5ed1e08facd36a2bd716bcf");
        this.TestObject("tags/test:readme.txt", "0266163a49e280c4f5ed1e08facd36a2bd716bcf");
        this.TestObject("e90810b:readme.txt", "0266163a49e280c4f5ed1e08facd36a2bd716bcf");
        this.TestObject("tags/e90810b:readme.txt", "0266163a49e280c4f5ed1e08facd36a2bd716bcf");

        // From commits
        this.TestObject("a65f:branch_file.txt", "3697d64be941a53d4ae8f6a271e4e3fa56b022cc");

        // From trees
        this.TestObject("a65f^{tree}:branch_file.txt", "3697d64be941a53d4ae8f6a271e4e3fa56b022cc");
        this.TestObject("944c:branch_file.txt", "3697d64be941a53d4ae8f6a271e4e3fa56b022cc");

        // Retrieving trees
        this.TestObject("master:", "944c0f6e4dfa41595e6eb3ceecdb14f50fe18162");
        this.TestObject("subtrees:", "ae90f12eea699729ed24555e40b9fd669da12a12");
        this.TestObject("subtrees:ab", "f1425cef211cc08caa31e7b545ffb232acb098c3");
        this.TestObject("subtrees:ab/", "f1425cef211cc08caa31e7b545ffb232acb098c3");

        // Retrieving blobs
        this.TestObject("subtrees:ab/4.txt", "d6c93164c249c8000205dd4ec5cbca1b516d487f");
        this.TestObject("subtrees:ab/de/fgh/1.txt", "1f67fc4386b2d171e0d21be1c447e12660561f9b");
        this.TestObject("master:README", "a8233120f6ad708f843d861ce2b7228ec4e3dec6");
        this.TestObject("master:new.txt", "a71586c1dfe8a71c6cbf6c129f404c5642ff31bd");
        this.TestObject(":/Merge", "a4a7dce85cf63874e984719f4fdd239f5145052f");
        this.TestObject(":/one", "c47800c7266a2be04c571c04d5a6614691ea99bd");
        this.TestObject(":/packed commit t", "41bc8c69075bbdb46c5c6f0566cc8cc5b46e8bd9");
        this.TestObject("test/master^2:branch_file.txt", "45b983be36b73c0788dc9cbcb76cbb80fc7bb057");
        this.TestObject("test/master@{1}:branch_file.txt", "3697d64be941a53d4ae8f6a271e4e3fa56b022cc");
    }

    [Fact]
    public void Disambiguation()
    {
        // $ git show-ref e90810b
        // 7b4384978d2493e851f9cca7858815fac9b10980 refs/tags/e90810b
        this.TestObject("e90810b", "7b4384978d2493e851f9cca7858815fac9b10980");

        // $ git show e90810
        // commit e90810b8df3e80c413d903f631643c716887138d
        this.TestObject("e90810", "e90810b8df3e80c413d903f631643c716887138d");
    }

    [Fact]
    public void ATooShortObjectIdReturnsAmbiguous()
    {
        // An ambiguous spec
        Assert.ThrowsAny<GitException>(() => GitRevParse.RevParseSingle(this.Repository!, "e90"));
    }

    // $ echo "aabqhq" | git hash-object -t blob --stdin
    // dea509d0b3cb8ee0650f6ca210bc83f4678851ba
    //
    // $ echo "aaazvc" | git hash-object -t blob --stdin
    // dea509d097ce692e167dfc6a48a7a280cc5e877e
    [Fact]
    public void ANotPreciseEnoughObjectIdReturnsAmbiguous()
    {
        this.Repository!.Dispose();
        this.InitSandbox("testrepo");

        var repo = this.Repository;

        File.WriteAllText(Path.Combine(repo.WorkingDirectory!, "one.txt"), "aabqhq\n");
        File.WriteAllText(Path.Combine(repo.WorkingDirectory!, "two.txt"), "aaazvc\n");

        repo.Index.AddByPath("one.txt");
        repo.Index.AddByPath("two.txt");

        // An ambiguous spec
        Assert.ThrowsAny<GitException>(() => GitRevParse.RevParseSingle(repo, "dea509d0"));

        GitRevParse.RevParseSingle(repo, "dea509d09");
    }

    [Fact]
    public void Issue994()
    {
        var repo = this.Repository!;

        Assert.Throws<GitReferenceNotFoundException>(() => GitRevParse.RevParseSingle(repo, "origin/bim_with_3d@11296"));
        Assert.Throws<GitReferenceNotFoundException>(() => GitRevParse.RevParseSingle(repo, "refs/remotes/origin/bim_with_3d@11296"));

        var head = repo.References.Lookup("HEAD").Resolve();
        repo.References.Create("refs/remotes/origin/bim_with_3d@11296", in head.DirectTarget, false);

        GitRevParse.RevParseSingle(repo, "origin/bim_with_3d@11296");
        GitRevParse.RevParseSingle(repo, "refs/remotes/origin/bim_with_3d@11296");
    }

    // $ git rev-parse blah-7-gc47800c
    // c47800c7266a2be04c571c04d5a6614691ea99bd
    //
    // $ git rev-parse HEAD~3
    // 4a202b346bb0fb0db7eff3cffeb3c70babbd2045
    //
    // $ git branch blah-7-gc47800c HEAD~3
    //
    // $ git rev-parse blah-7-gc47800c
    // 4a202b346bb0fb0db7eff3cffeb3c70babbd2045
    [Fact]
    public void TryToRetrieveBranchBeforeDescribedTag()
    {
        this.TestObject("blah-7-gc47800c", "c47800c7266a2be04c571c04d5a6614691ea99bd");

        var target = (GitCommit)GitRevParse.RevParseSingle(this.Repository!, "HEAD~3");
        this.Repository!.Branches.Create("blah-7-gc47800c", target, false);

        this.TestObject("blah-7-gc47800c", target.ObjectID.ToString());
    }

    // $ git rev-parse a65fedf39aefe402d3bb6e24df4d4f5fe4547750
    // a65fedf39aefe402d3bb6e24df4d4f5fe4547750
    //
    // $ git branch a65fedf39aefe402d3bb6e24df4d4f5fe4547750 HEAD~3
    //
    // $ git rev-parse a65fedf39aefe402d3bb6e24df4d4f5fe4547750
    // a65fedf39aefe402d3bb6e24df4d4f5fe4547750
    //
    // $ git rev-parse heads/a65fedf39aefe402d3bb6e24df4d4f5fe4547750
    // 4a202b346bb0fb0db7eff3cffeb3c70babbd2045
    [Fact]
    public void TryToRetrieveShaBeforeBranch()
    {
        this.TestObject("a65fedf39aefe402d3bb6e24df4d4f5fe4547750", "a65fedf39aefe402d3bb6e24df4d4f5fe4547750");

        var target = (GitCommit)GitRevParse.RevParseSingle(this.Repository!, "HEAD~3");
        this.Repository!.Branches.Create("a65fedf39aefe402d3bb6e24df4d4f5fe4547750", target, false);

        this.TestObject("a65fedf39aefe402d3bb6e24df4d4f5fe4547750", "a65fedf39aefe402d3bb6e24df4d4f5fe4547750");
        this.TestObject("heads/a65fedf39aefe402d3bb6e24df4d4f5fe4547750", target.ObjectID.ToString());
    }

    // $ git rev-parse c47800
    // c47800c7266a2be04c571c04d5a6614691ea99bd
    //
    // $ git branch c47800 HEAD~3
    //
    // $ git rev-parse c47800
    // 4a202b346bb0fb0db7eff3cffeb3c70babbd2045
    [Fact]
    public void TryToRetrieveBranchBeforeAbbrevSha()
    {
        this.TestObject("c47800", "c47800c7266a2be04c571c04d5a6614691ea99bd");

        var target = (GitCommit)GitRevParse.RevParseSingle(this.Repository!, "HEAD~3");
        this.Repository!.Branches.Create("c47800", target, false);

        this.TestObject("c47800", target.ObjectID.ToString());
    }

    [Fact]
    public void AtAtEndOfRefName()
    {
        var target = (GitCommit)GitRevParse.RevParseSingle(this.Repository!, "HEAD");
        this.Repository!.Branches.Create("master@", target, false);

        this.TestId("master@", "a65fedf39aefe402d3bb6e24df4d4f5fe4547750", null, GitRevSpecFlags.Single);

        Assert.Throws<GitReferenceNotFoundException>(() => GitRevParse.RevParseSingle(this.Repository, "foo@"));
    }

    [Fact]
    public void ExtRetrievesBothTheReferenceAndItsTarget()
    {
        this.TestObjectAndRef("master@{upstream}", "be3563ae3f795b2b4353bcce3a527ad0a4f7f644", "refs/remotes/test/master");
        this.TestObjectAndRef("@{-1}", "a4a7dce85cf63874e984719f4fdd239f5145052f", "refs/heads/br2");
    }

    [Fact]
    public void ExtCanExpandShortReferenceNames()
    {
        this.TestObjectAndRef("master", "a65fedf39aefe402d3bb6e24df4d4f5fe4547750", "refs/heads/master");
        this.TestObjectAndRef("HEAD", "a65fedf39aefe402d3bb6e24df4d4f5fe4547750", "refs/heads/master");
        this.TestObjectAndRef("tags/test", "b25fa35b38051e4ae45d4222e795f9df2e43f1d1", "refs/tags/test");
    }

    [Fact]
    public void ExtReturnsNullReferenceWhenExpressionPointsAtARevision()
    {
        this.TestObjectAndRef("HEAD~3", "4a202b346bb0fb0db7eff3cffeb3c70babbd2045", null);
        this.TestObjectAndRef("HEAD~0", "a65fedf39aefe402d3bb6e24df4d4f5fe4547750", null);
        this.TestObjectAndRef("HEAD^0", "a65fedf39aefe402d3bb6e24df4d4f5fe4547750", null);
        this.TestObjectAndRef("@{-1}@{0}", "a4a7dce85cf63874e984719f4fdd239f5145052f", null);
    }

    [Fact]
    public void ExtReturnsNullReferenceWhenExpressionPointsAtATreeContent()
    {
        this.TestObjectAndRef("tags/test:readme.txt", "0266163a49e280c4f5ed1e08facd36a2bd716bcf", null);
    }

    [Fact]
    public void UnevenSizes()
    {
        this.TestObject("a65fedf39aefe402d3bb6e24df4d4f5fe454775", "a65fedf39aefe402d3bb6e24df4d4f5fe4547750");
        this.TestObject("a65fedf39aefe402d3bb6e24df4d4f5fe45477", "a65fedf39aefe402d3bb6e24df4d4f5fe4547750");
        this.TestObject("a65fedf39aefe402d3bb6e24df4d4f5fe4547", "a65fedf39aefe402d3bb6e24df4d4f5fe4547750");
        this.TestObject("a65fedf39aefe402d3bb6e24df4d", "a65fedf39aefe402d3bb6e24df4d4f5fe4547750");
    }

    [Fact]
    public void ParsesAtHead()
    {
        this.TestId("HEAD", "a65fedf39aefe402d3bb6e24df4d4f5fe4547750", null, GitRevSpecFlags.Single);
        this.TestId("@{0}", "a65fedf39aefe402d3bb6e24df4d4f5fe4547750", null, GitRevSpecFlags.Single);
        this.TestId("@", "a65fedf39aefe402d3bb6e24df4d4f5fe4547750", null, GitRevSpecFlags.Single);
    }
}
