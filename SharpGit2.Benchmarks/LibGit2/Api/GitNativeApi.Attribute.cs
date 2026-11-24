#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using SharpGit2.Benchmarks.LibGit2.Native;

public static unsafe partial class GitNativeApi
{    /// <summary>
    /// Add a macro definition.
    /// </summary>
    /// <param name="repository">The repository to add the macro in.</param>
    /// <param name="name">The name of the macro.</param>
    /// <param name="values">The value for the macro.</param>
    /// <returns>0 on success, or an error code</returns>
    /// <remarks>
    /// Macros will automatically be loaded from the top level <c>.gitattributes</c>
    /// file of the repository (plus the built-in "binary" macro). This function
    /// allows you to add others.<br/><br/> For example, to add the default macro, you would call:
    /// <code>
    /// git_attr_add_macro(repo, "binary", "-diff -crlf");
    /// </code>
    /// Native Signature:
    /// <code>
    /// int git_attr_add_macro(git_repository *repo, const char *name, const char *values);
    /// </code>
    /// </remarks>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_attr_add_macro(Git2.Repository* repository, string name, string values);

    /// <summary>
    /// Flush the gitattributes cache.
    /// </summary>
    /// <param name="repository">The repository containing the gitattributes cache</param>
    /// <returns>0 on success, or an error code</returns>
    /// <remarks>
    /// Call this if you have reason to believe that the attributes files on disk no longer
    /// match the cached contents of memory. This will cause the attributes files to be
    /// reloaded the next time that an attribute access function is called.
    /// <br/><br/>
    /// Native Signature:
    /// <code>
    /// int git_attr_cache_flush(git_repository *repo);
    /// </code>
    /// </remarks>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_attr_cache_flush(Git2.Repository* repository);

    /// <summary>
    /// Loop over all the git attributes for a path.
    /// </summary>
    /// <param name="repository">The repository containing the path.</param>
    /// <param name="flags">A combination of <see cref="GitAttributeCheckFlags"/> flags.</param>
    /// <param name="path">
    /// Path inside the repo to check attributes. This does not have to exist,
    /// but if it does not, then it will be treated as a plain file (i.e. not a directory).
    /// </param>
    /// <param name="callback">
    /// Function to invoke on each attribute name and value.
    /// <br/><br/>
    /// Parameter Names: name, value, payload<br/>
    /// Returns: 0 to continue looping, non-zero to stop. This value will be returned from git_attr_foreach.
    /// </param>
    /// <param name="payload">
    /// Passed on as extra parameter to callback function.
    /// </param>
    /// <returns>
    /// 0 on success, non-zero callback return value, or error code
    /// </returns>
    /// <remarks>
    /// The callback will be invoked only once per attribute name, even if there are multiple rules for a given file. The highest priority rule will be used.
    /// Native Signature:
    /// <code>
    /// int git_attr_foreach(git_repository *repo, uint32_t flags, const char *path, git_attr_foreach_cb callback, void *payload);
    /// </code>
    /// </remarks>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int git_attr_foreach(
        Git2.Repository* repository,
        GitAttributeCheckFlags flags,
        string path,
        delegate* unmanaged[Cdecl]<byte*, byte*, nint, int> callback, 
        nint payload);

    /// <summary>
    /// Loop over all the git attributes for a path.
    /// </summary>
    /// <param name="repository">The repository containing the path.</param>
    /// <param name="options"></param>
    /// <param name="path">
    /// Path inside the repo to check attributes. This does not have to exist,
    /// but if it does not, then it will be treated as a plain file (i.e. not a directory).
    /// </param>
    /// <param name="callback">
    /// Function to invoke on each attribute name and value.
    /// <br/><br/>
    /// Parameter Names: name, value, payload<br/>
    /// Returns: 0 to continue looping, non-zero to stop. This value will be returned from git_attr_foreach.
    /// </param>
    /// <param name="payload">
    /// Passed on as extra parameter to callback function.
    /// </param>
    /// <returns>
    /// 0 on success, non-zero callback return value, or error code
    /// </returns>
    /// <remarks>
    /// The callback will be invoked only once per attribute name, even if there are multiple rules for a given file. The highest priority rule will be used.
    /// <br/><br/>
    /// Native Signature:
    /// <code>
    /// int git_attr_foreach_ext(git_repository *repo, git_attr_options *opts, const char *path, git_attr_foreach_cb callback, void *payload);
    /// </code>
    /// </remarks>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int git_attr_foreach_ext(
        Git2.Repository* repository,
        GitAttributeOptions* options,
        string path,
        delegate* unmanaged[Cdecl]<byte*, byte*, nint, int> callback,
        nint payload);

    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int git_attr_foreach_ext(
        Git2.Repository* repository,
        in GitAttributeOptions options,
        string path,
        delegate* unmanaged[Cdecl]<byte*, byte*, nint, int> callback,
        nint payload);

    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_attr_get(
        byte** value_out,
        Git2.Repository* repository,
        GitAttributeCheckFlags flags,
        string path,
        string name);

    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_attr_get_ext(
        byte** value_out,
        Git2.Repository* repository,
        GitAttributeOptions* options,
        string path,
        string name);

    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_attr_get_many(
        byte** values_out,
        Git2.Repository* repository,
        GitAttributeCheckFlags flags,
        string path,
        nuint attributeCount,
        byte** name);

    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_attr_get_many_ext(
        byte** values_out,
        Git2.Repository* repository,
        GitAttributeOptions* options,
        string path,
        nuint attributeCount,
        byte** name);

    /// <summary>
    /// Used to determine the type of value returned by attribute API's
    /// </summary>
    /// <param name="attribute">The attribute</param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl), typeof(CallConvSuppressGCTransition)])]
    public static partial GitAttributeValueType git_attr_value(byte* attribute);
}
