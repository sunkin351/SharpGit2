#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

public static unsafe partial class GitNativeApi
{
    /// <summary>
    /// Native Signature: <c>int git_hashsig_compare(const git_hashsig *a, const git_hashsig *b)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int git_hashsig_compare(Git2.HashSignature* a, Git2.HashSignature* b);

    /// <summary>
    /// Native Signature: <c>int git_hashsig_create(git_hashsig **out, const char *buf, size_t buflen, git_hashsig_option_t opts)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_hashsig_create(Git2.HashSignature** hashsig_out, string buf, nuint buflen, GitHashSignatureOptions opts);

    /// <summary>
    /// Native Signature: <c>int git_hashsig_create_fromfile(git_hashsig **out, const char *path, git_hashsig_option_t opts)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_hashsig_create_fromfile(Git2.HashSignature** hashsig_out, string path, GitHashSignatureOptions opts);

    /// <summary>
    /// Native Signature: <c>void git_hashsig_free(git_hashsig *sig)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void git_hashsig_free(Git2.HashSignature* sig);
}
