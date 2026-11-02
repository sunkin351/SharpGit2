using SharpGit2.Managed.ObjectDB;

namespace SharpGit2.Managed.Tests.ObjectDB;

/// <summary>
/// A multi-pack-index is an optimization, so the pack backend must cope with it being absent, broken or removed.
/// </summary>
public sealed class PackBackendMultiPackIndexTests : SharpGit2RepositoryTestBase
{
    private readonly string objectsDirectory;
    private readonly string midxPath;
    private readonly List<IGitObjectDatabaseBackend> backends = [];

    public PackBackendMultiPackIndexTests()
    {
        this.objectsDirectory = Directory.CreateTempSubdirectory("SharpGit2-PackMidx-").FullName;
        string packDirectory = Path.Combine(this.objectsDirectory, "pack");
        Directory.CreateDirectory(packDirectory);

        foreach (string file in Directory.EnumerateFiles(Fixture("testrepo.git/objects/pack")))
        {
            File.Copy(file, Path.Combine(packDirectory, Path.GetFileName(file)));
        }

        this.midxPath = Path.Combine(packDirectory, "multi-pack-index");
        Assert.True(File.Exists(this.midxPath));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            foreach (var backend in this.backends)
            {
                backend.Dispose();
            }

            try
            {
                Directory.Delete(this.objectsDirectory, true);
            }
            catch (DirectoryNotFoundException)
            {
            }
        }

        base.Dispose(disposing);
    }

    private IGitObjectDatabaseBackend OpenBackend()
    {
        var backend = GitObjectDatabase.PackBackend(this.objectsDirectory, new GitObjectDatabasePackBackendOptions(GitObjectIDType.SHA1));
        this.backends.Add(backend);
        return backend;
    }

    private static void AssertFindsPackedObjects(IGitObjectDatabaseBackend backend)
    {
        foreach (string objectId in PackBackendRepositoryTests.PackedObjects)
        {
            var id = GitObjectID.Parse(objectId);
            Assert.True(backend.Exists(in id));
        }
    }

    [Fact(DisplayName = "A corrupt multi-pack-index is ignored")]
    public void CorruptMultiPackIndexIsIgnored()
    {
        File.WriteAllBytes(this.midxPath, new byte[64]);

        var backend = this.OpenBackend();
        backend.Refresh();

        AssertFindsPackedObjects(backend);
    }

    [FactOnUnix(DisplayName = "A multi-pack-index which becomes corrupt is dropped")]
    public void MultiPackIndexWhichBecomesCorruptIsDropped()
    {
        var backend = this.OpenBackend();
        AssertFindsPackedObjects(backend);

        File.Delete(this.midxPath);
        File.WriteAllBytes(this.midxPath, new byte[64]);
        backend.Refresh();

        AssertFindsPackedObjects(backend);
    }

    [FactOnUnix(DisplayName = "A removed multi-pack-index is dropped")]
    public void RemovedMultiPackIndexIsDropped()
    {
        var backend = this.OpenBackend();
        AssertFindsPackedObjects(backend);

        File.Delete(this.midxPath);
        backend.Refresh();

        AssertFindsPackedObjects(backend);
    }
}
