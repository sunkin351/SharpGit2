namespace SharpGit2.Benchmarks;

using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Filters;

/// <summary>
/// Marks a benchmark as only runnable on non-Windows platforms. Requires <see cref="UnixOnlyConfig"/> on the class.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class UnixOnlyAttribute : Attribute;

public sealed class UnixOnlyConfig : ManualConfig
{
    public UnixOnlyConfig()
    {
        this.AddFilter(new SimpleFilter(benchmark =>
            !OperatingSystem.IsWindows()
            || !benchmark.Descriptor.WorkloadMethod.IsDefined(typeof(UnixOnlyAttribute), false)));
    }
}
