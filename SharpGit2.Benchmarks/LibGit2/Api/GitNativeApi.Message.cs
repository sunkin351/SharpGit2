#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using SharpGit2.Benchmarks.LibGit2.Native;

public static unsafe partial class GitNativeApi
{    /// <summary>
    /// 
    /// </summary>
    /// <param name="result"></param>
    /// <param name="message"></param>
    /// <param name="strip_comments"></param>
    /// <param name="comment_char"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_message_prettify(GitBuffer* result, string message, int strip_comments, byte comment_char);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="array"></param>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void git_message_trailer_array_free(GitMessageTrailerArray* array);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="result"></param>
    /// <param name="message"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_message_trailers(GitMessageTrailerArray* result, string message);
}
