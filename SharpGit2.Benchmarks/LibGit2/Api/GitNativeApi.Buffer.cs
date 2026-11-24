#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using SharpGit2.Benchmarks.LibGit2.Native;

public static unsafe partial class GitNativeApi
{

    /// <summary>
    /// Free the memory referred to by the buffer.
    /// </summary>
    /// <param name="buffer">The buffer to deallocate</param>
    /// <remarks>
    /// Note that this does not free the git_buf itself, just the memory pointed to by <see cref="Native.GitBuffer.Pointer"/>.
    /// </remarks>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void git_buf_dispose(GitBuffer* buffer);

    /// <summary>
    /// Free the memory referred to by the git_buf. This is an alias of <see cref="git_buf_dispose"/> and is preserved for backward compatibility.
    /// </summary>
    /// <param name="buffer">The buffer to deallocate</param>
    /// <remarks>
    /// This function is deprecated, but there is no plan to remove this function at this time.
    /// </remarks>
    [Obsolete("Use git_buf_dispose()")]
    public static void git_buf_free(GitBuffer* buffer) => git_buf_dispose(buffer);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="buffer"></param>
    /// <param name="target_size"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_buf_grow(GitBuffer* buffer, nuint target_size);

    /// <summary>
    /// Check quickly if buffer looks like it contains binary data
    /// </summary>
    /// <param name="buffer"></param>
    /// <param name="target_size"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [return: MarshalAs(UnmanagedType.I4)]
    public static partial bool git_buf_is_binary(GitBuffer* buffer);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="buffer"></param>
    /// <param name="data"></param>
    /// <param name="length"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_buf_set(GitBuffer* buffer, void* data, nuint length);
}
