using SharpGit2.Managed.ObjectDB;

namespace SharpGit2.Managed.Tests.ObjectDB;

/// <summary>
/// The order backends are consulted in: higher priorities first, and for equal priorities alternates before the
/// repository's own backends, otherwise in the order they were added.
/// </summary>
public sealed class BackendOrderTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), nameof(BackendOrderTests) + "_" + Guid.NewGuid().ToString("N"));
    private readonly GitObjectDatabase odb = new(GitObjectIDType.SHA1);

    public BackendOrderTests()
    {
        Directory.CreateDirectory(this.directory);
    }

    public void Dispose()
    {
        this.odb.Dispose();
        Directory.Delete(this.directory, true);
    }

    private IGitObjectDatabaseBackend NewBackend() =>
        GitObjectDatabase.LooseBackend(this.directory, new GitObjectDatabaseLooseBackendOptions { ObjectIdType = GitObjectIDType.SHA1 });

    private void AssertOrder(params IGitObjectDatabaseBackend[] expected)
    {
        Assert.Equal(expected.Length, this.odb.BackendCount);

        for (int i = 0; i < expected.Length; ++i)
        {
            Assert.Same(expected[i], this.odb[i]);
        }
    }

    [Fact(DisplayName = "Higher priorities are consulted first, whatever order they were added in")]
    public void HigherPriorityFirst()
    {
        var low = this.NewBackend();
        var high = this.NewBackend();
        var middle = this.NewBackend();
        var lowest = this.NewBackend();

        this.odb.AddBackend(low, 1);
        this.odb.AddBackend(high, 3);
        this.odb.AddBackend(middle, 2);
        this.odb.AddBackend(lowest, -5);

        this.AssertOrder(high, middle, low, lowest);
    }

    [Fact(DisplayName = "Extreme priorities don't overflow")]
    public void ExtremePriorities()
    {
        var min = this.NewBackend();
        var max = this.NewBackend();
        var zero = this.NewBackend();

        this.odb.AddBackend(min, int.MinValue);
        this.odb.AddBackend(max, int.MaxValue);
        this.odb.AddBackend(zero, 0);

        this.AssertOrder(max, zero, min);
    }

    [Fact(DisplayName = "Backends of equal rank stay in the order they were added in")]
    public void EqualPriorityIsStable()
    {
        // More than the 16 elements List<T>.Sort() would insertion sort, which would keep the order by accident
        var backends = Enumerable.Range(0, 40).Select(_ => this.NewBackend()).ToArray();

        foreach (var backend in backends)
        {
            this.odb.AddBackend(backend, 5);
        }

        this.AssertOrder(backends);
    }

    [Fact(DisplayName = "Among equal priorities, alternates come before the repository's own backends")]
    public void AlternatesFirstOnTies()
    {
        var primary1 = this.NewBackend();
        var alternate1 = this.NewBackend();
        var primary2 = this.NewBackend();
        var alternate2 = this.NewBackend();

        this.odb.AddBackend(primary1, 2);
        this.odb.AddAlternate(alternate1, 2);
        this.odb.AddBackend(primary2, 2);
        this.odb.AddAlternate(alternate2, 2);

        this.AssertOrder(alternate1, alternate2, primary1, primary2);
    }

    [Fact(DisplayName = "Priority outranks whether a backend is an alternate")]
    public void PriorityOutranksAlternate()
    {
        var lowPrimary = this.NewBackend();
        var highPrimary = this.NewBackend();
        var lowAlternate = this.NewBackend();
        var highAlternate = this.NewBackend();

        this.odb.AddBackend(lowPrimary, 1);
        this.odb.AddAlternate(lowAlternate, 1);
        this.odb.AddBackend(highPrimary, 2);
        this.odb.AddAlternate(highAlternate, 2);

        this.AssertOrder(highAlternate, highPrimary, lowAlternate, lowPrimary);
    }

    [Fact(DisplayName = "The default backends put the pack backend ahead of the loose backend")]
    public void DefaultBackends()
    {
        Directory.CreateDirectory(Path.Combine(this.directory, "pack"));

        using var defaults = new GitObjectDatabase(this.directory, GitObjectIDType.SHA1);

        Assert.Equal(2, defaults.BackendCount);
        Assert.Equal("GitOdbPackBackend", defaults[0].GetType().Name);
        Assert.Equal("GitOdbLooseBackend", defaults[1].GetType().Name);
    }

    // The following tests cover the ordering of several backends

    [Fact(DisplayName = "libgit2 sorting: basic backends")]
    public void LibGit2BasicBackendsSorting()
    {
        // (position it should end up at, priority)
        var spec = new (int Position, int Priority)[] { (0, 5), (2, 3), (1, 4), (3, 1) };
        var byPosition = new IGitObjectDatabaseBackend[spec.Length];

        foreach (var (position, priority) in spec)
        {
            byPosition[position] = this.NewBackend();
            this.odb.AddBackend(byPosition[position], priority);
        }

        this.AssertOrder(byPosition);
    }

    [Fact(DisplayName = "libgit2 sorting: alternate backends")]
    public void LibGit2AlternateBackendsSorting()
    {
        var spec = new (int Position, int Priority, bool Alternate)[]
        {
            (1, 5, false), (5, 3, false), (3, 4, false), (7, 1, false),
            (0, 5, true), (4, 3, true), (2, 4, true), (6, 1, true)
        };
        var byPosition = new IGitObjectDatabaseBackend[spec.Length];

        foreach (var (position, priority, alternate) in spec)
        {
            byPosition[position] = this.NewBackend();

            if (alternate)
            {
                this.odb.AddAlternate(byPosition[position], priority);
            }
            else
            {
                this.odb.AddBackend(byPosition[position], priority);
            }
        }

        this.AssertOrder(byPosition);
    }

    [Fact(DisplayName = "libgit2 sorting: default backend priorities can be overridden")]
    public void LibGit2OverrideDefaultBackendPriority()
    {
        Directory.CreateDirectory(Path.Combine(this.directory, "pack"));

        GitOptions.OverrideForThread(new PriorityOverrides { LooseDatabasePriority = 5, PackedDatabasePriority = 3 });
        try
        {
            using var overridden = new GitObjectDatabase(this.directory, GitObjectIDType.SHA1);

            Assert.Equal(2, overridden.BackendCount);
            Assert.Equal("GitOdbLooseBackend", overridden[0].GetType().Name);
            Assert.Equal("GitOdbPackBackend", overridden[1].GetType().Name);
        }
        finally
        {
            GitOptions.OverrideForThread(null);
        }
    }

    private sealed class PriorityOverrides : GitOptions.IOverride
    {
        public int? LooseDatabasePriority { get; set; }
        public int? PackedDatabasePriority { get; set; }
    }
}
