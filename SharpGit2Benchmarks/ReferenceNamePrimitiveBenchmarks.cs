using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

using SharpGit2.Managed;
using SharpGit2Benchmarks.LibGit2;

using GitReferenceFormat = SharpGit2.Managed.GitReferenceFormat;

namespace SharpGit2Benchmarks;

/// <summary>
/// Managed reference/branch/tag/remote name validation and normalization vs native <c>git_reference_name_is_valid</c>,
/// <c>git_reference_normalize_name</c>, <c>git_branch_name_is_valid</c>, <c>git_tag_name_is_valid</c> and
/// <c>git_remote_name_is_valid</c>. Each category's native method is the baseline.
/// </summary>
/// <remarks>
/// The native side calls through private imports that take NUL-terminated strings in native memory, so string
/// marshalling isn't measured. Unlike <see cref="ObjectIDPrimitiveBenchmarks"/>, they keep the GC transition (a few
/// ns): several of these functions allocate (branch, tag and remote names are built in a <c>git_str</c>, an invalid
/// name formats an error message), and <see cref="SuppressGCTransitionAttribute"/> broke <c>git_refspec_parse</c>
/// (see <see cref="RefSpecPrimitiveBenchmarks"/>), which <c>git_remote_name_is_valid</c> runs as well.
/// </remarks>
[SimpleJob, MemoryDiagnoser, DisassemblyDiagnoser(maxDepth: 3, exportCombinedDisassemblyReport: true)]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory), CategoriesColumn]
public unsafe partial class ReferenceNamePrimitiveBenchmarks
{
    private const string TypicalName = "refs/heads/feature/add-benchmarks";
    private const string LongName = "refs/remotes/origin/users/someone/topic/a-rather-long-branch-name-for-testing-0001";
    private const string OneLevelName = "HEAD";
    private const string InvalidName = "refs/heads/feature..broken";
    private const string DenormalizedName = "refs//heads///feature/add-benchmarks";
    private const string BranchName = "feature/add-benchmarks";
    private const string TagName = "v1.8.6";
    private const string RemoteName = "origin";

    private const int NormalizeBufferSize = 256;

    private const uint NativeFormatAllowOneLevel = 1;

    private byte* _nativeTypical;
    private byte* _nativeLong;
    private byte* _nativeOneLevel;
    private byte* _nativeInvalid;
    private byte* _nativeDenormalized;
    private byte* _nativeBranch;
    private byte* _nativeTag;
    private byte* _nativeRemote;
    private byte* _nativeNormalizeOut;

    // Fields rather than constants, so the JIT can't fold anything about the inputs
    private string _typical = null!;
    private string _long = null!;
    private string _oneLevel = null!;
    private string _invalid = null!;
    private string _denormalized = null!;
    private string _branch = null!;
    private string _tag = null!;
    private string _remote = null!;

    [GlobalSetup]
    public void Setup()
    {
        GitNativeApi.git_libgit2_init();

        this._nativeTypical = NativeString(TypicalName);
        this._nativeLong = NativeString(LongName);
        this._nativeOneLevel = NativeString(OneLevelName);
        this._nativeInvalid = NativeString(InvalidName);
        this._nativeDenormalized = NativeString(DenormalizedName);
        this._nativeBranch = NativeString(BranchName);
        this._nativeTag = NativeString(TagName);
        this._nativeRemote = NativeString(RemoteName);
        this._nativeNormalizeOut = (byte*)NativeMemory.AllocZeroed(NormalizeBufferSize);

        this._typical = new string(TypicalName);
        this._long = new string(LongName);
        this._oneLevel = new string(OneLevelName);
        this._invalid = new string(InvalidName);
        this._denormalized = new string(DenormalizedName);
        this._branch = new string(BranchName);
        this._tag = new string(TagName);
        this._remote = new string(RemoteName);

        Check(this.Native_RefNameTypical() == this.Managed_RefNameTypical(), "typical name");
        Check(this.Native_RefNameLong() == this.Managed_RefNameLong(), "long name");
        Check(this.Native_RefNameOneLevel() == this.Managed_RefNameOneLevel(), "one-level name");
        Check(this.Native_RefNameInvalid() == this.Managed_RefNameInvalid(), "invalid name");
        Check(this.Native_RefNameTypical() && !this.Native_RefNameInvalid(), "inputs are valid/invalid as intended");
        Check(this.Native_BranchName() == this.Managed_BranchName(), "branch name");
        Check(this.Native_TagName() == this.Managed_TagName(), "tag name");
        Check(this.Native_RemoteName() == this.Managed_RemoteName(), "remote name");

        Check(this.Native_Normalize() == 0, "native normalize failed");
        string nativeNormalized = Marshal.PtrToStringUTF8((nint)this._nativeNormalizeOut)!;
        Check(nativeNormalized == this.Managed_Normalize(), "normalized name");
        Check(nativeNormalized == TypicalName, "normalized input differs from the typical name");

        Check(this.Native_NormalizeUnchanged() == 0, "native normalize (unchanged) failed");
        Check(Marshal.PtrToStringUTF8((nint)this._nativeNormalizeOut) == this.Managed_NormalizeUnchanged(),
            "normalized name (unchanged)");
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        NativeMemory.Free(this._nativeTypical);
        NativeMemory.Free(this._nativeLong);
        NativeMemory.Free(this._nativeOneLevel);
        NativeMemory.Free(this._nativeInvalid);
        NativeMemory.Free(this._nativeDenormalized);
        NativeMemory.Free(this._nativeBranch);
        NativeMemory.Free(this._nativeTag);
        NativeMemory.Free(this._nativeRemote);
        NativeMemory.Free(this._nativeNormalizeOut);

        GitNativeApi.git_libgit2_shutdown();
    }

    // Reference names (git_reference_name_is_valid: one-level names allowed)

    [Benchmark(Baseline = true), BenchmarkCategory("RefNameTypical")]
    public bool Native_RefNameTypical() => IsValid(this._nativeTypical);

    [Benchmark, BenchmarkCategory("RefNameTypical")]
    public bool Managed_RefNameTypical() => GitReference.IsReferenceNameValid(this._typical);

    [Benchmark(Baseline = true), BenchmarkCategory("RefNameLong")]
    public bool Native_RefNameLong() => IsValid(this._nativeLong);

    [Benchmark, BenchmarkCategory("RefNameLong")]
    public bool Managed_RefNameLong() => GitReference.IsReferenceNameValid(this._long);

    [Benchmark(Baseline = true), BenchmarkCategory("RefNameOneLevel")]
    public bool Native_RefNameOneLevel() => IsValid(this._nativeOneLevel);

    [Benchmark, BenchmarkCategory("RefNameOneLevel")]
    public bool Managed_RefNameOneLevel() => GitReference.IsReferenceNameValid(this._oneLevel);

    // Native formats an error message for an invalid name; managed just returns false
    [Benchmark(Baseline = true), BenchmarkCategory("RefNameInvalid")]
    public bool Native_RefNameInvalid() => IsValid(this._nativeInvalid);

    [Benchmark, BenchmarkCategory("RefNameInvalid")]
    public bool Managed_RefNameInvalid() => GitReference.IsReferenceNameValid(this._invalid);

    // Normalization: native writes into a caller buffer, managed returns a string (a new one only when it changed)

    [Benchmark(Baseline = true), BenchmarkCategory("Normalize")]
    public int Native_Normalize()
        => git_reference_normalize_name(this._nativeNormalizeOut, NormalizeBufferSize, this._nativeDenormalized, NativeFormatAllowOneLevel);

    [Benchmark, BenchmarkCategory("Normalize")]
    public string Managed_Normalize()
        => GitReference.NormalizeReferenceName(this._denormalized, GitReferenceFormat.AllowOneLevel);

    [Benchmark(Baseline = true), BenchmarkCategory("NormalizeUnchanged")]
    public int Native_NormalizeUnchanged()
        => git_reference_normalize_name(this._nativeNormalizeOut, NormalizeBufferSize, this._nativeTypical, NativeFormatAllowOneLevel);

    [Benchmark, BenchmarkCategory("NormalizeUnchanged")]
    public string Managed_NormalizeUnchanged()
        => GitReference.NormalizeReferenceName(this._typical, GitReferenceFormat.AllowOneLevel);

    // Branch, tag and remote names: both sides build a full name first ("refs/heads/<name>", "refs/tags/<name>",
    // "refs/heads/test:refs/remotes/<name>/test") and validate that

    [Benchmark(Baseline = true), BenchmarkCategory("BranchName")]
    public bool Native_BranchName()
    {
        int valid;
        git_branch_name_is_valid(&valid, this._nativeBranch);
        return valid != 0;
    }

    [Benchmark, BenchmarkCategory("BranchName")]
    public bool Managed_BranchName() => GitBranch.IsValidBranchName(this._branch);

    [Benchmark(Baseline = true), BenchmarkCategory("TagName")]
    public bool Native_TagName()
    {
        int valid;
        git_tag_name_is_valid(&valid, this._nativeTag);
        return valid != 0;
    }

    [Benchmark, BenchmarkCategory("TagName")]
    public bool Managed_TagName() => GitTag.IsValidTagName(this._tag);

    [Benchmark(Baseline = true), BenchmarkCategory("RemoteName")]
    public bool Native_RemoteName()
    {
        int valid;
        git_remote_name_is_valid(&valid, this._nativeRemote);
        return valid != 0;
    }

    [Benchmark, BenchmarkCategory("RemoteName")]
    public bool Managed_RemoteName() => SharpGit2.Managed.Remote.GitRemote.IsValidRemoteName(this._remote);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsValid(byte* name)
    {
        int valid;
        git_reference_name_is_valid(&valid, name);
        return valid != 0;
    }

    internal static byte* NativeString(string value)
    {
        int length = Encoding.UTF8.GetByteCount(value);
        byte* result = (byte*)NativeMemory.AllocZeroed((nuint)length + 1);
        Encoding.UTF8.GetBytes(value, new Span<byte>(result, length));
        return result;
    }

    private static void Check(bool condition, string what)
    {
        if (!condition)
            throw new InvalidOperationException($"Managed and native results differ: {what}");
    }

    // Benchmark-only imports: raw pointers, no marshalling (see the class remarks)

    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial int git_reference_name_is_valid(int* valid, byte* name);

    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial int git_reference_normalize_name(byte* bufferOut, nuint bufferSize, byte* name, uint flags);

    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial int git_branch_name_is_valid(int* valid, byte* name);

    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial int git_tag_name_is_valid(int* valid, byte* name);

    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial int git_remote_name_is_valid(int* valid, byte* name);
}
