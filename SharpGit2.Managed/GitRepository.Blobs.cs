using System.Diagnostics;

using CommunityToolkit.HighPerformance.Buffers;

using Mono.Unix.Native;

using SharpGit2.Managed.Filter;
using SharpGit2.Managed.Internal;
using SharpGit2.Managed.ObjectDB;

namespace SharpGit2.Managed;

public partial class GitRepository
{
    /// <summary>
    /// Writes <paramref name="data"/> to the object database as a blob.
    /// </summary>
    public GitObjectID CreateBlob(ReadOnlySpan<byte> data)
    {
        return this.ObjectDatabase.Write(data, GitObjectType.Blob);
    }

    /// <summary>
    /// Writes the file at <paramref name="relativePath"/> in the working directory to the object database as a blob,
    /// through the filters that apply to it.
    /// </summary>
    /// <exception cref="GitBareRepositoryException">The repository has no working directory.</exception>
    /// <exception cref="GitDirectoryException">The path is a directory.</exception>
    public GitObjectID CreateBlobFromWorkdir(string relativePath)
    {
        ArgumentNullException.ThrowIfNull(relativePath);

        return this.CreateBlobFromPaths(out _, null, relativePath, 0, tryLoadFilters: true);
    }

    /// <summary>
    /// Writes the file at <paramref name="path"/> to the object database as a blob. When the file is in the working directory, the filters that apply to it are
    /// used; a file anywhere else is written as it is.
    /// </summary>
    /// <param name="path">The file; a relative path is relative to the current directory.</param>
    /// <exception cref="GitOSException">The path can't be resolved (it doesn't exist).</exception>
    /// <exception cref="GitDirectoryException">The path is a directory.</exception>
    public GitObjectID CreateBlobFromDisk(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        // The absolute path with symbolic links resolved
        string fullPath = GitPath.RealPath(Path.GetFullPath(path))
            ?? throw new GitOSException($"failed to resolve path '{path}'");

        string? hintPath = this.WorkingDirectory is { } workDir && fullPath.StartsWith(workDir, StringComparison.Ordinal)
            ? fullPath[workDir.Length..]
            : null;

        return this.CreateBlobFromPaths(out _, fullPath, hintPath, 0, hintPath != null);
    }

    /// <summary>
    /// Opens a stream that writes a blob: write the contents, then call
    /// <see cref="GitBlobWriteStream.Commit"/> for the blob's id. Disposing the stream without committing discards it.
    /// </summary>
    /// <remarks>
    /// The contents are buffered in a temporary file in the objects directory, which is then written
    /// like <see cref="CreateBlobFromDisk"/>.
    /// </remarks>
    /// <param name="hintPath">
    /// The path in the repository that picks the filters (CRLF conversion, ...), or <see langword="null"/> for none.
    /// </param>
    public GitBlobWriteStream CreateBlobFromStream(string? hintPath = null)
    {
        string path = Path.Join(this.GetItemPath(GitRepositoryItemType.Objects), "streamed");

        return new GitBlobWriteStream(this, path, hintPath);
    }

    /// <summary>
    /// Writes the rest of <paramref name="content"/> to the object database as a blob, through the filters that apply
    /// to <paramref name="hintPath"/> (see <see cref="CreateBlobFromStream(string?)"/>).
    /// </summary>
    public GitObjectID CreateBlobFromStream(Stream content, string? hintPath = null)
    {
        ArgumentNullException.ThrowIfNull(content);

        using var stream = this.CreateBlobFromStream(hintPath);

        content.CopyTo(stream);

        return stream.Commit();
    }

    /// <summary>
    /// The id <paramref name="path"/> would have as an object, after the filters (like CRLF conversion) that apply to
    /// it. Nothing is written.
    /// </summary>
    /// <param name="path">A path in the working directory (relative or absolute), or any file.</param>
    /// <param name="asPath">
    /// The path that picks the filters; <see langword="null"/> for <paramref name="path"/> itself when it's in the working
    /// directory, and the empty string for no filters.
    /// </param>
    /// <param name="type">The type of object to hash the contents as.</param>
    public GitObjectID HashFile(string path, GitObjectType type = GitObjectType.Blob, string? asPath = null)
    {
        ArgumentNullException.ThrowIfNull(path);

        string fullPath = PathUtilities.JoinUnrooted(path, this.WorkingDirectory, out _);

        GitPath.ValidatePathLength(this, fullPath);

        // A null asPath derives it from the path
        if (asPath == null)
        {
            asPath = this.WorkingDirectory is { } workDir && fullPath.StartsWith(workDir, StringComparison.Ordinal)
                ? fullPath[workDir.Length..]
                : "";
        }

        // An empty asPath means no filters
        var filters = asPath.Length > 0
            ? GitFilterList.Load(this, null, asPath, GitFilterMode.ToODB, GitFilterFlags.Default)
            : null;

        using var file = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

        return GitObjectDatabase.HashFileStream(file, type, this.ObjectIdType, filters);
    }

    /// <summary>
    /// The full path of <paramref name="path"/> in the working directory.
    /// </summary>
    internal string GetWorkingDirectoryPath(string path)
    {
        string workDir = this.WorkingDirectory
            ?? throw new GitBareRepositoryException("repository has no working directory");

        string fullPath = GitPath.PosixJoin(workDir, path);

        GitPath.ValidatePathLength(this, fullPath);

        return fullPath;
    }

    /// <summary>
    /// Writes a file to the object database as a blob, through the filters that apply to the hint path.
    /// </summary>
    /// <param name="stat">The <c>lstat</c> of the file that was read.</param>
    /// <param name="contentPath">The file to read, or <see langword="null"/> for <paramref name="hintPath"/>
    /// in the working directory.</param>
    /// <param name="hintPath">The path in the repository, which picks the filters.</param>
    /// <param name="hintMode">The mode to treat the file as (a symlink or not), or 0 for the mode on disk.</param>
    /// <param name="tryLoadFilters">Whether to apply the filters of <paramref name="hintPath"/>.</param>
    internal GitObjectID CreateBlobFromPaths(
        out Stat stat,
        string? contentPath,
        string? hintPath,
        uint hintMode,
        bool tryLoadFilters)
    {
        Debug.Assert(hintPath != null || !tryLoadFilters);

        contentPath ??= this.GetWorkingDirectoryPath(hintPath!);

        FileSystemHelpers.p_lstat(contentPath, out stat, throwOnError: true);

        if (stat.st_mode.IsDirectory)
        {
            throw new GitDirectoryException($"cannot create blob from '{contentPath}': it is a directory");
        }

        var odb = this.ObjectDatabase;
        long size = stat.st_size;
        uint mode = hintMode != 0 ? hintMode : (uint)stat.st_mode;

        if ((mode & 0xF000) == 0xA000)
        {
            return WriteSymlink(odb, contentPath, size);
        }

        // Load the filters for writing this file to the object database
        var filters = tryLoadFilters
            ? GitFilterList.Load(this, null, hintPath!, GitFilterMode.ToODB, GitFilterFlags.Default)
            : null;

        if (filters == null)
        {
            // No filters need to be applied, stream directly from disk
            return WriteFileStream(odb, contentPath, size);
        }

        using var filtered = new ArrayPoolBufferWriter<byte>();

        filters.ApplyToFile(this, contentPath, filtered);

        return odb.Write(filtered.WrittenSpan, GitObjectType.Blob);
    }

    // Writes the file's content to the object database as a stream
    private static GitObjectID WriteFileStream(GitObjectDatabase odb, string path, long size)
    {
        using var stream = odb.OpenWriteStream(size, GitObjectType.Blob);
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

        long written = 0;
        byte[] buffer = new byte[65536];
        int read;

        while ((read = file.Read(buffer)) > 0)
        {
            stream.Write(buffer, 0, read);
            written += read;
        }

        if (written != size)
        {
            throw new GitOSException("failed to read file into stream");
        }

        return stream.FinalizeWrite();
    }

    // Writes a symbolic link as a blob holding its target
    private static GitObjectID WriteSymlink(GitObjectDatabase odb, string path, long linkSize)
    {
        byte[] target = new byte[checked((int)linkSize)];

        if (!FileSystemHelpers.p_readlink(path, target, out int written) || written != target.Length)
        {
            throw new GitOSException($"failed to create blob: cannot read symlink '{path}'");
        }

        return odb.Write(target, GitObjectType.Blob);
    }
}
