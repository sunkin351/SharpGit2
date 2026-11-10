using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

using SharpGit2Benchmarks.LibGit2;
using SharpGit2Benchmarks.LibGit2.Native;

using static SharpGit2Benchmarks.LibGit2.GitNativeApi;

// SharpGit2.Managed has types with the same names as the native bindings
// (GitDiffDelta, GitDiffOptionFlags, ...), so only import what is needed.
using XDiff = SharpGit2.Managed.Diff.XDiff;
using XDiffFlags = SharpGit2.Managed.Diff.XDiffFlags;

namespace SharpGit2Benchmarks;

/// <summary>
/// Compares the managed diff algorithms with libgit2's on the same inputs.
/// </summary>
/// <remarks>
/// <para>
/// The native side goes through <c>git_diff_buffers</c>; the managed side calls
/// <see cref="XDiff"/> directly, because SharpGit2 has no public buffer-diff API yet.
/// <c>git_diff_buffers</c> does a little extra work around xdiff (binary detection,
/// building the delta and line structs), so for now the native numbers include some
/// overhead the managed ones don't. Once the public API exists, only
/// <see cref="RunManaged"/> needs to change.
/// </para>
/// <para>
/// Both sides use libgit2's defaults: 3 context lines, no inter-hunk context, and
/// function names in hunk headers. Both only count lines, so the result measures the
/// diff itself rather than output handling. Setup checks that both sides produce
/// the same counts.
/// </para>
/// <para>
/// libgit2 has no histogram option, so histogram is measured on the managed side only.
/// </para>
/// </remarks>
[SimpleJob]
[MemoryDiagnoser]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory, BenchmarkLogicalGroupRule.ByParams)]
[CategoriesColumn]
public unsafe class DiffAlgorithmBenchmarks
{
    private static readonly XDiff.EmitConfiguration<byte> ManagedConfig = new()
    {
        ContextLength = 3,
        InterHunkContextLength = 0,
        Flags = XDiff.EmitConfigFlags.EmitFuncNames,
    };

    private readonly CountingEmitter _emitter = new();
    private byte[] _old = null!, _new = null!;

    [ParamsAllValues]
    public DiffScenario Scenario { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        (this._old, this._new) = DiffBenchmarkInputs.Create(this.Scenario);

        // A speed comparison only means something if both sides did the same work
        this.VerifySameResult(XDiffFlags.None, GitDiffOptionFlags.Normal);
        this.VerifySameResult(XDiffFlags.NeedMinimal, GitDiffOptionFlags.Minimal);
        this.VerifySameResult(XDiffFlags.PatienceDiff, GitDiffOptionFlags.Patience);
    }

    [Benchmark(Baseline = true)]
    [BenchmarkCategory("myers")]
    public DiffCounts Myers_Native() => this.RunNative(GitDiffOptionFlags.Normal);

    [Benchmark]
    [BenchmarkCategory("myers")]
    public DiffCounts Myers_Managed() => this.RunManaged(XDiffFlags.None);

    [Benchmark(Baseline = true)]
    [BenchmarkCategory("minimal")]
    public DiffCounts Minimal_Native() => this.RunNative(GitDiffOptionFlags.Minimal);

    [Benchmark]
    [BenchmarkCategory("minimal")]
    public DiffCounts Minimal_Managed() => this.RunManaged(XDiffFlags.NeedMinimal);

    [Benchmark(Baseline = true)]
    [BenchmarkCategory("patience")]
    public DiffCounts Patience_Native() => this.RunNative(GitDiffOptionFlags.Patience);

    [Benchmark]
    [BenchmarkCategory("patience")]
    public DiffCounts Patience_Managed() => this.RunManaged(XDiffFlags.PatienceDiff);

    [Benchmark]
    [BenchmarkCategory("histogram")]
    public DiffCounts Histogram_Managed() => this.RunManaged(XDiffFlags.HistogramDiff);

    private DiffCounts RunManaged(XDiffFlags flags)
    {
        this._emitter.Counts = default;

        XDiff.RunDiff(this._old, this._new, flags, ManagedConfig, this._emitter);

        return this._emitter.Counts;
    }

    private DiffCounts RunNative(GitDiffOptionFlags flags)
    {
        var options = new GitDiffOptions
        {
            Flags = flags,
            ContextLines = 3,
            InterhunkLines = 0,
        };

        DiffCounts counts = default;

        fixed (byte* oldBuffer = this._old, newBuffer = this._new)
        {
            Git2.ThrowIfError(git_diff_buffers(
                oldBuffer,
                (nuint)this._old.Length,
                null,
                newBuffer,
                (nuint)this._new.Length,
                null,
                &options,
                null,
                null,
                &CountNativeHunk,
                &CountNativeLine,
                (nint)(&counts)));
        }

        return counts;
    }

    private void VerifySameResult(XDiffFlags managedFlags, GitDiffOptionFlags nativeFlags)
    {
        DiffCounts managed = this.RunManaged(managedFlags);
        DiffCounts native = this.RunNative(nativeFlags);

        if (managed != native)
        {
            throw new InvalidOperationException(
                $"{this.Scenario} with {nativeFlags}: managed produced {managed}, libgit2 produced {native}.");
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int CountNativeHunk(GitDiffDelta* delta, GitDiffHunk* hunk, nint payload)
    {
        ((DiffCounts*)payload)->Hunks += 1;
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int CountNativeLine(GitDiffDelta* delta, GitDiffHunk* hunk, GitDiffLine* line, nint payload)
    {
        var counts = (DiffCounts*)payload;

        switch (line->Origin)
        {
            case GitDiffLineType.Addition:
                counts->Added += 1;
                break;
            case GitDiffLineType.Deletion:
                counts->Removed += 1;
                break;
            case GitDiffLineType.Context:
                counts->Context += 1;
                break;
        }

        return 0;
    }

    /// <summary>
    /// Counts what a diff produced. Returned from each benchmark so the work can't be
    /// optimized away, and used to check that both sides agree.
    /// </summary>
    public record struct DiffCounts(int Hunks, int Added, int Removed, int Context);

    private sealed class CountingEmitter : XDiff.IEmitCallbacks<byte>
    {
        public DiffCounts Counts;

        // EmitHunk is left as the default, which formats the header like libgit2 does.

        public void EmitLine(XDiff.EmitLineType lineType, ReadOnlySpan<byte> line)
        {
            switch (lineType)
            {
                case XDiff.EmitLineType.Added:
                    this.Counts.Added += 1;
                    break;
                case XDiff.EmitLineType.Removed:
                    this.Counts.Removed += 1;
                    break;
                case XDiff.EmitLineType.Context:
                    this.Counts.Context += 1;
                    break;
                case XDiff.EmitLineType.HunkDescription:
                    this.Counts.Hunks += 1;
                    break;
            }
        }
    }
}
