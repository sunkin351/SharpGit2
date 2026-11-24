#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

public static unsafe partial class GitNativeApi
{
    /// <summary>
    /// Native Signature: <c>int git_oid_cmp(const git_oid *a, const git_oid *b)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int git_oid_cmp(GitObjectID* a, GitObjectID* b);

    /// <summary>
    /// Native Signature: <c>int git_oid_cpy(git_oid *out, const git_oid *src)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_oid_cpy(GitObjectID* oid_out, GitObjectID* src);

    /// <summary>
    /// Native Signature: <c>int git_oid_equal(const git_oid *a, const git_oid *b)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int git_oid_equal(GitObjectID* a, GitObjectID* b);

    /// <summary>
    /// Native Signature: <c>int git_oid_fmt(char *out, const git_oid *id)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_oid_fmt(byte* output, GitObjectID* id);

    /// <summary>
    /// Native Signature: <c>int git_oid_fromraw(git_oid *out, const unsigned char *raw)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_oid_fromraw(GitObjectID* oid_out, byte* raw);

    /// <summary>
    /// Native Signature: <c>int git_oid_fromstr(git_oid *out, const char *str)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_oid_fromstr(GitObjectID* oid_out, string str);

    /// <summary>
    /// Native Signature: <c>int git_oid_fromstrn(git_oid *out, const char *str, size_t length)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_oid_fromstrn(GitObjectID* oid_out, string str, nuint length);

    /// <summary>
    /// Native Signature: <c>int git_oid_fromstrp(git_oid *out, const char *str)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_oid_fromstrp(GitObjectID* oid_out, string str);

    /// <summary>
    /// Native Signature: <c>int git_oid_is_zero(const git_oid *id)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int git_oid_is_zero(GitObjectID* id);

    /// <summary>
    /// Native Signature: <c>int git_oid_ncmp(const git_oid *a, const git_oid *b, size_t len)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int git_oid_ncmp(GitObjectID* a, GitObjectID* b, nuint len);

    /// <summary>
    /// Native Signature: <c>int git_oid_nfmt(char *out, size_t n, const git_oid *id)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_oid_nfmt(byte* output, nuint n, GitObjectID* id);

    /// <summary>
    /// Native Signature: <c>int git_oid_pathfmt(char *out, const git_oid *id)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_oid_pathfmt(byte* output, GitObjectID* id);

    /// <summary>
    /// Native Signature: <c>int git_oid_shorten_add(git_oid_shorten *os, const char *text_id)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_oid_shorten_add(Git2.ObjectIDShortener* os, string text_id);

    /// <summary>
    /// Native Signature: <c>void git_oid_shorten_free(git_oid_shorten *os)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void git_oid_shorten_free(Git2.ObjectIDShortener* os);

    /// <summary>
    /// Native Signature: <c>git_oid_shorten * git_oid_shorten_new(size_t min_length)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial Git2.ObjectIDShortener* git_oid_shorten_new(nuint min_length);

    /// <summary>
    /// Native Signature: <c>int git_oid_strcmp(const git_oid *id, const char *str)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int git_oid_strcmp(GitObjectID* id, string str);

    /// <summary>
    /// Native Signature: <c>int git_oid_streq(const git_oid *id, const char *str)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int git_oid_streq(GitObjectID* id, string str);

    /// <summary>
    /// Native Signature: <c>char * git_oid_tostr(char *out, size_t n, const git_oid *id)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial byte* git_oid_tostr(byte* output, nuint n, GitObjectID* id);

    /// <summary>
    /// Native Signature: <c>char * git_oid_tostr_s(const git_oid *oid)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial byte* git_oid_tostr_s(GitObjectID* oid);
}
