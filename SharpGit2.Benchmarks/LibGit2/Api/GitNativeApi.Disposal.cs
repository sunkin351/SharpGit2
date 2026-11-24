using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using SharpGit2Benchmarks.LibGit2.Native;

#pragma warning disable IDE1006, CA1401

namespace SharpGit2Benchmarks.LibGit2;

public static unsafe partial class GitNativeApi
{
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void git_oidarray_dispose(GitObjectIDArray* array);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="strarray"></param>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void git_strarray_dispose(GitStringArray* array);
}
