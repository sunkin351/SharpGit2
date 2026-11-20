namespace SharpGit2.Managed.Tests.References;

/// <summary>
/// Shared setup of the reference writing suites: a sandbox of testrepo, where loose and packed checks only apply
/// to the files backend.
/// </summary>
public abstract class RefsWriteTestBase : SharpGit2RepositoryTestBase
{
    protected const string PackedHeadName = "refs/heads/packed";
    protected const string PackedTestHeadName = "refs/heads/packed-test";
    protected const string LooseTagRefName = "refs/tags/e90810b";

    protected RefsWriteTestBase()
    {
        this.InitSandbox(this.GetType().Name, null, "testrepo");
    }

    protected GitRepository Repo => this.Repository!;

    protected bool IsFiles => RepositoryHasRefFormat(this.Repo, "files");

    protected string RefPath(string name) => Path.Combine(this.Repo.RepositoryPath!, name);

    protected GitObjectID MasterTip => this.Repo.References.Lookup("refs/heads/master").DirectTarget;
}

/// <summary>
/// Deleting references.
/// </summary>
public class RefsDeleteTests : RefsWriteTestBase
{
    [Fact]
    public void PackedLoose()
    {
        // Deleting a reference that is both packed and loose removes both
        if (this.IsFiles)
        {
            Assert.True(File.Exists(this.RefPath(PackedTestHeadName)));
        }

        var reference = this.Repo.References.Lookup(PackedTestHeadName);

        if (this.IsFiles)
        {
            Assert.False(IsPackedReference(reference));
        }

        reference.Delete();

        Assert.ThrowsAny<GitException>(() => this.Repo.References.Lookup(PackedTestHeadName));

        if (this.IsFiles)
        {
            Assert.False(File.Exists(this.RefPath(PackedTestHeadName)));
        }
    }

    [Fact]
    public void PackedOnly()
    {
        const string newRef = "refs/heads/new_ref";
        var id = GitObjectID.Parse("a65fedf39aefe402d3bb6e24df4d4f5fe4547750", GitObjectIDType.SHA1);

        this.Repo.References.Create(newRef, in id, false);

        var reference = this.Repo.References.Lookup(newRef);
        if (this.IsFiles)
        {
            Assert.False(IsPackedReference(reference));
        }

        this.Repo.ReferenceDatabase.Compress();

        reference = this.Repo.References.Lookup(newRef);
        if (this.IsFiles)
        {
            Assert.True(IsPackedReference(reference));
        }

        reference.Delete();
        Assert.False(this.Repo.References.Exists(newRef));
    }

    [Fact]
    public void Remove()
    {
        this.Repo.References.Lookup(PackedTestHeadName);

        this.Repo.References.Remove(PackedTestHeadName);

        Assert.ThrowsAny<GitException>(() => this.Repo.References.Lookup(PackedTestHeadName));
    }

    [Fact]
    public void Head()
    {
        Assert.ThrowsAny<Exception>(() => this.Repo.References.Lookup("HEAD").Delete());
        Assert.True(this.Repo.References.Exists("HEAD"));
    }
}

/// <summary>
/// Overwriting references.
/// </summary>
public class RefsOverwriteTests : RefsWriteTestBase
{
    private const string RefName = "refs/heads/other";
    private const string RefMasterName = "refs/heads/master";
    private const string RefBranchName = "refs/heads/branch";
    private const string RefTestName = "refs/heads/test";

    [Fact]
    public void Symbolic()
    {
        var references = this.Repo.References;

        references.Create(RefBranchName, RefMasterName, false);
        references.Create(RefName, RefBranchName, false);

        var reference = references.Lookup(RefName);
        Assert.Equal(GitReferenceType.Symbolic, reference.ReferenceType);
        Assert.Equal(RefBranchName, reference.SymbolicTarget);

        // it can't be created unless forced
        Assert.Throws<GitExistsException>(() => references.Create(RefName, RefMasterName, false));
        references.Create(RefName, RefMasterName, true);

        reference = references.Lookup(RefName);
        Assert.Equal(GitReferenceType.Symbolic, reference.ReferenceType);
        Assert.Equal(RefMasterName, reference.SymbolicTarget);
    }

    [Fact]
    public void ObjectId()
    {
        var references = this.Repo.References;
        var id = this.MasterTip;

        references.Create(RefName, in id, false);

        id = references.Lookup(RefTestName).DirectTarget;

        // it can't be overwritten unless forced
        Assert.Throws<GitExistsException>(() => references.Create(RefName, in id, false));
        references.Create(RefName, in id, true);

        Assert.Equal(id, references.Lookup(RefName).DirectTarget);
    }

    [Fact]
    public void ObjectIdWithSymbolic()
    {
        var references = this.Repo.References;
        var id = this.MasterTip;

        references.Create(RefName, in id, false);
        Assert.Throws<GitExistsException>(() => references.Create(RefName, RefMasterName, false));
        references.Create(RefName, RefMasterName, true);

        var reference = references.Lookup(RefName);
        Assert.Equal(GitReferenceType.Symbolic, reference.ReferenceType);
        Assert.Equal(RefMasterName, reference.SymbolicTarget);
    }

    [Fact]
    public void SymbolicWithObjectId()
    {
        var references = this.Repo.References;
        var id = this.MasterTip;

        references.Create(RefName, RefMasterName, false);
        Assert.Throws<GitExistsException>(() => references.Create(RefName, in id, false));
        references.Create(RefName, in id, true);

        var reference = references.Lookup(RefName);
        Assert.Equal(GitReferenceType.Direct, reference.ReferenceType);
        Assert.Equal(id, reference.DirectTarget);
    }
}

/// <summary>
/// Packing references (<see cref="GitReferenceDatabase.Compress"/>).
/// </summary>
public class RefsPackTests : RefsWriteTestBase
{
    [Fact]
    public void Empty()
    {
        if (!this.IsFiles)
        {
            Assert.Skip("Only the files backend has a refs folder");
        }

        // pack with an empty folder in refs/heads
        Directory.CreateDirectory(Path.Combine(this.Repo.RepositoryPath!, "refs/heads/empty_dir"));

        this.Repo.ReferenceDatabase.Compress();
    }

    [Fact]
    public void Loose()
    {
        if (!this.IsFiles)
        {
            Assert.Skip("Only the files backend has loose references");
        }

        var reference = this.Repo.References.Lookup(LooseTagRefName);
        Assert.False(IsPackedReference(reference));
        Assert.Equal(LooseTagRefName, reference.ReferenceName);

        // This also packs the loose "point_to_blob" weak tag
        this.Repo.ReferenceDatabase.Compress();

        Assert.True(File.Exists(this.RefPath("packed-refs")));

        reference = this.Repo.References.Lookup(LooseTagRefName);
        Assert.True(IsPackedReference(reference));
        Assert.Equal(LooseTagRefName, reference.ReferenceName);

        Assert.False(File.Exists(this.RefPath(LooseTagRefName)));
    }

    [Fact]
    public void Symbolic()
    {
        var head = this.Repo.References.NameToId("HEAD");

        for (int i = 0; i < 100; ++i)
        {
            this.Repo.References.Create($"refs/heads/symbolic-{i:D3}", "refs/heads/master", false);
            this.Repo.References.Create($"refs/heads/direct-{i:D3}", in head, false);
        }

        this.Repo.ReferenceDatabase.Compress();

        // symbolic references aren't packed; all of them are still there
        for (int i = 0; i < 100; ++i)
        {
            Assert.Equal("refs/heads/master", this.Repo.References.Lookup($"refs/heads/symbolic-{i:D3}").SymbolicTarget);
            Assert.Equal(head, this.Repo.References.Lookup($"refs/heads/direct-{i:D3}").DirectTarget);
        }
    }
}

/// <summary>
/// Renaming references.
/// </summary>
public class RefsRenameTests : RefsWriteTestBase
{
    private const string RefOneName = "refs/heads/one/branch";
    private const string RefOneNameNew = "refs/heads/two/branch";
    private const string RefTwoName = "refs/heads/two";
    private const string RefTwoNameNew = "refs/heads/two/two";

    public RefsRenameTests()
    {
        this.Repo.SetIdentity("me", "foo@example.com");
    }

    [Fact]
    public void Loose()
    {
        const string newName = "refs/tags/Nemo/knows/refs.kung-fu";

        Assert.False(File.Exists(this.RefPath(newName)));

        var reference = this.Repo.References.Lookup(LooseTagRefName);
        if (this.IsFiles)
        {
            Assert.False(IsPackedReference(reference));
        }

        var renamed = reference.Rename(newName, false);
        Assert.Equal(newName, renamed.ReferenceName);

        Assert.ThrowsAny<GitException>(() => this.Repo.References.Lookup(LooseTagRefName));

        var lookedUp = this.Repo.References.Lookup(newName);
        Assert.Equal(newName, lookedUp.ReferenceName);

        if (this.IsFiles)
        {
            Assert.False(IsPackedReference(lookedUp));
            Assert.False(IsPackedReference(renamed));
            Assert.True(File.Exists(this.RefPath(newName)));
        }
    }

    [Fact]
    public void Packed()
    {
        const string brandNewName = "refs/heads/brand_new_name";

        if (this.IsFiles)
        {
            Assert.False(File.Exists(this.RefPath(PackedHeadName)));
        }

        var reference = this.Repo.References.Lookup(PackedHeadName);
        if (this.IsFiles)
        {
            Assert.True(IsPackedReference(reference));
        }

        var renamed = reference.Rename(brandNewName, false);
        Assert.Equal(brandNewName, renamed.ReferenceName);

        Assert.ThrowsAny<GitException>(() => this.Repo.References.Lookup(PackedHeadName));

        var lookedUp = this.Repo.References.Lookup(brandNewName);
        Assert.Equal(brandNewName, lookedUp.ReferenceName);

        // the ref is loose now
        if (this.IsFiles)
        {
            Assert.False(IsPackedReference(lookedUp));
            Assert.False(IsPackedReference(renamed));
            Assert.True(File.Exists(this.RefPath(brandNewName)));
        }
    }

    [Fact]
    public void PackedDoesNotPackOthers()
    {
        const string brandNewName = "refs/heads/brand_new_name";

        if (this.IsFiles)
        {
            Assert.True(File.Exists(this.RefPath(PackedTestHeadName)));
            Assert.False(IsPackedReference(this.Repo.References.Lookup(PackedTestHeadName)));
        }

        var reference = this.Repo.References.Lookup(PackedHeadName);
        if (this.IsFiles)
        {
            Assert.True(IsPackedReference(reference));
        }

        reference.Rename(brandNewName, false);

        var other = this.Repo.References.Lookup(PackedTestHeadName);
        if (this.IsFiles)
        {
            Assert.False(IsPackedReference(other));
            Assert.True(File.Exists(this.RefPath(PackedTestHeadName)));
        }
    }

    [Fact]
    public void NameCollision()
    {
        var reference = this.Repo.References.Lookup(PackedHeadName);

        // The target name already exists, so renaming fails
        Assert.Throws<GitExistsException>(() => reference.Rename(PackedTestHeadName, false));

        // A failed rename doesn't corrupt the reference's state
        Assert.Equal(PackedHeadName, this.Repo.References.Lookup(PackedHeadName).ReferenceName);
    }

    [Fact]
    public void InvalidName()
    {
        var reference = this.Repo.References.Lookup(PackedTestHeadName);

        Assert.Throws<GitInvalidReferenceNameException>(() => reference.Rename("Hello! I'm a very invalid name.", false));

        // Only an ALL_CAPS_AND_UNDERSCORES name may be placed outside the refs hierarchy
        Assert.Throws<GitInvalidReferenceNameException>(() => reference.Rename("i-will-sudo-you", false));

        Assert.Equal(PackedTestHeadName, this.Repo.References.Lookup(PackedTestHeadName).ReferenceName);
    }

    [Fact]
    public void ForceLoosePacked()
    {
        var reference = this.Repo.References.Lookup(PackedHeadName);
        var id = reference.DirectTarget;

        reference.Rename(PackedTestHeadName, true);

        var renamed = this.Repo.References.Lookup(PackedTestHeadName);
        Assert.Equal(PackedTestHeadName, renamed.ReferenceName);
        Assert.Equal(id, renamed.DirectTarget);

        Assert.ThrowsAny<GitException>(() => this.Repo.References.Lookup(PackedHeadName));
    }

    [Fact]
    public void ForceLoose()
    {
        var reference = this.Repo.References.Lookup("refs/heads/br2");
        var id = reference.DirectTarget;

        reference.Rename("refs/heads/test", true);

        var renamed = this.Repo.References.Lookup("refs/heads/test");
        Assert.Equal("refs/heads/test", renamed.ReferenceName);
        Assert.Equal(id, renamed.DirectTarget);

        Assert.ThrowsAny<GitException>(() => this.Repo.References.Lookup("refs/heads/br2"));
    }

    [Fact]
    public void Overwrite()
    {
        var id = this.MasterTip;

        this.Repo.References.Create(RefOneName, in id, false);
        this.Repo.References.Create(RefTwoName, in id, false);

        this.Repo.ReferenceDatabase.Compress();

        // refs/heads/two/branch can't exist next to refs/heads/two
        Assert.ThrowsAny<GitException>(() => this.Repo.References.Create(RefOneNameNew, in id, false));
        Assert.ThrowsAny<GitException>(() => this.Repo.References.Lookup(RefOneNameNew));
    }

    [Fact]
    public void Prefix()
    {
        var id = this.MasterTip;

        this.Repo.References.Create(RefTwoName, in id, false);

        // A reference can be renamed to a new name that starts with the old name
        this.Repo.References.Lookup(RefTwoName).Rename(RefTwoNameNew, false);

        Assert.Equal(RefTwoNameNew, this.Repo.References.Lookup(RefTwoNameNew).ReferenceName);
        Assert.ThrowsAny<GitException>(() => this.Repo.References.Lookup(RefTwoName));
    }

    [Fact]
    public void MoveUp()
    {
        var id = this.MasterTip;

        this.Repo.References.Create(RefTwoNameNew, in id, false);

        // can be renamed upward in the reference tree
        this.Repo.References.Lookup(RefTwoNameNew).Rename(RefTwoName, false);

        Assert.Equal(RefTwoName, this.Repo.References.Lookup(RefTwoName).ReferenceName);
        Assert.ThrowsAny<GitException>(() => this.Repo.References.Lookup(RefTwoNameNew));
    }
}

/// <summary>
/// Setting the target of references, through the <see cref="GitReference.SetTarget(in GitObjectID, string?)"/>
/// overloads.
/// </summary>
public class RefsSetterTests : RefsWriteTestBase
{
    private const string RefName = "refs/heads/other";
    private const string RefMasterName = "refs/heads/master";
    private const string RefTestName = "refs/heads/test";

    [Fact]
    public void UpdateDirect()
    {
        var master = this.Repo.References.Lookup(RefMasterName);
        Assert.Equal(GitReferenceType.Direct, master.ReferenceType);
        var id = master.DirectTarget;

        var test = this.Repo.References.Lookup(RefTestName);
        Assert.Equal(GitReferenceType.Direct, test.ReferenceType);

        test.SetTarget(in id);

        test = this.Repo.References.Lookup(RefTestName);
        Assert.Equal(GitReferenceType.Direct, test.ReferenceType);
        Assert.Equal(id, test.DirectTarget);
    }

    [Fact]
    public void UpdateSymbolic()
    {
        var head = this.Repo.References.Lookup("HEAD");
        Assert.Equal(GitReferenceType.Symbolic, head.ReferenceType);
        Assert.Equal(RefMasterName, head.SymbolicTarget);

        head.SetTarget(RefTestName);

        head = this.Repo.References.Lookup("HEAD");
        Assert.Equal(GitReferenceType.Symbolic, head.ReferenceType);
        Assert.Equal(RefTestName, head.SymbolicTarget);
    }

    [Fact]
    public void CannotUpdateDirectWithSymbolic()
    {
        var master = this.Repo.References.Lookup(RefMasterName);
        Assert.Equal(GitReferenceType.Direct, master.ReferenceType);

        Assert.Throws<InvalidOperationException>(() => master.SetTarget(RefName));
    }

    [Fact]
    public void CannotUpdateSymbolicWithDirect()
    {
        var id = this.MasterTip;

        var reference = this.Repo.References.Create(RefName, RefMasterName, false);

        Assert.Throws<InvalidOperationException>(() => reference.SetTarget(in id));
    }
}
