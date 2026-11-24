using SharpGit2.Managed.ObjectDB;

namespace SharpGit2.Managed.Tests.ObjectDB;

/// <summary>
/// Refreshing the pack backend must forget packs that were removed from the pack folder.
/// </summary>
public sealed class PackBackendRefreshTests : SharpGit2RepositoryTestBase
{
    private readonly string objectsDirectory;
    private readonly string packDirectory;
    private readonly string[] packNames;
    private readonly IGitObjectDatabaseBackend backend;

    public PackBackendRefreshTests()
    {
        this.objectsDirectory = Directory.CreateTempSubdirectory("SharpGit2-PackRefresh-").FullName;
        this.packDirectory = Path.Combine(this.objectsDirectory, "pack");
        Directory.CreateDirectory(this.packDirectory);

        // The multi-pack-index is left out on purpose; packs it lists are not swept.
        string source = Fixture("testrepo.git/objects/pack");
        foreach (string file in Directory.EnumerateFiles(source, "pack-*"))
        {
            File.Copy(file, Path.Combine(this.packDirectory, Path.GetFileName(file)));
        }

        this.packNames = Directory.EnumerateFiles(this.packDirectory, "*.idx")
            .Select(x => Path.GetFileNameWithoutExtension(x))
            .Order(StringComparer.Ordinal)
            .ToArray();

        this.backend = GitObjectDatabase.PackBackend(this.objectsDirectory, new GitObjectDatabasePackBackendOptions(GitObjectIDType.SHA1));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            this.backend.Dispose();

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

    private HashSet<GitObjectID> ObjectsOf(string packName)
    {
        using var single = GitObjectDatabase.OnePackBackend(
            Path.Combine(this.packDirectory, packName + ".idx"),
            new GitObjectDatabasePackBackendOptions(GitObjectIDType.SHA1));

        return [.. single];
    }

    private void DeletePack(string packName)
    {
        File.Delete(Path.Combine(this.packDirectory, packName + ".idx"));
        File.Delete(Path.Combine(this.packDirectory, packName + ".pack"));
    }

    // Returns the objects that only exist in the given pack.
    private HashSet<GitObjectID> ObjectsOnlyIn(string packName)
    {
        var only = this.ObjectsOf(packName);

        foreach (string other in this.packNames.Where(x => x != packName))
        {
            only.ExceptWith(this.ObjectsOf(other));
        }

        return only;
    }

    [FactOnUnix(DisplayName = "Refresh forgets objects of packs that were removed")]
    public void RefreshForgetsRemovedPacks()
    {
        Assert.NotEmpty(this.packNames);

        string removed = this.packNames[0];
        var gone = this.ObjectsOnlyIn(removed);
        var kept = this.packNames.Skip(1).SelectMany(this.ObjectsOf).ToHashSet();

        Assert.NotEmpty(gone);
        Assert.NotEmpty(kept);

        // Looking an object up also makes the pack the backend's most recently used one.
        foreach (var id in gone)
        {
            Assert.True(this.backend.Exists(in id));
        }

        this.DeletePack(removed);
        this.backend.Refresh();

        foreach (var id in gone)
        {
            Assert.False(this.backend.Exists(in id));
        }

        foreach (var id in kept)
        {
            Assert.True(this.backend.Exists(in id));
        }

        Assert.DoesNotContain(this.backend, id => gone.Contains(id));
    }

    [FactOnUnix(DisplayName = "Refresh does not close a removed pack that another backend still holds")]
    public void RefreshLeavesSharedPacksOpen()
    {
        string removed = this.packNames[0];
        var gone = this.ObjectsOnlyIn(removed);
        Assert.NotEmpty(gone);

        // Shares the backend's pack file through the pack cache.
        using var holder = GitObjectDatabase.OnePackBackend(
            Path.Combine(this.packDirectory, removed + ".idx"),
            new GitObjectDatabasePackBackendOptions(GitObjectIDType.SHA1));

        this.DeletePack(removed);
        this.backend.Refresh();

        foreach (var id in gone)
        {
            Assert.False(this.backend.Exists(in id));
            Assert.True(holder.Exists(in id));
        }
    }

    [Fact(DisplayName = "Refresh keeps all packs while none were removed")]
    public void RefreshKeepsExistingPacks()
    {
        var all = this.packNames.SelectMany(this.ObjectsOf).ToHashSet();

        this.backend.Refresh();
        this.backend.Refresh();

        foreach (var id in all)
        {
            Assert.True(this.backend.Exists(in id));
        }
    }
}
