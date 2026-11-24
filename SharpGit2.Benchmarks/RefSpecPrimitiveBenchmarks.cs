using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

using SharpGit2.Managed.RefSpec;
using SharpGit2Benchmarks.LibGit2;
using SharpGit2Benchmarks.LibGit2.Native;

using static SharpGit2Benchmarks.ReferenceNamePrimitiveBenchmarks;

namespace SharpGit2Benchmarks;

/// <summary>
/// Managed <see cref="GitRefSpec"/> vs native <c>git_refspec_*</c>: parsing, source/destination matching and
/// (reverse) transformation. Each category's native method is the baseline.
/// </summary>
/// <remarks>
/// Native calls go through private imports that take NUL-terminated strings in native memory, so string marshalling
/// isn't measured. Unlike <see cref="ObjectIDPrimitiveBenchmarks"/>, they keep the GC transition (a few ns, small next
/// to these functions): <c>git_refspec_parse</c> returns -1 without an error message under
/// <see cref="SuppressGCTransitionAttribute"/> while the same import without it works, and several of these
/// functions allocate. The transforms reuse one <c>git_buf</c>, which libgit2 grows in place, so after the first call native doesn't
/// allocate there, while managed returns a new string each time (its API's shape).
/// </remarks>
[SimpleJob, MemoryDiagnoser, DisassemblyDiagnoser(maxDepth: 3, exportCombinedDisassemblyReport: true)]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory), CategoriesColumn]
public unsafe partial class RefSpecPrimitiveBenchmarks
{
    private const string GlobSpec = "+refs/heads/*:refs/remotes/origin/*";
    private const string ExactSpec = "refs/heads/main:refs/remotes/origin/main";
    private const string SourceName = "refs/heads/feature/add-benchmarks";
    private const string DestinationName = "refs/remotes/origin/feature/add-benchmarks";
    private const string MissName = "refs/tags/v1.8.6";

    private byte* _nativeGlobSpecText;
    private byte* _nativeExactSpecText;
    private byte* _nativeSource;
    private byte* _nativeDestination;
    private byte* _nativeMiss;
    private Git2.RefSpec* _nativeGlob;
    private Git2.RefSpec* _nativeExact;
    private GitBuffer* _nativeBuffer;

    private string _globSpecText = null!;
    private string _exactSpecText = null!;
    private string _source = null!;
    private string _destination = null!;
    private string _miss = null!;
    private GitRefSpec _managedGlob = null!;
    private GitRefSpec _managedExact = null!;

    [GlobalSetup]
    public void Setup()
    {
        GitNativeApi.git_libgit2_init();

        this._nativeGlobSpecText = NativeString(GlobSpec);
        this._nativeExactSpecText = NativeString(ExactSpec);
        this._nativeSource = NativeString(SourceName);
        this._nativeDestination = NativeString(DestinationName);
        this._nativeMiss = NativeString(MissName);
        this._nativeBuffer = (GitBuffer*)NativeMemory.AllocZeroed((nuint)sizeof(GitBuffer));

        Git2.RefSpec* spec;
        Check(git_refspec_parse(&spec, this._nativeGlobSpecText, 1) == 0, $"native parse (glob): {NativeError()}");
        this._nativeGlob = spec;
        Check(git_refspec_parse(&spec, this._nativeExactSpecText, 1) == 0, $"native parse (exact): {NativeError()}");
        this._nativeExact = spec;

        this._globSpecText = new string(GlobSpec);
        this._exactSpecText = new string(ExactSpec);
        this._source = new string(SourceName);
        this._destination = new string(DestinationName);
        this._miss = new string(MissName);
        this._managedGlob = GitRefSpec.Parse(this._globSpecText, true);
        this._managedExact = GitRefSpec.Parse(this._exactSpecText, true);

        Check(this.Native_ParseGlob() == 0 && this.Managed_ParseGlob() is not null, "parse (glob)");
        Check(this.Native_ParseExact() == 0 && this.Managed_ParseExact() is not null, "parse (exact)");
        Check(this.Native_SourceMatches() && this.Managed_SourceMatches(), "source matches (glob)");
        Check(!this.Native_SourceMiss() && !this.Managed_SourceMiss(), "source misses (glob)");
        Check(this.Native_SourceMatchesExact() == this.Managed_SourceMatchesExact(), "source matches (exact)");
        Check(this.Native_DestinationMatches() && this.Managed_DestinationMatches(), "destination matches (glob)");

        Check(this.Native_Transform() == 0, "native transform");
        Check(BufferString() == this.Managed_Transform() && BufferString() == DestinationName, "transform");

        Check(this.Native_ReverseTransform() == 0, "native reverse transform");
        Check(BufferString() == this.Managed_ReverseTransform() && BufferString() == SourceName, "reverse transform");

        string BufferString() => Encoding.UTF8.GetString(this._nativeBuffer->Span);
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        git_refspec_free(this._nativeGlob);
        git_refspec_free(this._nativeExact);
        git_buf_dispose(this._nativeBuffer);
        NativeMemory.Free(this._nativeBuffer);
        NativeMemory.Free(this._nativeGlobSpecText);
        NativeMemory.Free(this._nativeExactSpecText);
        NativeMemory.Free(this._nativeSource);
        NativeMemory.Free(this._nativeDestination);
        NativeMemory.Free(this._nativeMiss);

        GitNativeApi.git_libgit2_shutdown();
    }

    // Parsing (fetch direction); native frees what it parsed so both sides do one full lifetime

    [Benchmark(Baseline = true), BenchmarkCategory("ParseGlob")]
    public int Native_ParseGlob() => ParseAndFree(this._nativeGlobSpecText);

    [Benchmark, BenchmarkCategory("ParseGlob")]
    public GitRefSpec Managed_ParseGlob() => GitRefSpec.Parse(this._globSpecText, true);

    [Benchmark(Baseline = true), BenchmarkCategory("ParseExact")]
    public int Native_ParseExact() => ParseAndFree(this._nativeExactSpecText);

    [Benchmark, BenchmarkCategory("ParseExact")]
    public GitRefSpec Managed_ParseExact() => GitRefSpec.Parse(this._exactSpecText, true);

    // Matching. Native always runs wildmatch; managed uses wildmatch for patterns only

    [Benchmark(Baseline = true), BenchmarkCategory("SourceMatches")]
    public bool Native_SourceMatches() => git_refspec_src_matches(this._nativeGlob, this._nativeSource) != 0;

    [Benchmark, BenchmarkCategory("SourceMatches")]
    public bool Managed_SourceMatches() => this._managedGlob.SourceMatches(this._source);

    [Benchmark(Baseline = true), BenchmarkCategory("SourceMiss")]
    public bool Native_SourceMiss() => git_refspec_src_matches(this._nativeGlob, this._nativeMiss) != 0;

    [Benchmark, BenchmarkCategory("SourceMiss")]
    public bool Managed_SourceMiss() => this._managedGlob.SourceMatches(this._miss);

    [Benchmark(Baseline = true), BenchmarkCategory("SourceMatchesExact")]
    public bool Native_SourceMatchesExact() => git_refspec_src_matches(this._nativeExact, this._nativeSource) != 0;

    [Benchmark, BenchmarkCategory("SourceMatchesExact")]
    public bool Managed_SourceMatchesExact() => this._managedExact.SourceMatches(this._source);

    [Benchmark(Baseline = true), BenchmarkCategory("DestinationMatches")]
    public bool Native_DestinationMatches() => git_refspec_dst_matches(this._nativeGlob, this._nativeDestination) != 0;

    [Benchmark, BenchmarkCategory("DestinationMatches")]
    public bool Managed_DestinationMatches() => this._managedGlob.DestinationMatches(this._destination);

    // Transformation: refs/heads/<x> <-> refs/remotes/origin/<x>

    [Benchmark(Baseline = true), BenchmarkCategory("Transform")]
    public int Native_Transform() => git_refspec_transform(this._nativeBuffer, this._nativeGlob, this._nativeSource);

    [Benchmark, BenchmarkCategory("Transform")]
    public string? Managed_Transform() => this._managedGlob.TryTransform(this._source, out string? result) ? result : null;

    [Benchmark(Baseline = true), BenchmarkCategory("ReverseTransform")]
    public int Native_ReverseTransform() => git_refspec_rtransform(this._nativeBuffer, this._nativeGlob, this._nativeDestination);

    [Benchmark, BenchmarkCategory("ReverseTransform")]
    public string? Managed_ReverseTransform()
        => this._managedGlob.TryTransformReverse(this._destination, out string? result) ? result : null;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int ParseAndFree(byte* text)
    {
        Git2.RefSpec* spec;
        int error = git_refspec_parse(&spec, text, 1);
        git_refspec_free(spec);
        return error;
    }

    private static string? NativeError()
    {
        GitErrorDetails* error = GitNativeApi.git_error_last();
        return error == null ? null : Marshal.PtrToStringUTF8((nint)error->Message);
    }

    private static void Check(bool condition, string what)
    {
        if (!condition)
            throw new InvalidOperationException($"Managed and native results differ: {what}");
    }

    // Benchmark-only imports: raw pointers, no marshalling (see the class remarks)

    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial int git_refspec_parse(Git2.RefSpec** spec, byte* input, int isFetch);

    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial void git_refspec_free(Git2.RefSpec* spec);

    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial int git_refspec_src_matches(Git2.RefSpec* spec, byte* referenceName);

    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial int git_refspec_dst_matches(Git2.RefSpec* spec, byte* referenceName);

    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial int git_refspec_transform(GitBuffer* buffer, Git2.RefSpec* spec, byte* name);

    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial int git_refspec_rtransform(GitBuffer* buffer, Git2.RefSpec* spec, byte* name);

    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial void git_buf_dispose(GitBuffer* buffer);
}
