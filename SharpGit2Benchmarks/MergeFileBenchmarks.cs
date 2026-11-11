using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

using SharpGit2Benchmarks.LibGit2;

using static SharpGit2Benchmarks.LibGit2.GitNativeApi;

using ManagedMergeFile = SharpGit2.Managed.Merge.GitMergeFile;
using ManagedMergeFileFlags = SharpGit2.Managed.Merge.GitMergeFileFlags;
using ManagedMergeFileInput = SharpGit2.Managed.Merge.GitMergeFileInput;
using ManagedMergeFileOptions = SharpGit2.Managed.Merge.GitMergeFileOptions;
using NativeMergeFileFlags = SharpGit2Benchmarks.LibGit2.GitMergeFileFlags;
using NativeMergeFileInput = SharpGit2Benchmarks.LibGit2.Native.GitMergeFileInput;
using NativeMergeFileOptions = SharpGit2Benchmarks.LibGit2.Native.GitMergeFileOptions;
using NativeMergeFileResult = SharpGit2Benchmarks.LibGit2.Native.GitMergeFileResult;

namespace SharpGit2Benchmarks;

/// <summary>
/// The inputs of a three-way file merge.
/// </summary>
public enum MergeScenario
{
    /// <summary>400 lines, each side with 3 small edits: a typical merge.</summary>
    SmallClean,

    /// <summary>5,000 lines, each side with 60 small edits (a few may overlap).</summary>
    ScatteredEdits,

    /// <summary>
    /// 5,000 lines where their side builds on our edits: the overlapping changes are partly identical, so the
    /// conflicts are refined (diffed again).
    /// </summary>
    Overlapping,

    /// <summary>One side unchanged: the result is the other side.</summary>
    OneSideUnchanged,

    /// <summary>100,000 lines, each side with 300 small edits.</summary>
    LargeFile,
}

/// <summary>
/// Compares <see cref="ManagedMergeFile"/> with libgit2's <c>git_merge_file</c> on the same inputs, in the default
/// style and diff3. Setup checks that both sides produce the same file.
/// </summary>
/// <remarks>
/// In-process, because BenchmarkDotNet 0.15.8 doesn't recognize .NET 11 for its project-based toolchain.
/// </remarks>
[InProcess]
[MemoryDiagnoser]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory, BenchmarkLogicalGroupRule.ByParams)]
[CategoriesColumn]
public unsafe class MergeFileBenchmarks
{
    private byte[] _ancestor = null!, _ours = null!, _theirs = null!;
    private ManagedMergeFileInput _managedAncestor = null!, _managedOurs = null!, _managedTheirs = null!;

    private readonly ManagedMergeFileOptions _managedMerge = new();
    private readonly ManagedMergeFileOptions _managedDiff3 = new() { Flags = ManagedMergeFileFlags.StyleDiff3 };

    [ParamsAllValues]
    public MergeScenario Scenario { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        var random = new Random(20261111 + (int)this.Scenario);
        List<string> ancestor, ours, theirs;

        Func<Random, string> newLine = r => DiffBenchmarkInputs.CodeLine(r, 2);

        switch (this.Scenario)
        {
            case MergeScenario.SmallClean:
                ancestor = DiffBenchmarkInputs.CodeLines(random, 400);
                ours = DiffBenchmarkInputs.WithEdits(random, ancestor, edits: 3, maxRun: 3, newLine);
                theirs = DiffBenchmarkInputs.WithEdits(random, ancestor, edits: 3, maxRun: 3, newLine);
                break;

            case MergeScenario.ScatteredEdits:
                ancestor = DiffBenchmarkInputs.CodeLines(random, 5_000);
                ours = DiffBenchmarkInputs.WithEdits(random, ancestor, edits: 60, maxRun: 5, newLine);
                theirs = DiffBenchmarkInputs.WithEdits(random, ancestor, edits: 60, maxRun: 5, newLine);
                break;

            case MergeScenario.Overlapping:
                ancestor = DiffBenchmarkInputs.CodeLines(random, 5_000);
                ours = DiffBenchmarkInputs.WithEdits(random, ancestor, edits: 60, maxRun: 8, newLine);
                theirs = DiffBenchmarkInputs.WithEdits(random, ours, edits: 60, maxRun: 3, newLine);
                break;

            case MergeScenario.OneSideUnchanged:
                ancestor = DiffBenchmarkInputs.CodeLines(random, 5_000);
                ours = new List<string>(ancestor);
                theirs = DiffBenchmarkInputs.WithEdits(random, ancestor, edits: 60, maxRun: 5, newLine);
                break;

            case MergeScenario.LargeFile:
                ancestor = DiffBenchmarkInputs.CodeLines(random, 100_000);
                ours = DiffBenchmarkInputs.WithEdits(random, ancestor, edits: 300, maxRun: 5, newLine);
                theirs = DiffBenchmarkInputs.WithEdits(random, ancestor, edits: 300, maxRun: 5, newLine);
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(this.Scenario), this.Scenario, null);
        }

        this._ancestor = DiffBenchmarkInputs.Encode(ancestor);
        this._ours = DiffBenchmarkInputs.Encode(ours);
        this._theirs = DiffBenchmarkInputs.Encode(theirs);

        this._managedAncestor = new ManagedMergeFileInput { Content = this._ancestor };
        this._managedOurs = new ManagedMergeFileInput { Content = this._ours };
        this._managedTheirs = new ManagedMergeFileInput { Content = this._theirs };

        // A speed comparison only means something if both sides did the same work
        this.Verify(this._managedMerge, NativeMergeFileFlags.Default);
        this.Verify(this._managedDiff3, NativeMergeFileFlags.StyleDiff3);
    }

    [Benchmark(Baseline = true)]
    [BenchmarkCategory("merge")]
    public int Merge_Native() => this.RunNative(NativeMergeFileFlags.Default, out _).Length;

    [Benchmark]
    [BenchmarkCategory("merge")]
    public int Merge_Managed() => this.RunManaged(this._managedMerge, out _).Length;

    [Benchmark(Baseline = true)]
    [BenchmarkCategory("diff3")]
    public int Diff3_Native() => this.RunNative(NativeMergeFileFlags.StyleDiff3, out _).Length;

    [Benchmark]
    [BenchmarkCategory("diff3")]
    public int Diff3_Managed() => this.RunManaged(this._managedDiff3, out _).Length;

    private ReadOnlyMemory<byte> RunManaged(ManagedMergeFileOptions options, out bool automergeable)
    {
        var result = ManagedMergeFile.Merge(this._managedAncestor, this._managedOurs, this._managedTheirs, options);

        automergeable = result.Automergeable;
        return result.Content;
    }

    private byte[] RunNative(NativeMergeFileFlags flags, out bool automergeable)
    {
        var options = new NativeMergeFileOptions { Flags = flags };
        NativeMergeFileResult result = default;

        fixed (byte* ancestorData = this._ancestor, ourData = this._ours, theirData = this._theirs)
        {
            var ancestor = new NativeMergeFileInput { FileContent = ancestorData, ContentLength = (nuint)this._ancestor.Length };
            var ours = new NativeMergeFileInput { FileContent = ourData, ContentLength = (nuint)this._ours.Length };
            var theirs = new NativeMergeFileInput { FileContent = theirData, ContentLength = (nuint)this._theirs.Length };

            Git2.ThrowIfError(git_merge_file(&result, &ancestor, &ours, &theirs, &options));
        }

        try
        {
            automergeable = result.AutoMergeable != 0;

            // The copy is part of the measurement on the native side only; it's what a managed caller has to do
            return new ReadOnlySpan<byte>(result.FileContent, checked((int)result.ContentLength)).ToArray();
        }
        finally
        {
            git_merge_file_result_free(&result);
        }
    }

    private void Verify(ManagedMergeFileOptions managedOptions, NativeMergeFileFlags nativeFlags)
    {
        var managed = this.RunManaged(managedOptions, out bool managedClean);
        byte[] native = this.RunNative(nativeFlags, out bool nativeClean);

        if (managedClean != nativeClean || !managed.Span.SequenceEqual(native))
        {
            throw new InvalidOperationException(
                $"{this.Scenario} with {nativeFlags}: managed and libgit2 merged differently " +
                $"(clean: {managedClean} vs {nativeClean}, length: {managed.Length} vs {native.Length}).");
        }
    }
}
