using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

using SharpGit2.Managed;
using SharpGit2Benchmarks.LibGit2;

using GitObjectIDType = SharpGit2.Managed.GitObjectIDType;
using NativeObjectID = SharpGit2Benchmarks.LibGit2.GitObjectID;
using ManagedObjectID = SharpGit2.Managed.GitObjectID;

namespace SharpGit2Benchmarks;

/// <summary>
/// Managed <see cref="ManagedObjectID"/> primitives vs native <c>git_oid_*</c> (SHA-1, as the native binaries are
/// built without SHA-256). Each category's native method is the baseline.
/// </summary>
/// <remarks>
/// The native side calls through private <see cref="SuppressGCTransitionAttribute"/> imports that take raw pointers
/// into native memory, so the numbers show the cost of the C functions instead of the P/Invoke transition and string
/// marshalling (which would dwarf them). The functions are short, never block and never call back, so suppressing
/// the transition is valid. What remains on the native side is a non-inlinable call, as it is for C callers in other
/// translation units.
/// </remarks>
[SimpleJob, MemoryDiagnoser, DisassemblyDiagnoser(maxDepth: 3, exportCombinedDisassemblyReport: true)]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory), CategoriesColumn]
public unsafe partial class ObjectIDPrimitiveBenchmarks
{
    private const int HexSize = 40;
    private const int PrefixLength = 7;
    private const int ShortenerCount = 1024;

    // Native inputs/outputs, in native memory so nothing needs pinning per call
    private NativeObjectID* _nativeA;
    private NativeObjectID* _nativeACopy;   // equal to A
    private NativeObjectID* _nativeB;       // A with the last byte changed: equality/comparison scan the whole ID
    private NativeObjectID* _nativeZero;
    private NativeObjectID* _nativeOut;
    private byte* _nativeHex;               // A as 40 hex digits + NUL
    private byte* _nativeFormatOut;
    private byte** _nativeShortenerIds;     // NUL-terminated hex strings

    private ManagedObjectID _managedA;
    private ManagedObjectID _managedACopy;
    private ManagedObjectID _managedB;
    private ManagedObjectID _managedZero;
    private byte[] _managedHex = null!;
    private byte[] _managedFormatOut = null!;
    private byte[] _managedRawA = null!;
    private string[] _managedShortenerIds = null!;
    private ManagedObjectID[] _managedShortenerOids = null!;

    [GlobalSetup]
    public void Setup()
    {
        GitNativeApi.git_libgit2_init();

        var random = new Random(42);
        byte[] raw = new byte[20];
        random.NextBytes(raw);
        raw[^1] = 0x10;

        byte[] rawB = (byte[])raw.Clone();
        rawB[^1] = 0x20;

        this._nativeA = Alloc<NativeObjectID>();
        this._nativeACopy = Alloc<NativeObjectID>();
        this._nativeB = Alloc<NativeObjectID>();
        this._nativeZero = Alloc<NativeObjectID>();
        this._nativeOut = Alloc<NativeObjectID>();
        *this._nativeA = new NativeObjectID(raw);
        *this._nativeACopy = new NativeObjectID(raw);
        *this._nativeB = new NativeObjectID(rawB);

        string hex = Convert.ToHexStringLower(raw);
        this._nativeHex = (byte*)NativeMemory.AllocZeroed(HexSize + 1);
        Encoding.ASCII.GetBytes(hex, new Span<byte>(this._nativeHex, HexSize));
        this._nativeFormatOut = (byte*)NativeMemory.AllocZeroed(HexSize + 1);

        this._managedA = ManagedObjectID.Parse(hex, GitObjectIDType.SHA1);
        this._managedACopy = ManagedObjectID.Parse(hex, GitObjectIDType.SHA1);
        this._managedB = ManagedObjectID.Parse(Convert.ToHexStringLower(rawB), GitObjectIDType.SHA1);
        this._managedZero = new ManagedObjectID(GitObjectIDType.SHA1);
        this._managedHex = Encoding.ASCII.GetBytes(hex);
        this._managedFormatOut = new byte[HexSize];
        this._managedRawA = (byte[])raw.Clone();

        this._managedShortenerIds = new string[ShortenerCount];
        this._managedShortenerOids = new ManagedObjectID[ShortenerCount];
        this._nativeShortenerIds = (byte**)NativeMemory.Alloc((nuint)ShortenerCount, (nuint)sizeof(byte*));

        for (int i = 0; i < ShortenerCount; i++)
        {
            random.NextBytes(raw);
            string id = Convert.ToHexStringLower(raw);

            this._managedShortenerIds[i] = id;
            this._managedShortenerOids[i] = ManagedObjectID.Parse(id, GitObjectIDType.SHA1);
            this._nativeShortenerIds[i] = (byte*)NativeMemory.AllocZeroed(HexSize + 1);
            Encoding.ASCII.GetBytes(id, new Span<byte>(this._nativeShortenerIds[i], HexSize));
        }

        // Both sides must agree before the numbers mean anything
        Check(Native_Parse() == 0 && Managed_Parse().Equals(this._managedA), "parse");
        Check(Native_Format() == 0 && Managed_Format() && this._managedFormatOut.AsSpan().SequenceEqual(new ReadOnlySpan<byte>(this._nativeFormatOut, HexSize)), "format");
        Check(Native_Equal() == 1 && Managed_Equal(), "equal");
        Check(Math.Sign(Native_Compare()) == Math.Sign(Managed_Compare()) && Managed_Compare() != 0, "compare");
        Check(Native_IsZero() == 1 && Managed_IsZero(), "is_zero");
        Check(Native_PrefixCompare() == 0 && Managed_PrefixCompare(), "ncmp");
        Check(Native_Shortener() == Managed_Shortener() && Managed_Shortener() == Managed_ShortenerFromIds()
            && Managed_Shortener() == Managed_ShortenerPresized(), "shorten");
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        NativeMemory.Free(this._nativeA);
        NativeMemory.Free(this._nativeACopy);
        NativeMemory.Free(this._nativeB);
        NativeMemory.Free(this._nativeZero);
        NativeMemory.Free(this._nativeOut);
        NativeMemory.Free(this._nativeHex);
        NativeMemory.Free(this._nativeFormatOut);

        for (int i = 0; i < ShortenerCount; i++)
            NativeMemory.Free(this._nativeShortenerIds[i]);

        NativeMemory.Free(this._nativeShortenerIds);

        GitNativeApi.git_libgit2_shutdown();
    }

    // ---- Parsing: 40 hex digits -> ID

    [Benchmark(Baseline = true), BenchmarkCategory("Parse")]
    public int Native_Parse() => git_oid_fromstrn(this._nativeOut, this._nativeHex, HexSize);

    [Benchmark, BenchmarkCategory("Parse")]
    public ManagedObjectID Managed_Parse() => ManagedObjectID.Parse(this._managedHex, GitObjectIDType.SHA1);

    // ---- Prefix parsing: 7 hex digits -> partial ID (abbreviated ID lookups)

    [Benchmark(Baseline = true), BenchmarkCategory("ParsePrefix")]
    public int Native_ParsePrefix() => git_oid_fromstrn(this._nativeOut, this._nativeHex, PrefixLength);

    [Benchmark, BenchmarkCategory("ParsePrefix")]
    public bool Managed_ParsePrefix() => ManagedObjectID.TryParsePrefix(this._managedHex.AsSpan(0, PrefixLength), out _, out _, GitObjectIDType.SHA1);

    // ---- Formatting: ID -> 40 hex digits

    [Benchmark(Baseline = true), BenchmarkCategory("Format")]
    public int Native_Format() => git_oid_fmt(this._nativeFormatOut, this._nativeA);

    [Benchmark, BenchmarkCategory("Format")]
    public bool Managed_Format() => this._managedA.TryFormat(this._managedFormatOut, out _);

    // ---- Equality of equal IDs (full scan)

    [Benchmark(Baseline = true), BenchmarkCategory("Equal")]
    public int Native_Equal() => git_oid_equal(this._nativeA, this._nativeACopy);

    [Benchmark, BenchmarkCategory("Equal")]
    public bool Managed_Equal() => ManagedObjectID.Equals(in this._managedA, in this._managedACopy);

    // ---- Ordering of IDs differing only in the last byte (full scan)

    [Benchmark(Baseline = true), BenchmarkCategory("Compare")]
    public int Native_Compare() => git_oid_cmp(this._nativeA, this._nativeB);

    [Benchmark, BenchmarkCategory("Compare")]
    public int Managed_Compare() => ManagedObjectID.CompareTo(in this._managedA, in this._managedB);

    // ---- Zero check of the zero ID (full scan)

    [Benchmark(Baseline = true), BenchmarkCategory("IsZero")]
    public int Native_IsZero() => git_oid_is_zero(this._nativeZero);

    [Benchmark, BenchmarkCategory("IsZero")]
    public bool Managed_IsZero() => this._managedZero.IsZero;

    // ---- Prefix comparison over 7 hex digits (odd, so the half-byte path runs)

    [Benchmark(Baseline = true), BenchmarkCategory("PrefixCompare")]
    public int Native_PrefixCompare() => git_oid_ncmp(this._nativeA, this._nativeB, PrefixLength);

    [Benchmark, BenchmarkCategory("PrefixCompare")]
    public bool Managed_PrefixCompare() => ManagedObjectID.RawEqualsCompare(in this._managedA, this._managedRawA, PrefixLength);

    // ---- Shortener: unique-prefix length over a set of IDs

    [Benchmark(Baseline = true, OperationsPerInvoke = ShortenerCount), BenchmarkCategory("Shortener")]
    public int Native_Shortener()
    {
        void* shortener = git_oid_shorten_new(0);
        int length = 0;

        for (int i = 0; i < ShortenerCount; i++)
            length = git_oid_shorten_add(shortener, this._nativeShortenerIds[i]);

        git_oid_shorten_free(shortener);
        return length;
    }

    [Benchmark(OperationsPerInvoke = ShortenerCount), BenchmarkCategory("Shortener")]
    public int Managed_Shortener()
    {
        var shortener = new GitObjectIDShortener();
        int length = 0;

        for (int i = 0; i < ShortenerCount; i++)
            length = shortener.Add(this._managedShortenerIds[i]);

        return length;
    }

    [Benchmark(OperationsPerInvoke = ShortenerCount), BenchmarkCategory("Shortener")]
    public int Managed_ShortenerFromIds()
    {
        var shortener = new GitObjectIDShortener();
        int length = 0;

        for (int i = 0; i < ShortenerCount; i++)
            length = shortener.Add(in this._managedShortenerOids[i]);

        return length;
    }

    [Benchmark(OperationsPerInvoke = ShortenerCount), BenchmarkCategory("Shortener")]
    public int Managed_ShortenerPresized()
    {
        var shortener = new GitObjectIDShortener(0, ShortenerCount);
        int length = 0;

        for (int i = 0; i < ShortenerCount; i++)
            length = shortener.Add(this._managedShortenerIds[i]);

        return length;
    }

    // Construction alone, per ID it was sized for: the allocation share of Managed_ShortenerPresized
    [Benchmark(OperationsPerInvoke = ShortenerCount), BenchmarkCategory("Shortener")]
    public GitObjectIDShortener Managed_ShortenerConstructOnly() => new GitObjectIDShortener(0, ShortenerCount);

    private static T* Alloc<T>() where T : unmanaged => (T*)NativeMemory.AllocZeroed((nuint)sizeof(T));

    private static void Check(bool condition, string what)
    {
        if (!condition)
            throw new InvalidOperationException($"Managed and native results differ: {what}");
    }

    // Benchmark-only imports: raw pointers, no marshalling, no GC transition (see the class remarks)

    [LibraryImport(Git2.LibraryName), SuppressGCTransition]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial int git_oid_fromstrn(NativeObjectID* @out, byte* str, nuint length);

    [LibraryImport(Git2.LibraryName), SuppressGCTransition]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial int git_oid_fmt(byte* @out, NativeObjectID* id);

    [LibraryImport(Git2.LibraryName), SuppressGCTransition]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial int git_oid_equal(NativeObjectID* a, NativeObjectID* b);

    [LibraryImport(Git2.LibraryName), SuppressGCTransition]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial int git_oid_cmp(NativeObjectID* a, NativeObjectID* b);

    [LibraryImport(Git2.LibraryName), SuppressGCTransition]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial int git_oid_is_zero(NativeObjectID* id);

    [LibraryImport(Git2.LibraryName), SuppressGCTransition]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial int git_oid_ncmp(NativeObjectID* a, NativeObjectID* b, nuint length);

    [LibraryImport(Git2.LibraryName), SuppressGCTransition]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial void* git_oid_shorten_new(nuint minLength);

    [LibraryImport(Git2.LibraryName), SuppressGCTransition]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial int git_oid_shorten_add(void* shortener, byte* textId);

    [LibraryImport(Git2.LibraryName), SuppressGCTransition]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial void git_oid_shorten_free(void* shortener);
}
