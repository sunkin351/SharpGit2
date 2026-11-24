using System.Runtime.InteropServices;
using System.Text;

using Mono.Unix.Native;

using TerraFX.Interop.Windows;

using UnixSyscall = Mono.Unix.Native.Syscall;

namespace SharpGit2.Managed.Internal;

#pragma warning disable CA1416

/// <summary>
/// Flags for removing a directory tree.
/// </summary>
[Flags]
internal enum DirectoryRemoveOptions
{
    /// <summary>
    /// Remove a hierarchy of empty directories; anything else in it is an error. The default.
    /// </summary>
    EmptyHierarchy = 0,

    /// <summary>
    /// Remove the files in the hierarchy too.
    /// </summary>
    RemoveFiles = 1 << 0,

    /// <summary>
    /// Leave directories that aren't empty, without an error.
    /// </summary>
    SkipNonEmpty = 1 << 1,

    /// <summary>
    /// Then remove the parent directories that are left empty, up to the base.
    /// </summary>
    EmptyParents = 1 << 2,

    /// <summary>
    /// Remove a file that is in the way of the path (<c>ENOTDIR</c>).
    /// </summary>
    RemoveBlockers = 1 << 3,

    /// <summary>
    /// Don't remove the directory itself, only its content.
    /// </summary>
    SkipRoot = 1 << 4
}

// The parts of the file system helpers that checkout uses
internal static partial class FileSystemHelpers
{
    // The deepest directory tree that removal recurses into
    private const int RemoveMaxDepth = 100;

    /// <summary>
    /// Creates the directories of <paramref name="relativePath"/> under <paramref name="basePath"/>, which must exist
    /// (unless <see cref="DirectoryCreateOptions.Path"/> is set, only the last one is created).
    /// </summary>
    /// <param name="cache">
    /// Directories known to exist, which are skipped; the ones this makes or finds are added.
    /// </param>
    /// <exception cref="GitFileSystemException">
    /// A path component exists but isn't a directory, or the path isn't a directory after all.
    /// </exception>
    /// <exception cref="GitOSException">A file system call failed.</exception>
    /// <param name="relativePath">The directories to create, relative to <paramref name="basePath"/>.</param>
    /// <param name="basePath">The existing directory to create them in, or <see langword="null"/> for the current one.</param>
    /// <param name="mode">The permissions of the created directories.</param>
    /// <param name="flags">How to create them.</param>
    internal static void CreateDirectoryRelative(
        string relativePath,
        string? basePath,
        UnixFileMode mode,
        DirectoryCreateOptions flags,
        HashSet<string>? cache = null)
    {
        // Build the path and find the "root" where to start calling mkdir
        string makePath = PathUtilities.JoinUnrooted(relativePath, basePath, out int root);

        makePath = CanonicalizeForCreate(makePath, flags);

        if (makePath.Length == 0)
        {
            return;
        }

        // Without Path, only the last component is made
        if ((flags & DirectoryCreateOptions.Path) == 0)
        {
            root = makePath.LastIndexOf('/');
        }

        // Advance root past the drive name or network mount prefix
        int minRootLength = NativeRootOffset(makePath);

        if (root < minRootLength)
        {
            root = minRootLength;
        }

        while (root >= 0 && root < makePath.Length && makePath[root] == '/')
        {
            ++root;
        }

        root = Math.Clamp(root, 0, makePath.Length);

        bool reachedEnd = false;

        // Walk down the tail of the path, making each directory
        for (int tail = root; tail < makePath.Length;)
        {
            bool mkdirAttempted = false;

            // Advance the tail to include the next path component
            while (tail < makePath.Length && makePath[tail] == '/')
            {
                tail++;
            }

            while (tail < makePath.Length && makePath[tail] != '/')
            {
                tail++;
            }

            string component = makePath[..tail];
            reachedEnd = tail == makePath.Length;

            if (cache != null && cache.Contains(component))
            {
                continue;
            }

            Stat st;

        retryLStat:
            var lstat = LinkStat(component, out st, false);

            if (lstat != FileSystemResult.Success)
            {
                if (mkdirAttempted || lstat != FileSystemResult.NotFound)
                {
                    throw new GitOSException($"cannot access component in path '{component}'");
                }

                mkdirAttempted = true;

                var result = p_mkdir(component, mode);

                if (result != FileSystemResult.Success)
                {
                    if (result == FileSystemResult.AlreadyExists)
                    {
                        goto retryLStat;
                    }

                    throw new GitOSException($"failed to make directory '{component}'");
                }

                st = default;
            }
            else
            {
                ValidateCreatedDirectory(component, ref st, mode, flags);
            }

            // chmod if requested and needed
            if (((reachedEnd && (flags & DirectoryCreateOptions.ChangeMode) != 0)
                 || (flags & DirectoryCreateOptions.ChangeModePath) != 0)
                && (UnixFileMode)st.st_mode != mode
                && !p_chmod(component, mode))
            {
                throw new GitOSException($"failed to set permissions on '{component}'");
            }

            cache?.Add(component);
        }

        // Verify that the full path is a directory, if requested and not already known to be
        if ((flags & DirectoryCreateOptions.VerifyDirectory) != 0
            && !reachedEnd
            && (!p_stat(makePath, out var final) || !final.st_mode.IsDirectory))
        {
            throw new GitFileSystemException($"path is not a directory '{makePath}'");
        }
    }

    /// <summary>
    /// Stats a path without following symlinks, keeping the reason it failed.
    /// <paramref name="posixly"/> selects the POSIX-style variant.
    /// </summary>
    internal static FileSystemResult LinkStat(string path, out Stat st, bool posixly)
    {
        return OperatingSystem.IsWindows()
            ? Win32FileSystem.QueryLinkStat(path, out st, posixly)
            : UnixFileSystem.QueryLinkStat(path, out st, posixly);
    }

    /// <summary>
    /// Checks a directory that already exists against the create flags.
    /// </summary>
    private static void ValidateCreatedDirectory(string path, ref Stat st, UnixFileMode mode, DirectoryCreateOptions flags)
    {
        // With an exclusive create, an existing directory is an error
        if ((flags & DirectoryCreateOptions.Exclusive) != 0)
        {
            throw new GitFileSystemException($"failed to make directory '{path}': directory exists");
        }

        if ((st.st_mode.IsRegularFile && (flags & DirectoryCreateOptions.RemoveFiles) != 0)
            || (st.st_mode.IsSymbolicLink && (flags & DirectoryCreateOptions.RemoveSymlinks) != 0))
        {
            if (!p_unlink(path))
            {
                throw new GitFileSystemException(
                    $"failed to remove {(st.st_mode.IsSymbolicLink ? "symlink" : "file")} '{path}'");
            }

            if (p_mkdir(path, mode) != FileSystemResult.Success)
            {
                throw new GitFileSystemException($"failed to make directory '{path}'");
            }
        }
        else if (st.st_mode.IsSymbolicLink)
        {
            // Stat the target again, to make sure it's a directory
            if (!p_stat(path, out st))
            {
                throw new GitFileSystemException($"failed to make directory '{path}'");
            }
        }
        else if (!st.st_mode.IsDirectory)
        {
            throw new GitFileSystemException($"failed to make directory '{path}': directory exists");
        }
    }

    /// <summary>
    /// Trims the trailing separators (but not the root's) and the components to skip.
    /// Empty when nothing is left to make.
    /// </summary>
    private static string CanonicalizeForCreate(string path, DirectoryCreateOptions flags)
    {
        if (path.Length == 0)
        {
            throw new GitOSException("attempt to create empty path");
        }

        int rootLength = NativeRootOffset(path) + 1; // 0 for relative paths

        int end = path.Length;

        while (end > rootLength && path[end - 1] == '/')
        {
            end--;
        }

        string result = path[..end];

        // When the last components aren't to be made, truncate them
        if ((flags & DirectoryCreateOptions.SkipLast2) != 0)
        {
            result = NativeDirectoryName(result);
            flags |= DirectoryCreateOptions.SkipLast;
        }

        if ((flags & DirectoryCreateOptions.SkipLast) != 0)
        {
            result = NativeDirectoryName(result);
        }

        // Given (or trimmed to) the root, there is nothing to do
        return result.Length <= rootLength ? "" : result;
    }

    /// <summary>
    /// The offset of the root separator ("/" is 0, "C:/" is 2), or -1 for a relative path.
    /// </summary>
    private static int NativeRootOffset(ReadOnlySpan<char> path)
    {
        int rootLength = PathUtilities.GetRootLength(path);

        return rootLength == 0 ? -1 : rootLength - 1;
    }

    /// <summary>
    /// The directory part of a path: "a/b" is "a", "a" is "." and "/a" is "/".
    /// </summary>
    private static string NativeDirectoryName(string path)
    {
        int end = path.Length;

        // Strip the trailing separators, then the last component
        while (end > 1 && path[end - 1] == '/')
        {
            end--;
        }

        while (end > 0 && path[end - 1] != '/')
        {
            end--;
        }

        if (end == 0)
        {
            return ".";
        }

        // Strip the separators before it, but not the root
        int rootLength = PathUtilities.GetRootLength(path);

        while (end > rootLength && end > 1 && path[end - 1] == '/')
        {
            end--;
        }

        return path[..end];
    }

    /// <summary>
    /// Removes <paramref name="path"/> (under <paramref name="basePath"/>) as <paramref name="flags"/> say.
    /// </summary>
    /// <exception cref="GitOSException">Something couldn't be removed.</exception>
    internal static void RemoveDirectoryRecursive(string path, string? basePath, DirectoryRemoveOptions flags)
    {
        string fullPath = PathUtilities.JoinUnrooted(path, basePath, out _);
        var data = new RemoveData(basePath ?? "", flags);

        RemoveRecursive(ref data, fullPath);

        // Remove the parents that are now empty, if requested
        if ((flags & DirectoryRemoveOptions.EmptyParents) != 0)
        {
            RemoveEmptyParents(in data, fullPath);
        }
    }

    private struct RemoveData(string basePath, DirectoryRemoveOptions flags)
    {
        public readonly string Base = basePath;
        public readonly DirectoryRemoveOptions Flags = flags;
        public int Depth;
    }

    /// <summary>
    /// Removes a path in a directory tree, recursing into directories.
    /// </summary>
    private static void RemoveRecursive(ref RemoveData data, string path)
    {
        if (data.Depth > RemoveMaxDepth)
        {
            throw CannotRemove(path, "directory nesting too deep");
        }

        switch (LinkStat(path, out var st, true))
        {
            case FileSystemResult.Success:
                break;

            case FileSystemResult.NotFound:
                return;

            case FileSystemResult.NotDirectory:
                // Removing a/b/c/d/e when a/b is a regular file: the file is in the way
                if ((data.Flags & DirectoryRemoveOptions.RemoveBlockers) == 0)
                {
                    throw CannotRemove(path, "parent is not directory");
                }

                RemoveFirstParent(path, data.Base);
                return;

            default:
                throw new GitOSException($"could not rmdir '{path}'");
        }

        if (st.st_mode.IsDirectory)
        {
            data.Depth++;

            foreach (string child in Directory.EnumerateFileSystemEntries(path))
            {
                RemoveRecursive(ref data, child.Replace('\\', '/'));
            }

            data.Depth--;

            if (data.Depth == 0 && (data.Flags & DirectoryRemoveOptions.SkipRoot) != 0)
            {
                return;
            }

            var result = p_rmdir(path);

            if (result != FileSystemResult.Success
                && !((data.Flags & DirectoryRemoveOptions.SkipNonEmpty) != 0
                     && result is FileSystemResult.NotEmpty or FileSystemResult.Busy))
            {
                throw new GitOSException($"could not rmdir '{path}'");
            }
        }
        else if ((data.Flags & DirectoryRemoveOptions.RemoveFiles) != 0)
        {
            if (!p_unlink(path))
            {
                throw new GitOSException($"could not remove '{path}'");
            }
        }
        else if ((data.Flags & DirectoryRemoveOptions.SkipNonEmpty) == 0)
        {
            throw CannotRemove(path, "still present");
        }
    }

    /// <summary>
    /// Removes the file that is in the way of <paramref name="path"/>.
    /// </summary>
    private static void RemoveFirstParent(string path, string ceiling)
    {
        int end = path.Length;

        while (true)
        {
            end = path.LastIndexOf('/', Math.Max(end - 1, 0));

            if (end <= 0)
            {
                return;
            }

            string parent = path[..end];

            if (!parent.StartsWith(ceiling, StringComparison.Ordinal))
            {
                return;
            }

            var lstat = LinkStat(parent, out var st, true);

            if (lstat == FileSystemResult.Success)
            {
                if (st.st_mode.IsRegularFile || st.st_mode.IsSymbolicLink)
                {
                    if (!p_unlink(parent))
                    {
                        throw CannotRemove(parent, "cannot remove parent");
                    }
                }
                else if (!st.st_mode.IsDirectory)
                {
                    // A parent that is not a regular file can't be removed
                    throw CannotRemove(parent, "cannot remove parent");
                }

                return;
            }

            if (lstat != FileSystemResult.NotDirectory)
            {
                throw CannotRemove(parent, "cannot remove parent");
            }
        }
    }

    /// <summary>
    /// Removes the parents of <paramref name="path"/> up to the base while they're empty.
    /// </summary>
    private static void RemoveEmptyParents(in RemoveData data, string path)
    {
        foreach (var current in GitPath.WalkUp(path, data.Base))
        {
            if (current.Length <= data.Base.Length)
            {
                return;
            }

            string directory = current.ToString();

            switch (p_rmdir(directory))
            {
                case FileSystemResult.Success:
                case FileSystemResult.NotFound:
                case FileSystemResult.NotDirectory:
                    break;

                case FileSystemResult.Busy when (data.Flags & DirectoryRemoveOptions.SkipNonEmpty) == 0:
                    throw new GitOSException($"could not rmdir '{directory}'");

                case FileSystemResult.NotEmpty:
                case FileSystemResult.Busy:
                    return;

                default:
                    throw new GitOSException($"could not rmdir '{directory}'");
            }
        }
    }

    private static GitOSException CannotRemove(string path, string message)
    {
        return new GitOSException($"could not remove directory '{path}': {message}");
    }

    /// <summary>
    /// Removes an empty directory.
    /// </summary>
    internal static unsafe FileSystemResult p_rmdir(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            fixed (char* pPath = path)
            {
                if (Windows.RemoveDirectoryW(pPath))
                {
                    return FileSystemResult.Success;
                }
            }

            return (uint)Marshal.GetLastWin32Error() switch
            {
                ERROR.ERROR_DIR_NOT_EMPTY => FileSystemResult.NotEmpty,
                ERROR.ERROR_FILE_NOT_FOUND or ERROR.ERROR_PATH_NOT_FOUND => FileSystemResult.NotFound,
                ERROR.ERROR_DIRECTORY => FileSystemResult.NotDirectory,
                ERROR.ERROR_SHARING_VIOLATION => FileSystemResult.Busy,
                ERROR.ERROR_ACCESS_DENIED => FileSystemResult.AccessDenied,
                _ => FileSystemResult.GenericError
            };
        }

        if (UnixSyscall.rmdir(path) == 0)
        {
            return FileSystemResult.Success;
        }

        return UnixSyscall.GetLastError() switch
        {
            Errno.ENOTEMPTY or Errno.EEXIST => FileSystemResult.NotEmpty,
            Errno.EBUSY => FileSystemResult.Busy,
            Errno.ENOENT => FileSystemResult.NotFound,
            Errno.ENOTDIR => FileSystemResult.NotDirectory,
            Errno.EACCES => FileSystemResult.AccessDenied,
            _ => FileSystemResult.GenericError
        };
    }

    /// <summary>
    /// Writes the target of a symbolic link into a regular file, for file systems without links (<c>core.symlinks</c> false).
    /// </summary>
    internal static void CreateFakeSymlink(string target, string path)
    {
        // Create the parent directories, then the file itself
        CreateDirectoryRelative(path, null, Constants.DirectoryMode, DirectoryCreateOptions.Path | DirectoryCreateOptions.SkipLast);

        var options = new FileStreamOptions
        {
            Mode = FileMode.Create,
            Access = FileAccess.Write,
            Share = FileShare.ReadWrite | FileShare.Delete
        };

        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = Constants.BlobFileMode;
        }

        using var file = new FileStream(path, options);
        file.Write(Encoding.UTF8.GetBytes(target));
    }
}
