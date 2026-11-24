#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

public static unsafe partial class GitNativeApi
{
    /// <summary>
    /// Native Signature: <c>git_reference * git_reference__alloc(const char *name, const git_oid *oid, const git_oid *peel)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial Git2.Reference* git_reference__alloc(string name, GitObjectID* oid, GitObjectID* peel);

    /// <summary>
    /// Native Signature: <c>git_reference * git_reference__alloc_symbolic(const char *name, const char *target)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial Git2.Reference* git_reference__alloc_symbolic(string name, string target);
}
