#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using SharpGit2.Benchmarks.LibGit2.Native;

public static unsafe partial class GitNativeApi
{    /// <summary>
    /// 
    /// </summary>
    /// <param name="refspec"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitDirection git_refspec_direction(Git2.RefSpec* refspec);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="refspec"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial byte* git_refspec_dst(Git2.RefSpec* refspec);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="refspec"></param>
    /// <param name="refname"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int git_refspec_dst_matches(Git2.RefSpec* refspec, string refname);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="refspec"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int git_refspec_force(Git2.RefSpec* refspec);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="refspec"></param>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void git_refspec_free(Git2.RefSpec* refspec);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="refspec_out"></param>
    /// <param name="input"></param>
    /// <param name="is_fetch"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_refspec_parse(Git2.RefSpec** refspec_out, string input, int is_fetch);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="buffer"></param>
    /// <param name="refspec"></param>
    /// <param name="name"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_refspec_rtransform(GitBuffer* buffer, Git2.RefSpec* refspec, string name);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="refspec"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial byte* git_refspec_src(Git2.RefSpec* refspec);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="refspec"></param>
    /// <param name="refname"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int git_refspec_src_matches(Git2.RefSpec* refspec, string refname);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="refspec"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial byte* git_refspec_string(Git2.RefSpec* refspec);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="buffer"></param>
    /// <param name="refspec"></param>
    /// <param name="name"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_refspec_transform(GitBuffer* buffer, Git2.RefSpec* refspec, string name);
}
