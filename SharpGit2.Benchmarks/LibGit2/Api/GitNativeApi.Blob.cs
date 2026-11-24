#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using SharpGit2.Benchmarks.LibGit2.Native;

public static unsafe partial class GitNativeApi
{    /// <summary>
    /// Write an in-memory buffer to the ODB as a blob
    /// </summary>
    /// <param name="id">return the id of the written blob</param>
    /// <param name="repository">repository where the blob will be written</param>
    /// <param name="buffer">data to be written into the blob</param>
    /// <param name="bufferLength">length of the data</param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_blob_create_from_buffer(
        GitObjectID* id,
        Git2.Repository* repository,
        byte* buffer,
        nuint bufferLength);

    /// <summary>
    /// Read a file from the filesystem and write its content to the Object Database as a loose blob
    /// </summary>
    /// <param name="id">return the id of the written blob</param>
    /// <param name="repository">repository where the blob will be written. this repository can be bare or not</param>
    /// <param name="path">file from which the blob will be created</param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_blob_create_from_disk(
        GitObjectID* id,
        Git2.Repository* repository,
        string path);

    /// <summary>
    /// Create a stream to write a new blob into the object db
    /// </summary>
    /// <param name="nativeStream">the stream into which to write</param>
    /// <param name="repository">
    /// Repository where the blob will be written. This repository
    /// can be bare or not.
    /// </param>
    /// <param name="hintpath">
    /// If not NULL, will be used to select data filters to apply
    /// onto the content of the blob to be created.
    /// </param>
    /// <returns>0 on success, or an error code</returns>
    /// <remarks>
    /// This function may need to buffer the data on disk and will in general
    /// not be the right choice if you know the size of the data to write.
    /// If you have data in memory, use <see cref="git_blob_create_from_buffer"/>.
    /// If you do not, but know the size of the contents (and don't want/need
    /// to perform filtering), use <see cref="git_odb_open_wstream"/>.
    /// <br/><br/>
    /// Don't close this stream yourself but pass it to <see cref="git_blob_create_from_stream_commit"/>
    /// to commit the write to the object db and get the object id.
    /// <br/><br/>
    /// If the <paramref name="hintpath"/> parameter is filled, it will be used to determine what
    /// git filters should be applied to the object before it is written to
    /// the object database.
    /// </remarks>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_blob_create_from_stream(
        GitWriteStream** stream_out,
        Git2.Repository* repository,
        string? hintpath);

    /// <summary>
    /// Close the stream and write the blob to the object db
    /// </summary>
    /// <param name="id">the id of the new blob</param>
    /// <param name="stream">the stream to close</param>
    /// <returns>0 on success, or an error code</returns>
    /// <remarks>
    /// The stream will be closed and freed.
    /// </remarks>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_blob_create_from_stream_commit(
        GitObjectID* id,
        GitWriteStream* stream);

    /// <summary>
    /// Read a file from the working folder of a repository and write it to the Object Database as a loose blob
    /// </summary>
    /// <param name="id">return the id of the written blob</param>
    /// <param name="repository">repository where the blob will be written. this repository cannot be bare</param>
    /// <param name="relativePath">file from which the blob will be created, relative to the repository's working dir</param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_blob_create_from_workdir(
        GitObjectID* id,
        Git2.Repository* repository,
        string relativePath);

    /// <summary>
    /// Determine if the given content is most certainly binary or not; this is the same mechanism used by
    /// <see cref="git_blob_is_binary"/> but only looking at raw data.
    /// </summary>
    /// <param name="data">The blob data which content should be analyzed</param>
    /// <param name="length">The length of the data</param>
    /// <returns>1 if the content of the blob is detected as binary; 0 otherwise.</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [return: MarshalAs(UnmanagedType.I4)]
    public static partial bool git_blob_data_is_binary(byte* data, nuint length);

    /// <summary>
    /// Create an in-memory copy of a blob. The copy must be explicitly free'd or it will leak.
    /// </summary>
    /// <param name="blob_out">Pointer to store the copy of the object</param>
    /// <param name="source">Original object to copy</param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_blob_dup(Git2.Blob** blob_out, Git2.Blob* source);

    /// <summary>
    /// Get a buffer with the filtered content of a blob.
    /// </summary>
    /// <param name="outBuffer">The buffer to be filled in</param>
    /// <param name="blob">Pointer to the blob</param>
    /// <param name="asPath">Path used for file attribute lookups, etc.</param>
    /// <param name="options">Options to use for filtering the blob</param>
    /// <returns>0 on success, or an error code</returns>
    /// <remarks>
    /// This applies filters as if the blob was being checked out to the
    /// working directory under the specified filename. This may apply CRLF
    /// filtering or other types of changes depending on the file attributes
    /// set for the blob and the content detected in it.
    /// <br/><br/>
    /// The output is written into <paramref name="outBuffer"/> which the
    /// caller must free when done (via <see cref="git_buf_dispose(Native.GitBuffer*)"/>).
    /// <br/><br/>
    /// If no filters need to be applied, then the out buffer will just be
    /// populated with a pointer to the raw content of the blob. In that case,
    /// be careful to not free the blob until done with the buffer or copy
    /// it into memory you own.
    /// </remarks>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_blob_filter(
        GitBuffer* outBuffer,
        Git2.Blob* blob,
        string asPath,
        GitBlobFilterOptions* options);

    /// <summary>
    /// Close an open blob.
    /// </summary>
    /// <param name="blob">The blob to close</param>
    /// <remarks>
    /// This is a wrapper around <see cref="git_object_free"/>.<br/>
    /// IMPORTANT: It is necessary to call this method when you stop using a blob. Failure to do so will cause a memory leak.
    /// </remarks>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void git_blob_free(Git2.Blob* blob);

    /// <summary>
    /// Get the id of a blob.
    /// </summary>
    /// <param name="blob">a previously loaded blob.</param>
    /// <returns>SHA1 hash for this blob.</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitObjectID* git_blob_id(Git2.Blob* blob);

    /// <summary>
    /// Determine if the blob content is most certainly binary or not.
    /// </summary>
    /// <param name="blob">The blob which content should be analyzed</param>
    /// <returns>1 if the content of the blob is detected as binary; 0 otherwise.</returns>
    /// <remarks>
    /// The heuristic used to guess if a file is binary is taken from core git:
    /// Searching for NUL bytes and looking for a reasonable ratio of printable
    /// to non-printable characters among the first 8000 bytes.
    /// </remarks>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int git_blob_is_binary(Git2.Blob* blob);

    /// <summary>
    /// Lookup a blob object from a repository.
    /// </summary>
    /// <param name="blob_out">pointer to store a pointer to the looked up blob</param>
    /// <param name="repository">the repo to use when locating the blob.</param>
    /// <param name="id">identity of the blob to locate.</param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_blob_lookup(Git2.Blob** blob_out, Git2.Repository* repository, GitObjectID* id);

    /// <summary>
    /// Lookup a blob object from a repository, given a prefix of its identifier (short id).
    /// </summary>
    /// <param name="blob_out">pointer to store a pointer to the looked up blob</param>
    /// <param name="repository">the repo to use when locating the blob.</param>
    /// <param name="id">identity of the blob to locate.</param>
    /// <param name="length">the length of the short identifier</param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_blob_lookup_prefix(Git2.Blob** blob_out, Git2.Repository* repository, GitObjectID* id, nuint length);

    /// <summary>
    /// Get the repository that contains the blob.
    /// </summary>
    /// <param name="blob">A previously loaded blob.</param>
    /// <returns>Repository that contains this blob.</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl), typeof(CallConvSuppressGCTransition)])]
    public static partial Git2.Repository* git_blob_owner(Git2.Blob* blob);

    /// <summary>
    /// Get a read-only buffer with the raw content of a blob.
    /// </summary>
    /// <param name="blob">pointer to the blob</param>
    /// <returns>the pointer, or NULL on error</returns>
    /// <remarks>
    /// A pointer to the raw content of a blob is returned; this pointer is
    /// owned publicly by the object and shall not be free'd. The pointer
    /// may be invalidated at a later time.
    /// </remarks>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl), typeof(CallConvSuppressGCTransition)])]
    public static partial byte* git_blob_rawcontent(Git2.Blob* blob);

    /// <summary>
    /// Get the size in bytes of the contents of a blob
    /// </summary>
    /// <param name="blob">pointer to the blob</param>
    /// <returns>size in bytes</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl), typeof(CallConvSuppressGCTransition)])]
    public static partial ulong git_blob_rawsize(Git2.Blob* blob);

    /// <summary>
    /// Native Signature: <c>int git_blob_filter_options_init(git_blob_filter_options *opts, unsigned int version)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_blob_filter_options_init(GitBlobFilterOptions* opts, uint version);
}
