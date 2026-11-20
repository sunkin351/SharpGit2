namespace SharpGit2.Managed.Tests.References;

/// <summary>
/// Creating references. The fsync tests aren't covered, as they count calls to an internal fsync wrapper.
/// </summary>
public class ReferenceCreationTests : SharpGit2RepositoryTestBase
{
    const string current_master_tip = "099fabac3a9ea935598528c27f866e34089c2eff";
    const string current_head_target = "refs/heads/master";

    public ReferenceCreationTests(ITestOutputHelper output)
    {
        this.InitSandbox(nameof(ReferenceCreationTests), null, "testrepo");
    }

    [Fact(DisplayName = "Create Symbolic Reference")]
    public void CreateSymbolic()
    {
        const string newHeadTracker = "ANOTHER_HEAD_TRACKER";

        var id = GitObjectID.Parse(current_master_tip);

        var newReference = this.Repository!.References.Create(newHeadTracker, current_head_target, false);

        Assert.NotNull(newReference);
        Assert.Equal(GitReferenceType.Symbolic, newReference.ReferenceType);
        Assert.Equal(newHeadTracker, newReference.ReferenceName);
        Assert.Equal(current_head_target, newReference.SymbolicTarget);
        Assert.True(newReference.DirectTarget.IsZero);

        var lookedUpReference = this.Repository.References.Lookup(newHeadTracker);

        Assert.NotNull(lookedUpReference);
        Assert.Equal(GitReferenceType.Symbolic, lookedUpReference.ReferenceType);
        // Only the files backend has loose reference files
        if (RepositoryHasRefFormat(this.Repository!, "files"))
        {
            Assert.False(IsPackedReference(lookedUpReference));
        }
        Assert.Equal(newHeadTracker, lookedUpReference.ReferenceName);

        var resolvedRef = lookedUpReference.Resolve();

        Assert.NotNull(resolvedRef);
        Assert.Equal(GitReferenceType.Direct, resolvedRef.ReferenceType);
        Assert.Equal(id, resolvedRef.DirectTarget);
        Assert.Null(resolvedRef.SymbolicTarget);

        using var repo2 = GitRepository.Open(this.Repository.RepositoryPath!);

        lookedUpReference = repo2.References.Lookup(newHeadTracker);

        Assert.NotNull(lookedUpReference);

        resolvedRef = lookedUpReference.Resolve();

        Assert.NotNull(resolvedRef);

        Assert.Equal(id, resolvedRef.DirectTarget);
    }

    [Fact(DisplayName = "Create Symbolic (with Arbitrary Content)")]
    public void CreateSymbolicWithArbitraryContent()
    {
        const string newHeadTracker = "ANOTHER_HEAD_TRACKER";
        const string arbitraryData = "ARBITRARY DATA";

        var id = GitObjectID.Parse(current_master_tip, GitObjectIDType.SHA1);

        Assert.Throws<GitInvalidReferenceNameException>(() =>
        {
            _ = this.Repository!.References.Create(newHeadTracker, arbitraryData, false);
        });

        // Thread local override of global options, allows override without interfering with other parallel tests
        GitOptions.OverrideForThread(new OptionOverrides() { StrictSymbolicReferenceCreation = false, StrictGitDirectoryValidation = false });

        try
        {
            var newReference = this.Repository!.References.Create(newHeadTracker, arbitraryData, false);

            Assert.NotNull(newReference);

            var lookedUpReference = this.Repository.References.Lookup(newHeadTracker);

            Assert.NotNull(lookedUpReference);

            Assert.Equal(GitReferenceType.Symbolic, newReference.ReferenceType);
            Assert.Equal(GitReferenceType.Symbolic, lookedUpReference.ReferenceType);

            // Only the files backend has loose reference files
            if (RepositoryHasRefFormat(this.Repository!, "files"))
            {
                Assert.False(IsPackedReference(lookedUpReference));
            }

            Assert.Equal(newHeadTracker, lookedUpReference.ReferenceName);

            Assert.Equal(arbitraryData, newReference.SymbolicTarget);
            Assert.Equal(arbitraryData, lookedUpReference.SymbolicTarget);

            using var repo2 = GitRepository.Open(this.Repository.RepositoryPath!);

            lookedUpReference = repo2.References.Lookup(newHeadTracker);
            Assert.Equal(GitReferenceType.Symbolic, lookedUpReference.ReferenceType);
            // Only the files backend has loose reference files
            if (RepositoryHasRefFormat(this.Repository!, "files"))
            {
                Assert.False(IsPackedReference(lookedUpReference));
            }
            Assert.Equal(newHeadTracker, lookedUpReference.ReferenceName);
            Assert.Equal(arbitraryData, lookedUpReference.SymbolicTarget);
        }
        finally
        {
            GitOptions.OverrideForThread(null);
        }
    }

    [Fact(DisplayName = "Create Deep Symbolic Reference")]
    public void CreateDeepSymbolic()
    {
        const string newHeadTracker = "deep/rooted/tracker";

        var id = GitObjectID.Parse(current_master_tip);

        var repository = this.Repository!;

        var newReference = repository.References.Create(newHeadTracker, current_head_target, false);

        Assert.NotNull(newReference);

        var lookedUpReference = repository.References.Lookup(newHeadTracker);
        Assert.NotNull(lookedUpReference);

        Assert.Equal(id, lookedUpReference.Resolve().DirectTarget);
    }

    [Fact(DisplayName = "Create Direct")]
    public void CreateDirect()
    {
        const string newHead = "refs/heads/new-head";

        var id = GitObjectID.Parse(current_master_tip, GitObjectIDType.SHA1);

        var repository = this.Repository!;

        var newReference = repository.References.Create(newHead, in id, false);

        Assert.NotNull(newReference);
        Assert.Equal(newHead, newReference.ReferenceName);
        Assert.Equal(GitReferenceType.Direct, newReference.ReferenceType);
        Assert.Equal(id, newReference.Resolve().DirectTarget);

        var lookedUpReference = repository.References.Lookup(newHead);

        Assert.NotNull(lookedUpReference);
        Assert.Equal(newHead, lookedUpReference.ReferenceName);
        Assert.Equal(GitReferenceType.Direct, lookedUpReference.ReferenceType);
        Assert.Equal(id, lookedUpReference.DirectTarget);
        // Only the files backend has loose reference files
        if (RepositoryHasRefFormat(this.Repository!, "files"))
        {
            Assert.False(IsPackedReference(lookedUpReference));
        }

        using var repo2 = GitRepository.Open(repository.RepositoryPath!);

        lookedUpReference = repo2.References.Lookup(newHead);

        Assert.NotNull(lookedUpReference);
        Assert.Equal(GitReferenceType.Direct, lookedUpReference.ReferenceType);
        // Only the files backend has loose reference files
        if (RepositoryHasRefFormat(this.Repository!, "files"))
        {
            Assert.False(IsPackedReference(lookedUpReference));
        }
        Assert.Equal(newHead, lookedUpReference.ReferenceName);
        Assert.Equal(id, lookedUpReference.DirectTarget);
    }

    [Fact(DisplayName = "Create Direct (Unknown Oid Succeeds without Strict)")]
    public void CreateDirectUnknownSucceedsWithoutStrict()
    {
        const string newHead = "refs/heads/new-head";

        var id = GitObjectID.Parse("deadbeef3f795b2b4353bcce3a527ad0a4f7f644", GitObjectIDType.SHA1);

        GitOptions.OverrideForThread(new OptionOverrides() { StrictInputValidation = false });
        try
        {
            Assert.NotNull(this.Repository!.References.Create(newHead, in id, false));

            Assert.NotNull(this.Repository.References.Lookup(newHead));
        }
        finally
        {
            GitOptions.OverrideForThread(null);
        }
    }

    [Fact]
    public void CreateDirectUnknownFailsByDefault()
    {
        const string newHead = "refs/heads/new-head";
        var id = GitObjectID.Parse("deadbeef3f795b2b4353bcce3a527ad0a4f7f644", GitObjectIDType.SHA1);

        // The target is a bad argument
        Assert.Throws<ArgumentException>(() => this.Repository!.References.Create(newHead, in id, false));
        Assert.False(this.Repository!.References.TryLookup(newHead, out _));
    }

    [Fact]
    public void PropagateExists()
    {
        var id = GitObjectID.Parse(current_master_tip, GitObjectIDType.SHA1);

        Assert.Throws<GitExistsException>(() => this.Repository!.References.Create(current_head_target, in id, false));
        Assert.Throws<GitExistsException>(() => this.Repository!.References.Create("HEAD", current_head_target, false));
    }

    [Fact]
    public void ExistingDirectoryPropagatesDirectoryError()
    {
        var id = GitObjectID.Parse(current_master_tip, GitObjectIDType.SHA1);

        this.Repository!.References.Create("refs/heads/new-dir/new-head", in id, true);

        // A directory/file conflict is a GitDirectoryException in both backends; the reftable backend checks for
        // directory/file conflicts too
        Assert.ThrowsAny<GitException>(() => this.Repository.References.Create("refs/heads/new-dir", in id, false));
    }

    // Creating a reference with an invalid name throws GitInvalidReferenceNameException
    [Theory]
    [InlineData("refs/heads/inv@{id")]
    [InlineData("refs/heads/back\\slash")]
    [InlineData("refs/heads/foo ")]
    [InlineData("refs/heads/foo /bar")]
    [InlineData("refs/heads/com1:bar/foo")]
    [InlineData("refs/heads/e:")]
    [InlineData("refs/heads/c:/foo")]
    [InlineData("refs/heads/foo.")]
    public void CreatingAReferenceWithAnInvalidName(string name)
    {
        var id = GitObjectID.Parse(current_master_tip, GitObjectIDType.SHA1);

        Assert.Throws<GitInvalidReferenceNameException>(() => this.Repository!.References.Create(name, in id, false));
        Assert.Throws<GitInvalidReferenceNameException>(() => this.Repository!.References.Create(name, current_head_target, false));
    }

    [Theory]
    [InlineData("refs/heads/foo./bar")]
    [InlineData("refs/heads/aux")]
    [InlineData("refs/heads/aux.foo/bar")]
    [InlineData("refs/heads/com1")]
    public void CreatingALooseRefWithAnInvalidWindowsName(string name)
    {
        var id = GitObjectID.Parse(current_master_tip, GitObjectIDType.SHA1);

        if (OperatingSystem.IsWindows() && RepositoryHasRefFormat(this.Repository!, "files"))
        {
            Assert.Throws<GitInvalidReferenceNameException>(() => this.Repository!.References.Create(name, in id, false));
        }
        else
        {
            Assert.NotNull(this.Repository!.References.Create(name, in id, false));
        }
    }

    [Fact(Skip = "Counting fsync calls (p_fsync__cnt) has no equivalent here")]
    public void FsyncCounts()
    {
    }

    private sealed class OptionOverrides : GitOptions.IOverride
    {
        public bool? StrictSymbolicReferenceCreation { get; set; }
        public bool? StrictInputValidation { get; set; }
        public bool? StrictGitDirectoryValidation { get; set; }
    }
}