namespace SharpGit2.Managed.Tests.Objects;

/// <summary>
/// Object lookups for SHA-1 (<see cref="ObjectLookupSha1Tests"/>) and SHA-256
/// (<see cref="ObjectLookupSha256Tests"/>).
/// </summary>
/// <remarks>
/// A missing object is a <see cref="GitObjectNotFoundException"/>, and an object of the wrong type a
/// <see cref="GitObjectDatabaseException"/> (as for prefix lookups, see <see cref="ObjectLookupPrefixTests"/>),
/// so the caller can tell the two apart.
/// </remarks>
public abstract class ObjectLookupTests : SharpGit2RepositoryTestBase
{
    private readonly string looseObject;
    private readonly string commit;
    private readonly string looseCommit;
    private readonly string wrongHashCommit;

    protected ObjectLookupTests(string fixture, string commit, string looseCommit, string wrongHashCommit)
    {
        this.InitSandbox(this.GetType().Name, null, fixture);
        this.commit = commit;
        this.looseCommit = looseCommit;
        this.wrongHashCommit = wrongHashCommit;
        this.looseObject = Path.Combine(this.Repo.RepositoryPath!, "objects", looseCommit[..2], looseCommit[2..]);
    }

    private GitRepository Repo => this.Repository!;

    private GitObjectID Id(string hex) => GitObjectID.Parse(hex, this.Repo.ObjectIdType);

    [Fact]
    public void LookupWrongType()
    {
        var id = this.Id(this.commit);

        Assert.Throws<GitObjectDatabaseException>(() => this.Repo.Objects.Lookup(in id, GitObjectType.Tag));
    }

    [Fact]
    public void LookupNonexisting()
    {
        var id = this.Id(string.Concat(Enumerable.Repeat("deadbeef", this.Repo.ObjectIdType.HexSize / 8)));

        Assert.Throws<GitObjectNotFoundException>(() => this.Repo.Objects.Lookup(in id));
        Assert.False(this.Repo.Objects.TryLookup(in id, out _));
    }

    [Fact]
    public void LookupWrongTypeByAbbreviatedId()
    {
        Assert.True(GitObjectID.TryParsePrefix(this.commit.AsSpan(0, 7), out var id, out ushort length, this.Repo.ObjectIdType));

        Assert.Throws<GitObjectDatabaseException>(() => this.Repo.Objects.LookupPrefix(in id, length, GitObjectType.Tag));
    }

    // The type is checked when the object comes
    // from the cache too
    [Fact]
    public void LookupWrongTypeEventually()
    {
        var id = this.Id(this.commit);

        Assert.IsType<GitCommit>(this.Repo.Objects.Lookup(in id, GitObjectType.Commit));
        Assert.Throws<GitObjectDatabaseException>(() => this.Repo.Objects.Lookup(in id, GitObjectType.Tag));
    }

    [Fact]
    public void LookupCorruptObject()
    {
        var id = this.Id(this.looseCommit);
        byte[] contents = File.ReadAllBytes(this.looseObject);

        File.SetAttributes(this.looseObject, FileAttributes.Normal);

        // Corrupt and try to read the object
        for (int i = 0; i < contents.Length; i++)
        {
            contents[i] ^= 0x1;
            File.WriteAllBytes(this.looseObject, contents);
            Assert.ThrowsAny<Exception>(() => this.Repo.Objects.Lookup(in id, GitObjectType.Commit));
            contents[i] ^= 0x1;
        }

        // Restores the original content, and checks the object can be read
        File.WriteAllBytes(this.looseObject, contents);
        Assert.IsType<GitCommit>(this.Repo.Objects.Lookup(in id, GitObjectType.Commit));
    }

    [Fact]
    public void LookupObjectWithWrongHash()
    {
        var id = this.Id(this.wrongHashCommit);

        // Copies the object to a path whose name has the wrong hash
        File.Copy(this.looseObject, Path.Combine(Path.GetDirectoryName(this.looseObject)!, this.wrongHashCommit[2..]));

        // Lookup fails because the hash doesn't match
        var exception = Assert.Throws<GitObjectDatabaseException>(() => this.Repo.Objects.Lookup(in id, GitObjectType.Commit));
        Assert.Contains("mismatch", exception.Message);

        // Disable verification and try again
        GitOptions.OverrideForThread(new NoHashVerification());

        try
        {
            Assert.IsType<GitCommit>(this.Repo.Objects.Lookup(in id, GitObjectType.Commit));
        }
        finally
        {
            GitOptions.OverrideForThread(null);
        }
    }

    private sealed class NoHashVerification : GitOptions.IOverride
    {
        public bool? StrictHashVerification => false;
    }
}

public sealed class ObjectLookupSha1Tests() : ObjectLookupTests(
    "testrepo.git",
    "e90810b8df3e80c413d903f631643c716887138d",
    "8e73b769e97678d684b809b163bebdae2911720f",
    "8e73b769e97678d684b809b163bebdae2911720e")
{
    [Fact]
    public void LookupShortObject()
    {
        var id = GitObjectID.Parse("bf3d798a12d2bd09a73b1bbdec6fde6f9836f9ac", GitObjectIDType.SHA1);

        Assert.ThrowsAny<Exception>(() => this.Repository!.Objects.Lookup(in id, GitObjectType.Blob));
    }
}

public sealed class ObjectLookupSha256Tests() : ObjectLookupTests(
    "testrepo_256.git",
    "4d46d9719e425ef2dfb5bfba098d0b62e21b2b92d0731892eef70db0870e3744",
    "5ca8959deb2b8327458e0344523eb1ddeeef4bce03e35864640b452f84d26848",
    "5ca8959deb2b8327458e0344523eb1ddeeef4bce03e35864640b452f84d26840");
