using System.Buffers;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO.Enumeration;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Runtime.Versioning;
using System.Text;

using Microsoft.Win32.SafeHandles;

using Mono.Unix;
using Mono.Unix.Native;

using TerraFX.Interop.Windows;

using ValueCollections;

using StatMode = Mono.Unix.Native.FilePermissions;
using UnixSyscall = Mono.Unix.Native.Syscall;

namespace SharpGit2.Managed.Internal;

#pragma warning disable CA1416

[Flags]
internal enum DirectoryCreateOptions
{
    None = 0,

    /// <summary>
    /// Generate an exception if the directory exists.
    /// </summary>
    Exclusive = 1,

    /// <summary>
    /// Create all components in the path.
    /// </summary>
    Path = 2,

    /// <summary>
    /// "chmod" the final directory entry after creation.
    /// </summary>
    ChangeMode = 4,

    /// <summary>
    /// "chmod" each directory component in the path.
    /// </summary>
    ChangeModePath = 8,

    /// <summary>
    /// Leave off the last component of the path.
    /// </summary>
    SkipLast = 16,

    /// <summary>
    /// Leave off the last 2 components of the path.
    /// </summary>
    SkipLast2 = 32,

    /// <summary>
    /// Confirm the final item is a directory, and not a file.
    /// </summary>
    VerifyDirectory = 64,

    /// <summary>
    /// Remove files and recreate directories
    /// </summary>
    RemoveFiles = 128,

    /// <summary>
    /// Remove symlinks and recreate directories
    /// </summary>
    RemoveSymlinks = 256,

    Default = Path
}

/// <summary>
/// These are OS helpers that are crucial for being performant
/// and avoiding exceptions.
/// </summary>
internal static partial class FileSystemHelpers
{
    public const UnixFileMode AllPerms = Constants.FileModeAllPermissions;
    private const int Win32Retries = 10;

    public static void CreateDirectory(
        string path,
        UnixFileMode mode,
        DirectoryCreateOptions options = DirectoryCreateOptions.Default)
    {
        path = Path.GetFullPath(path);
        if (OperatingSystem.IsWindows())
        {
            CreateDirectoryInternal<Win32FileSystem>(path, mode, options);
        }
        else
        {
            CreateDirectoryInternal<UnixFileSystem>(path, mode, options);
        }
    }

    private static void CreateDirectoryInternal<TFileSystem>(
        string path,
        UnixFileMode mode,
        DirectoryCreateOptions options)
        where TFileSystem : struct, IFileSystem
    {
        string makePath = CreateDirectoryCanonicalize(path, options);
        string? parentPath = makePath;

        if (makePath.Length == 0)
        {
            return;
        }

        int rootLen = Path.GetPathRoot(path.AsSpan()).Length;

        Stat parentStat = default;

        InlineArray4<string> initialStackBuffer = default;

        using var stack = ValueStack<string>.FromBuffer(initialStackBuffer);

        while (!string.IsNullOrEmpty(parentPath))
        {
            if (TFileSystem.QueryStat(parentPath, out parentStat) == FileSystemResult.Success)
            {
                break;
            }

            stack.Push(parentPath);

            parentPath = Path.GetDirectoryName(parentPath);

            if (parentPath is null or "/" || parentPath.Length <= rootLen)
            {
                break;
            }

            if ((options & DirectoryCreateOptions.Path) == 0)
            {
                break;
            }
        }

        if (stack.Count == 0)
        {
            CreateDirectoryValidateDirectory<TFileSystem>(makePath, ref parentStat, mode, options);
            CreateDirectoryValidateMode(makePath, ref parentStat, true, mode, options);
            return;
        }

        while (stack.TryPop(out string? component))
        {
            bool creationAttempted = false;

        retryLStat:
            switch (TFileSystem.QueryLinkStat(component, out var current))
            {
                case FileSystemResult.Success:
                    CreateDirectoryValidateDirectory<TFileSystem>(component, ref current, mode, options);
                    break;
                case FileSystemResult.NotFound:
                    if (creationAttempted)
                    {
                        goto default;
                    }

                    creationAttempted = true;
                    var result = TFileSystem.CreateDirectory(component, mode);
                    if (result != FileSystemResult.Success)
                    {
                        if (result == FileSystemResult.AlreadyExists)
                        {
                            goto retryLStat;
                        }

                        throw new GitOSException(
                            $"Failed to create directory '{component}'!",
                            TFileSystem.GetExceptionForLastError());
                    }

                    break;
                default:
                    throw new GitOSException($"Cannot access component in path '{component}'!", TFileSystem.GetExceptionForLastError());
            }

            CreateDirectoryValidateMode(component, ref current, stack.Count == 0, mode, options);
        }

        if ((options & DirectoryCreateOptions.VerifyDirectory) != 0)
        {
            if (TFileSystem.QueryStat(makePath, out parentStat) != FileSystemResult.Success
                || !parentStat.st_mode.IsDirectory)
            {
                throw new GitOSException("Path is not a directory!");
            }
        }
    }

    private static void CreateDirectoryValidateDirectory<TFileSystem>(
        string path,
        ref Stat stat,
        UnixFileMode mode,
        DirectoryCreateOptions options)
        where TFileSystem : struct, IFileSystem
    {
        if ((options & DirectoryCreateOptions.Exclusive) != 0)
        {
            throw new GitFileSystemException($"Failed to make directory '{path}': Directory already exists.");
        }

        if ((stat.st_mode.IsRegularFile && (options & DirectoryCreateOptions.RemoveFiles) != 0)
            || (stat.st_mode.IsSymbolicLink && (options & DirectoryCreateOptions.RemoveSymlinks) != 0))
        {
            if (TFileSystem.DeleteEntry(path) != FileSystemResult.Success)
            {
                string typeName = stat.st_mode.IsSymbolicLink
                    ? "symlink"
                    : "file";

                throw new GitOSException(
                    $"Failed to remove {typeName} '{path}'",
                    TFileSystem.GetExceptionForLastError());
            }

            if (TFileSystem.CreateDirectory(path, mode) != FileSystemResult.Success)
            {
                throw new GitOSException($"Failed to create directory '{path}'")
                {
                    HResult = TFileSystem.GetExceptionForLastError()!.HResult
                };
            }
        }
        else if (stat.st_mode.IsSymbolicLink)
        {
            if (TFileSystem.QueryStat(path, out stat) != FileSystemResult.Success)
            {
                throw new GitOSException(
                    $"Failed to create directory '{path}'",
                    TFileSystem.GetExceptionForLastError());
            }
        }
        else if (!stat.st_mode.IsDirectory)
        {
            throw new GitFileSystemException($"Failed to create directory '{path}': path exists but is not a directory.");
        }
    }

    private static void CreateDirectoryValidateMode(
        string path,
        ref Stat stat,
        bool terminalPath,
        UnixFileMode mode,
        DirectoryCreateOptions options)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        if (((terminalPath && (options & DirectoryCreateOptions.ChangeMode) != 0)
             || (options & DirectoryCreateOptions.ChangeModePath) != 0) && stat.st_mode.Permissions != mode)
        {
            if (!p_chmod(path, mode))
            {
                throw new GitOSException($"Failed to set permissions on '{path}'")
                {
                    HResult = Marshal.GetLastSystemError()
                };
            }
        }
    }

    /// <summary>
    /// Changes the mode of a file; does nothing on Windows, which has no Unix modes.
    /// </summary>
    /// <returns>False when it failed; the error is in <see cref="Marshal.GetLastSystemError"/>.</returns>
    internal static bool p_chmod(string path, UnixFileMode mode)
    {
        if (OperatingSystem.IsWindows())
        {
            return true;
        }

        GitMetrics.ChangeModeCalls.Add(1);

        return chmod(path, mode) == 0;

        [DllImport("libc", EntryPoint = "chmod", SetLastError = true, ExactSpelling = true)]
        static extern int chmod([MarshalAs(UnmanagedType.LPUTF8Str)] string path, UnixFileMode mode);
    }

    /// <summary>
    /// Creates a hard link to <paramref name="existingFile"/>. Returns false where that is not possible (e.g. across
    /// file systems, or on Windows, where it is not attempted).
    /// </summary>
    internal static bool TryCreateHardLink(string existingFile, string newFile)
    {
        if (OperatingSystem.IsWindows())
        {
            return false;
        }

        return link(existingFile, newFile) == 0;

        [DllImport("libc", EntryPoint = "link", SetLastError = true, ExactSpelling = true)]
        static extern int link([MarshalAs(UnmanagedType.LPUTF8Str)] string oldPath, [MarshalAs(UnmanagedType.LPUTF8Str)] string newPath);
    }

    /// <summary>
    /// Copies a directory tree, hard linking the files when <paramref name="linkFiles"/> is set and possible.
    /// Existing directories are merged; existing files are an error.
    /// </summary>
    /// <remarks>
    /// When linking fails, this falls back to copying each file instead.
    /// </remarks>
    internal static void CopyDirectoryRecursive(string from, string to, bool linkFiles)
    {
        Directory.CreateDirectory(to);

        foreach (string entry in Directory.EnumerateFileSystemEntries(from))
        {
            string target = Path.Combine(to, Path.GetFileName(entry));

            if (Directory.Exists(entry))
            {
                CopyDirectoryRecursive(entry, target, linkFiles);
            }
            else if (!linkFiles || !TryCreateHardLink(entry, target))
            {
                File.Copy(entry, target, false);
            }
        }
    }

    private static string CreateDirectoryCanonicalize(string path, DirectoryCreateOptions options)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);

        ReadOnlySpan<char> pathSpan = path;
        int rootLen = Path.GetPathRoot(pathSpan).Length;

        while (pathSpan.Length > rootLen && Path.EndsInDirectorySeparator(pathSpan))
        {
            pathSpan = Path.TrimEndingDirectorySeparator(pathSpan);
        }

        if ((options & (DirectoryCreateOptions.SkipLast2 | DirectoryCreateOptions.SkipLast)) != 0)
        {
            pathSpan = Path.GetDirectoryName(pathSpan);

            if ((options & DirectoryCreateOptions.SkipLast2) != 0)
            {
                pathSpan = Path.GetDirectoryName(pathSpan);
            }
        }

        return pathSpan.Length < rootLen
            ? string.Empty
            : pathSpan.Length == path.Length
                ? path
                : pathSpan.ToString();
    }

    public static unsafe void CreateEmptyFile(string path, UnixFileMode mode)
    {
        path = Path.GetFullPath(path);

        if (OperatingSystem.IsWindows())
        {
            HANDLE fileHandle;
            fixed (char* pPath = path)
            {
                fileHandle = Windows.CreateFileW(
                    pPath,
                    FILE.FILE_WRITE_ACCESS,
                    FILE.FILE_SHARE_READ | FILE.FILE_SHARE_WRITE,
                    null,
                    CREATE.CREATE_ALWAYS,
                    0,
                    default);
            }

            if (fileHandle == Windows.INVALID_HANDLE_VALUE)
            {
                throw Marshal.GetExceptionForHR(Marshal.GetHRForLastWin32Error())!;
            }

            bool success = Windows.CloseHandle(fileHandle);
            Debug.Assert(success);
        }
        else
        {
            int fd = UnixSyscall.creat(path, (StatMode)mode);

            if (fd < 0)
            {
                throw new GitOSException(Marshal.GetLastPInvokeErrorMessage())
                {
                    HResult = Marshal.GetLastPInvokeError()
                };
            }

            int result = UnixSyscall.close(fd);
            Debug.Assert(result == 0);
        }
    }

    public static bool PathExists(ReadOnlySpan<char> path)
    {
        return Path.Exists(GitPath.PathPool.GetOrAdd(path));

        //if (OperatingSystem.IsWindows())
        //{
        //    int bufferLen = checked(path.Length + 1);

        //    char[]? array = null;
        //    try
        //    {
        //        Span<char> buffer = bufferLen <= 256 ? stackalloc char[256] : (array = ArrayPool<char>.Shared.Rent(bufferLen));

        //        path.CopyTo(buffer);
        //        buffer[path.Length] = '\0';

        //        bool success;
        //        fixed (char* pBuffer = buffer)
        //            success = Windows.PathFileExistsW(pBuffer);

        //        if (success)
        //            return true;

        //        uint error = Windows.GetLastError();

        //        if (error is ERROR.ERROR_PATH_NOT_FOUND or ERROR.ERROR_FILE_NOT_FOUND)
        //            return false;

        //        Marshal.SetLastPInvokeError((int)error);

        //        throw Marshal.GetExceptionForHR(Marshal.GetHRForLastWin32Error())!;
        //    }
        //    finally
        //    {
        //        if (array != null)
        //            ArrayPool<char>.Shared.Return(array);
        //    }
        //}
        //else
        //{

        //}
    }

    [ThreadStatic]
    private static FileStreamOptions? _temporaryFileOptions;

    public static FileStream CreateTemporary(
        string filename,
        UnixFileMode mode,
        out string path,
        FileShare share = FileShare.None,
        FileOptions options = FileOptions.None)
    {
        var streamOptions = _temporaryFileOptions ??= new FileStreamOptions()
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.ReadWrite
        };

        streamOptions.Share = share;
        streamOptions.Options = options;

        if (!OperatingSystem.IsWindows())
        {
            streamOptions.UnixCreateMode = mode;
        }

        for (int tries = 32; tries > 0; --tries)
        {
            ulong rand = unchecked((ulong)Random.Shared.NextInt64());

            string pathtmp = $"{filename}_git2_{rand:X}";
            path = pathtmp;

            try
            {
                return new FileStream(pathtmp, streamOptions);
            }
            catch (IOException e) when (e.FileAlreadyExists)
            {
            }
        }

        throw new GitOSException("Failed to create temporary file!");
    }

    /// <summary>
    /// Fails if files are found. Will only delete empty directory trees.
    /// 
    /// </summary>
    /// <returns></returns>
    public static bool DeleteDirectoryRecursive(string path)
    {
        bool noFiles = true;
        try
        {
            foreach ((string childPath, bool flag) in new FileSystemEnumerable<(string, bool)>(path, (ref entry) =>
                     {
                         bool flag = !IsSymbolicLink(ref entry) && entry.IsDirectory; // treat symbolic links as files
                         return (entry.ToFullPath(), flag);
                     }, GetCompatible(null)))
            {
                noFiles &= flag;

                if (flag)
                {
                    noFiles &= DeleteDirectoryRecursive(childPath);
                }
            }

            if (noFiles)
            {
                try
                {
                    Directory.Delete(path);
                }
                catch (IOException e) when (e.HResult == HResult_ENotEmpty)
                {
                    // Someone created a file here before we could delete the directory.
                    noFiles = false;
                }
            }
        }
        catch (DirectoryNotFoundException) // Someone deleted it before we could, ignore
        {
        }

        return noFiles;
    }

    private static int HResult_ENotEmpty => OperatingSystem.IsWindows() ? -2147024751 : 39;

    [UnsafeAccessor(UnsafeAccessorKind.StaticMethod, Name = "get_Compatible")]
    private static extern EnumerationOptions GetCompatible(EnumerationOptions? options);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "get_IsSymbolicLink")]
    private static extern bool IsSymbolicLink(ref FileSystemEntry entry);

    [ThreadStatic]
    private static FileStreamOptions? _makeTemporary_Options;

    public static FileStream MakeAndOpenTemporary(ref string filename, UnixFileMode mode, FileOptions fileOptions = FileOptions.None, FileShare share = FileShare.None)
    {
        var options = _makeTemporary_Options ??= new FileStreamOptions()
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.ReadWrite
        };

        options.Share = share;
        options.Options = fileOptions;

        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = mode;
        }

        Span<char> rand = stackalloc char[16];
        string name = filename;

        var builder = new StringBuilder(name, name.Length + 6 + 16).Append("_git2_");
        int length = builder.Length;

        int tries = 32;
        while (tries-- > 0)
        {
            Random.Shared.GetHexString(rand, true);

            builder.Length = length;
            builder.Append(rand);

            try
            {
                string tpath = builder.ToString();

                var stream = new FileStream(tpath, options);

                filename = tpath;
                return stream;
            }
            catch (IOException e) when (e.FileAlreadyExists)
            {
            }
        }

        throw new GitFileSystemException($"Failed to create temporary file! Filename: '{builder}'");
    }

    public static void MakeTemporary(ref string filename, UnixFileMode mode)
    {
        var options = _makeTemporary_Options ??= new FileStreamOptions()
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.ReadWrite,
            Share = FileShare.None
        };

        options.Options = FileOptions.None;

        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = mode;
        }

        Span<char> rand = stackalloc char[16];
        string name = filename;

        var builder = new StringBuilder(name, name.Length + 6 + 16).Append("_git2_");
        int length = builder.Length;

        int tries = 32;
        while (tries-- > 0)
        {
            Random.Shared.GetHexString(rand, true);

            builder.Length = length;
            builder.Append(rand);

            try
            {
                string fullPath = builder.ToString();

                var stream = new FileStream(fullPath, options);
                stream.Dispose();

                filename = fullPath;
                return;
            }
            catch (IOException e) when (e.FileAlreadyExists)
            {
            }
        }

        throw new GitFileSystemException($"Failed to create temporary file! Filename: '{builder}'");
    }

    public static void FSyncDirectory(string directoryPath)
    {
        if (!OperatingSystem.IsWindows())
        {
            int fd = UnixSyscall.open(Path.GetFullPath(directoryPath), OpenFlags.O_RDONLY);

            if (fd < 0)
            {
                UnixMarshal.ThrowExceptionForLastError();
            }

            try
            {
                if (UnixSyscall.fsync(fd) < 0)
                {
                    UnixMarshal.ThrowExceptionForLastError();
                }
            }
            finally
            {
                _ = UnixSyscall.close(fd);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SymLinkData
    {
        public ushort SubstituteNameOffset;
        public ushort SubstituteNameLength;
        public ushort PrintNameOffset;
        public ushort PrintNameLength;
        public uint Flags;
        public char PathBufferStart;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MountPointData
    {
        public ushort SubstituteNameOffset;
        public ushort SubstituteNameLength;
        public ushort PrintNameOffset;
        public ushort PrintNameLength;
        public char PathBufferStart;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ReparseDataHeader
    {
        public uint ReparseTag;
        public ushort ReparseDataLength;
        public ushort Reserved;
        public byte DataBufferStart;
    }

    [SupportedOSPlatform("windows")]
    internal static unsafe bool TryWin32ReadLink(string path, [NotNullWhen(true)] out string? target)
    {
        HANDLE fileHandle;
        fixed (char* pPath = path)
        {
            fileHandle = Windows.CreateFileW(
                pPath,
                Windows.GENERIC_READ,
                FILE.FILE_SHARE_READ | FILE.FILE_SHARE_DELETE,
                null,
                OPEN.OPEN_EXISTING,
                FILE.FILE_FLAG_OPEN_REPARSE_POINT | FILE.FILE_FLAG_BACKUP_SEMANTICS,
                default);
        }

        if (fileHandle == Windows.INVALID_HANDLE_VALUE)
        {
            goto Fail;
        }

        try
        {
            const int reparseBufferSize = MAXIMUM.MAXIMUM_REPARSE_DATA_BUFFER_SIZE;
            byte* reparseBuffer = stackalloc byte[reparseBufferSize];

            uint written = 0;
            if (!Windows.DeviceIoControl(
                    fileHandle,
                    FSCTL.FSCTL_GET_REPARSE_POINT,
                    null,
                    0,
                    reparseBuffer,
                    reparseBufferSize,
                    &written,
                    null))
            {
                goto Fail;
            }

            var reparsePtr = (ReparseDataHeader*)reparseBuffer;
            ReadOnlySpan<char> targetSpan;

            switch (reparsePtr->ReparseTag)
            {
                case IO.IO_REPARSE_TAG_SYMLINK:
                    var symlinkData = (SymLinkData*)&reparsePtr->DataBufferStart;

                    targetSpan = MemoryMarshal.CreateReadOnlySpan(
                        ref Unsafe.Add(ref symlinkData->PathBufferStart, symlinkData->SubstituteNameOffset / sizeof(char)),
                        symlinkData->SubstituteNameLength / sizeof(char));
                    break;
                case IO.IO_REPARSE_TAG_MOUNT_POINT:
                    var mountPointData = (MountPointData*)&reparsePtr->DataBufferStart;

                    targetSpan = MemoryMarshal.CreateReadOnlySpan(
                        ref Unsafe.Add(ref mountPointData->PathBufferStart, mountPointData->SubstituteNameOffset / sizeof(char)),
                        mountPointData->SubstituteNameLength / sizeof(char));
                    break;
                default:
                    goto Fail;
            }

            if (targetSpan.StartsWith(@"\??\Volume{")) // if path is volume
            {
                goto Fail;
            }

            target = GitPath.TrimNamespace(targetSpan).ToString();
            return true;
        }
        finally
        {
            Windows.CloseHandle(fileHandle);
        }

    Fail:
        target = null;
        return false;
    }

    [SupportedOSPlatform("windows")]
    internal static unsafe string Win32ReadLink(string path)
    {
        HANDLE fileHandle;
        fixed (char* pPath = path)
        {
            fileHandle = Windows.CreateFileW(
                pPath,
                Windows.GENERIC_READ,
                FILE.FILE_SHARE_READ | FILE.FILE_SHARE_DELETE,
                null,
                OPEN.OPEN_EXISTING,
                FILE.FILE_FLAG_OPEN_REPARSE_POINT | FILE.FILE_FLAG_BACKUP_SEMANTICS,
                default);
        }

        if (fileHandle == Windows.INVALID_HANDLE_VALUE)
        {
            throw Marshal.GetExceptionForHR(Marshal.GetHRForLastWin32Error())!;
        }

        try
        {
            const int reparseBufferSize = MAXIMUM.MAXIMUM_REPARSE_DATA_BUFFER_SIZE;
            byte* reparseBuffer = stackalloc byte[reparseBufferSize];

            uint written = 0;
            if (!Windows.DeviceIoControl(
                    fileHandle,
                    FSCTL.FSCTL_GET_REPARSE_POINT,
                    null,
                    0,
                    reparseBuffer,
                    reparseBufferSize,
                    &written,
                    null))
            {
                throw Marshal.GetExceptionForHR(Marshal.GetHRForLastWin32Error())!;
            }

            var reparsePtr = (ReparseDataHeader*)reparseBuffer;
            ReadOnlySpan<char> target;

            switch (reparsePtr->ReparseTag)
            {
                case IO.IO_REPARSE_TAG_SYMLINK:
                    var symlinkData = (SymLinkData*)&reparsePtr->DataBufferStart;

                    target = MemoryMarshal.CreateReadOnlySpan(
                        ref Unsafe.Add(ref symlinkData->PathBufferStart, symlinkData->SubstituteNameOffset / sizeof(char)),
                        symlinkData->SubstituteNameLength / sizeof(char));
                    break;
                case IO.IO_REPARSE_TAG_MOUNT_POINT:
                    var mountPointData = (MountPointData*)&reparsePtr->DataBufferStart;

                    target = MemoryMarshal.CreateReadOnlySpan(
                        ref Unsafe.Add(ref mountPointData->PathBufferStart, mountPointData->SubstituteNameOffset / sizeof(char)),
                        mountPointData->SubstituteNameLength / sizeof(char));
                    break;
                default:
                    throw new IOException("Reparse data is not a link!");
            }

            if (target.StartsWith(@"\??\Volume{")) // if path is volume
            {
                throw new IOException("Reparse data is not a link!");
            }

            target = GitPath.TrimNamespace(target);

            return target.ToString();
        }
        finally
        {
            Windows.CloseHandle(fileHandle);
        }
    }

    [SupportedOSPlatform("windows")]
    private static unsafe string? GetPathForHandle(HANDLE handle)
    {
        const int bufferSize = Constants.MaxPathLength + 6;
        char* destination = stackalloc char[bufferSize];

        uint length = Windows.GetFinalPathNameByHandleW(handle, destination, bufferSize, 0);

        if (length == 0)
        {
            return null;
        }

        if (length <= bufferSize)
        {
            return GitPath.TrimNamespace(new ReadOnlySpan<char>(destination, (int)length)).ToString();
        }
        else
        {
            char[] array = ArrayPool<char>.Shared.Rent(checked((int)length + 1));

            try
            {
                fixed (char* pPath = array)
                {
                    length = Windows.GetFinalPathNameByHandleW(handle, pPath, (uint)array.Length, 0);
                }

                Debug.Assert(length > 0 && length <= (uint)array.Length);

                return GitPath.TrimNamespace(array.AsSpan(0, (int)length)).ToString();
            }
            finally
            {
                ArrayPool<char>.Shared.Return(array);
            }
        }
    }

    internal static bool p_lstat(string filePath, out Stat fileStatus, bool throwOnError = false)
    {
        if (OperatingSystem.IsWindows())
        {
            return DoOperation<Win32FileSystem>(filePath, out fileStatus, throwOnError);
        }

        return DoOperation<UnixFileSystem>(filePath, out fileStatus, throwOnError);

        static bool DoOperation<TFileSystem>(string filePath, out Stat fileStatus, bool throwOnError)
            where TFileSystem : struct, IFileSystem
        {
            var result = TFileSystem.QueryLinkStat(filePath, out fileStatus, false);

            if (throwOnError && result != FileSystemResult.Success)
            {
                throw TFileSystem.GetExceptionForLastError()!;
            }

            return result == FileSystemResult.Success;
        }
    }

    internal static bool p_stat(string filePath, out Stat fileStatus, bool throwOnError = false)
    {
        if (OperatingSystem.IsWindows())
        {
            return DoOperation<Win32FileSystem>(filePath, out fileStatus, throwOnError);
        }
        else
        {
            return DoOperation<UnixFileSystem>(filePath, out fileStatus, throwOnError);
        }

        static bool DoOperation<TFileSystem>(string filePath, out Stat fileStatus, bool throwOnError)
            where TFileSystem : struct, IFileSystem
        {
            var result = TFileSystem.QueryStat(filePath, out fileStatus);

            if (throwOnError && result != FileSystemResult.Success)
            {
                throw TFileSystem.GetExceptionForLastError()!;
            }

            return result == FileSystemResult.Success;
        }
    }

    internal static bool p_fstat(SafeFileHandle safeHandle, out Stat fileStatus, bool throwOnError = false)
    {
        Debug.Assert(!safeHandle.IsInvalid);

        if (OperatingSystem.IsWindows())
        {
            return DoOperation<Win32FileSystem>(safeHandle, out fileStatus, throwOnError);
        }
        else
        {
            return DoOperation<UnixFileSystem>(safeHandle, out fileStatus, throwOnError);
        }

        static bool DoOperation<TFileSystem>(SafeFileHandle safeHandle, out Stat fileStatus, bool throwOnError)
            where TFileSystem : struct, IFileSystem
        {
            var result = TFileSystem.QueryHandleStat(safeHandle, out fileStatus);

            if (throwOnError && result != FileSystemResult.Success)
            {
                throw TFileSystem.GetExceptionForLastError()!;
            }

            return result == FileSystemResult.Success;
        }
    }

    // Yes I'm aware that .NET has File.Delete(), but that doesn't allow me to avoid an exception if it doesn't exist.
    internal static bool p_unlink(string path, bool throwOnError = false)
    {
        if (OperatingSystem.IsWindows())
        {
            return DoOperation<Win32FileSystem>(path, throwOnError);
        }
        else
        {
            return DoOperation<UnixFileSystem>(path, throwOnError);
        }

        static bool DoOperation<TFileSystem>(string path, bool throwOnError)
            where TFileSystem : struct, IFileSystem
        {
            var retVal = TFileSystem.DeleteEntry(path);

            if (throwOnError && retVal is not FileSystemResult.Success and not FileSystemResult.NotFound)
            {
                throw TFileSystem.GetExceptionForLastError()!;
            }

            return retVal == FileSystemResult.Success;
        }
    }

    internal static FileSystemResult p_mkdir(string path, UnixFileMode mode)
    {
        path = Path.GetFullPath(path);

        return OperatingSystem.IsWindows()
            ? Win32FileSystem.CreateDirectory(path, mode)
            : UnixFileSystem.CreateDirectory(path, mode);
    }

    public static bool p_readlink(string path, Span<byte> utf8Buffer, out int written, bool throwIfError = false)
    {
        if (OperatingSystem.IsWindows())
        {
            return DoOperation<Win32FileSystem>(path, utf8Buffer, out written, throwIfError);
        }
        else
        {
            return DoOperation<UnixFileSystem>(path, utf8Buffer, out written, throwIfError);
        }

        static bool DoOperation<TFileSystem>(string path, Span<byte> utf8Buffer, out int written, bool throwIfError)
            where TFileSystem : struct, IFileSystem
        {
            if (TFileSystem.ReadLink(path, utf8Buffer, out written) == FileSystemResult.Success)
            {
                return true;
            }

            if (throwIfError)
            {
                throw TFileSystem.GetExceptionForLastError()!;
            }

            return false;
        }
    }

    [UnsupportedOSPlatform("windows")]
    private static unsafe partial class Unix
    {
        [LibraryImport("libc", EntryPoint = "readlink", SetLastError = true)]
        internal static partial int ReadLink(
            [MarshalUsing(typeof(Utf8StringMarshaller))] string path,
            byte* buffer,
            nuint bufferSize);

        [CustomMarshaller(typeof(ReadOnlySpan<char>), MarshalMode.ManagedToUnmanagedIn, typeof(ManagedToUnmanagedIn))]
        private static class UnixPathMarshaller
        {
            public ref struct ManagedToUnmanagedIn
            {
                public static int BufferSize => 0x100;

                private byte* _unmanagedValue;
                private bool _allocated;

                /// <summary>
                /// Initializes the marshaller with a managed string and requested buffer.
                /// </summary>
                /// <param name="managed">The managed string with which to initialize the marshaller.</param>
                /// <param name="buffer">The request buffer whose size is at least <see cref="BufferSize"/>.</param>
                public void FromManaged(ReadOnlySpan<char> managed, Span<byte> buffer)
                {
                    this._allocated = false;

                    if (managed.IsEmpty)
                    {
                        this._unmanagedValue = null;
                        return;
                    }

                    const int MaxUtf8BytesPerChar = 3;

                    // >= for null terminator
                    // Use the cast to long to avoid the checked operation
                    if ((long)MaxUtf8BytesPerChar * managed.Length >= buffer.Length)
                    {
                        // Calculate accurate byte count when the provided stack-allocated buffer is not sufficient
                        int exactByteCount = checked(Encoding.UTF8.GetByteCount(managed) + 1); // + 1 for null terminator
                        if (exactByteCount > buffer.Length)
                        {
                            buffer = new Span<byte>((byte*)NativeMemory.Alloc((nuint)exactByteCount), exactByteCount);
                            this._allocated = true;
                        }
                    }

                    // Unsafe.AsPointer is safe since buffer must be pinned
                    this._unmanagedValue = (byte*)Unsafe.AsPointer(ref MemoryMarshal.GetReference(buffer));

                    int byteCount = Encoding.UTF8.GetBytes(managed, buffer);
                    buffer[byteCount] = 0; // null-terminate
                }

                /// <summary>
                /// Converts the current managed string to an unmanaged string.
                /// </summary>
                /// <returns>An unmanaged string.</returns>
                public byte* ToUnmanaged()
                {
                    return this._unmanagedValue;
                }

                /// <summary>
                /// Frees any allocated unmanaged memory.
                /// </summary>
                public void Free()
                {
                    if (this._allocated)
                    {
                        NativeMemory.Free(this._unmanagedValue);
                    }
                }
            }

            public static byte* ConvertToUnmanaged(ReadOnlySpan<char> managed)
            {
                if (managed.IsEmpty)
                {
                    return null;
                }

                int exactByteCount = checked(Encoding.UTF8.GetByteCount(managed) + 1); // + 1 for null terminator
                byte* mem = (byte*)Marshal.AllocCoTaskMem(exactByteCount);
                Span<byte> buffer = new(mem, exactByteCount);

                int byteCount = Encoding.UTF8.GetBytes(managed, buffer);
                buffer[byteCount] = 0; // null-terminate
                return mem;
            }

            public static void Free(byte* unmanaged)
            {
                Marshal.FreeCoTaskMem((nint)unmanaged);
            }
        }
    }

    internal enum FileSystemResult
    {
        GenericError = -1,
        Success = 0,
        NotFound,
        ParentNotFound,
        AlreadyExists,
        AccessDenied,
        NotDirectory,
        NameTooLong,
        BufferTooSmall,
        NotEmpty,
        Busy
    }

    private interface IFileSystem
    {
        static abstract FileSystemResult CreateDirectory(string path, UnixFileMode mode);

        static abstract FileSystemResult DeleteEntry(string path);

        static abstract FileSystemResult QueryStat(string path, out Stat stat);

        static abstract FileSystemResult QueryLinkStat(string path, out Stat stat, bool posixlyCorrect = false);

        static abstract FileSystemResult QueryHandleStat(SafeFileHandle handle, out Stat stat);

        static abstract FileSystemResult ReadLink(string path, Span<byte> buffer, out int written);

        static abstract Exception? GetExceptionForLastError();
    }


    private unsafe struct Win32FileSystem : IFileSystem
    {
        public static FileSystemResult CreateDirectory(string path, UnixFileMode mode)
        {
            GitMetrics.MakeDirectoryCalls.Add(1);

            fixed (char* pPath = path)
            {
                if (Windows.CreateDirectoryW(pPath, null))
                {
                    return FileSystemResult.Success;
                }
            }

            return Windows.GetLastError() switch
            {
                ERROR.ERROR_ALREADY_EXISTS => FileSystemResult.AlreadyExists,
                ERROR.ERROR_ACCESS_DENIED => FileSystemResult.AccessDenied,
                ERROR.ERROR_FILENAME_EXCED_RANGE => FileSystemResult.NameTooLong,
                _ => FileSystemResult.GenericError
            };
        }

        public static FileSystemResult DeleteEntry(string path)
        {
            for (int retry = Win32Retries; retry > 0; --retry)
            {
                fixed (char* pPath = path)
                {
                    if (Windows.DeleteFileW(pPath))
                    {
                        return FileSystemResult.Success;
                    }

                    var error = (uint)Marshal.GetLastWin32Error();

                    switch (error)
                    {
                        case ERROR.ERROR_ACCESS_DENIED:
                        {
                            const FileAttributes targetAttributes = FileAttributes.Directory | FileAttributes.ReparsePoint;
                            uint attributes = Windows.GetFileAttributesW(pPath);

                            if (attributes != Windows.INVALID_FILE_ATTRIBUTES)
                            {
                                if (((FileAttributes)attributes & targetAttributes) == targetAttributes)
                                {
                                    if (Windows.RemoveDirectoryW(pPath))
                                    {
                                        return FileSystemResult.Success;
                                    }

                                    Marshal.SetLastSystemError(unchecked((int)error));
                                }

                                if ((attributes & (uint)FileAttributes.ReadOnly) != 0)
                                {
                                    if (!Windows.SetFileAttributesW(pPath, attributes & ~(uint)FileAttributes.ReadOnly))
                                    {
                                        return FileSystemResult.GenericError;
                                    }

                                    continue;
                                }
                            }

                            break;
                        }
                        case ERROR.ERROR_SHARING_VIOLATION:
                            break;
                        case ERROR.ERROR_FILE_NOT_FOUND:
                            return FileSystemResult.NotFound;
                        case ERROR.ERROR_FILENAME_EXCED_RANGE:
                            return FileSystemResult.NameTooLong;
                        default:
                            return FileSystemResult.GenericError;
                    }
                }

                Thread.Sleep(5);
            }

            return FileSystemResult.AccessDenied;
        }

        public static FileSystemResult QueryStat(string path, out Stat stat)
        {
            GitMetrics.StatCalls.Add(1);

            var result = Win32_LStat(path, out stat, out string? linkTarget, false);

            if (result != FileSystemResult.Success || !stat.st_mode.IsSymbolicLink)
            {
                return result;
            }

            Debug.Assert(!string.IsNullOrEmpty(linkTarget));

            HANDLE handle;
            fixed (char* pPath = linkTarget)
            {
                handle = Windows.CreateFileW(
                    pPath,
                    Windows.GENERIC_READ,
                    FILE.FILE_SHARE_READ | FILE.FILE_SHARE_DELETE,
                    null,
                    OPEN.OPEN_EXISTING,
                    FILE.FILE_FLAG_BACKUP_SEMANTICS, // Allows opening directories too
                    default);
            }

            if (handle == Windows.INVALID_HANDLE_VALUE)
            {
                return FileSystemResult.GenericError;
            }

            string? realPath;
            try
            {
                realPath = GetPathForHandle(handle);

                if (realPath == null)
                {
                    return FileSystemResult.GenericError;
                }
            }
            finally
            {
                int error = Marshal.GetLastSystemError(); // Don't allow CloseHandle to overwrite a previous error

                bool success = Windows.CloseHandle(handle);
                Debug.Assert(success);

                Marshal.SetLastSystemError(error);
            }

            return Win32_LStat(realPath, out stat, out _, false);
        }

        public static FileSystemResult QueryLinkStat(string path, out Stat stat, bool posixlyCorrect)
        {
            GitMetrics.StatCalls.Add(1);

            return Win32_LStat(path, out stat, out _, posixlyCorrect);
        }

        public static FileSystemResult QueryHandleStat(SafeFileHandle handle, out Stat stat)
        {
            stat = default;

            var nativeHandle = new HANDLE((void*)handle.DangerousGetHandle());
            BY_HANDLE_FILE_INFORMATION info = default;

            if (Windows.GetFileInformationByHandle(nativeHandle, &info))
            {
                FromByHandleInformationToStat(in info, out stat, GetPathForHandle(nativeHandle) ?? "");
                return FileSystemResult.Success;
            }

            return FileSystemResult.GenericError;
        }

        public static FileSystemResult ReadLink(string path, Span<byte> buffer, out int written)
        {
            HANDLE fileHandle;
            fixed (char* pPath = path)
            {
                fileHandle = Windows.CreateFileW(
                    pPath,
                    Windows.GENERIC_READ,
                    FILE.FILE_SHARE_READ | FILE.FILE_SHARE_DELETE,
                    null,
                    OPEN.OPEN_EXISTING,
                    FILE.FILE_FLAG_OPEN_REPARSE_POINT | FILE.FILE_FLAG_BACKUP_SEMANTICS,
                    default);
            }

            if (fileHandle == Windows.INVALID_HANDLE_VALUE)
            {
                written = 0;
                return Windows.GetLastError() switch
                {
                    ERROR.ERROR_FILE_NOT_FOUND => FileSystemResult.NotFound,
                    ERROR.ERROR_ACCESS_DENIED => FileSystemResult.AccessDenied,
                    ERROR.ERROR_FILENAME_EXCED_RANGE => FileSystemResult.NameTooLong,
                    _ => FileSystemResult.GenericError
                };
            }

            try
            {
                const int reparseBufferSize = MAXIMUM.MAXIMUM_REPARSE_DATA_BUFFER_SIZE;
                byte* reparseBuffer = stackalloc byte[reparseBufferSize];

                uint bufferWritten = 0;
                if (!Windows.DeviceIoControl(
                        fileHandle,
                        FSCTL.FSCTL_GET_REPARSE_POINT,
                        null,
                        0,
                        reparseBuffer,
                        reparseBufferSize,
                        &bufferWritten,
                        null))
                {
                    written = 0;
                    return FileSystemResult.GenericError;
                }

                var reparsePtr = (ReparseDataHeader*)reparseBuffer;
                ReadOnlySpan<char> target;

                switch (reparsePtr->ReparseTag)
                {
                    case IO.IO_REPARSE_TAG_SYMLINK:
                        var symlinkData = (SymLinkData*)&reparsePtr->DataBufferStart;

                        target = MemoryMarshal.CreateReadOnlySpan(
                            ref Unsafe.Add(
                                ref symlinkData->PathBufferStart,
                                symlinkData->SubstituteNameOffset / sizeof(char)),
                            symlinkData->SubstituteNameLength / sizeof(char));
                        break;
                    case IO.IO_REPARSE_TAG_MOUNT_POINT:
                        var mountPointData = (MountPointData*)&reparsePtr->DataBufferStart;

                        target = MemoryMarshal.CreateReadOnlySpan(
                            ref Unsafe.Add(
                                ref mountPointData->PathBufferStart,
                                mountPointData->SubstituteNameOffset / sizeof(char)),
                            mountPointData->SubstituteNameLength / sizeof(char));
                        break;
                    default:
                        throw new IOException("Reparse data is not a link!");
                }

                if (target.StartsWith(@"\??\Volume{")) // if path is volume
                {
                    throw new IOException("Reparse data is not a link!");
                }

                target = GitPath.TrimNamespace(target);

                if (Encoding.UTF8.TryGetBytes(target, buffer, out written))
                {
                    return FileSystemResult.Success;
                }

                return FileSystemResult.BufferTooSmall;
            }
            finally
            {
                Windows.CloseHandle(fileHandle);
            }
        }

        public static Exception? GetExceptionForLastError()
        {
            return Marshal.GetExceptionForHR(Marshal.GetHRForLastWin32Error());
        }

        private static FileSystemResult Win32_LStat(
            string filePath,
            out Stat fileStatus,
            out string? linkTarget,
            bool posixNotDirectory)
        {
            fileStatus = default;
            linkTarget = null;

            WIN32_FILE_ATTRIBUTE_DATA nativeinfo = default;
            BOOL success;
            fixed (char* pPath = filePath)
            {
                success = Windows.GetFileAttributesExW(
                    pPath,
                    GET_FILEEX_INFO_LEVELS.GetFileExInfoStandard,
                    &nativeinfo);
            }

            if (success)
            {
                FromFileAttributesToStat(in nativeinfo, out fileStatus, filePath, out linkTarget);
                return FileSystemResult.Success;
            }

            var result = Windows.GetLastError() switch
            {
                ERROR.ERROR_ACCESS_DENIED => FileSystemResult.AccessDenied,
                ERROR.ERROR_FILENAME_EXCED_RANGE => FileSystemResult.NameTooLong,

                //ERROR.ERROR_DIRECTORY => FileSystemResult.NotDirectory,
                _ => FileSystemResult.NotFound
            };

            if (result == FileSystemResult.NotFound && posixNotDirectory)
            {
                string? tempPath = filePath;

                while (true)
                {
                    tempPath = Path.GetDirectoryName(tempPath);

                    if (tempPath == null)
                    {
                        break;
                    }

                    uint attributes;
                    fixed (char* pPath = tempPath)
                    {
                        attributes = Windows.GetFileAttributesW(pPath);
                    }

                    if (attributes != Windows.INVALID_FILE_ATTRIBUTES)
                    {
                        if (((FileAttributes)attributes & FileAttributes.Directory) == 0)
                        {
                            result = FileSystemResult.NotDirectory;
                        }

                        break;
                    }
                }
            }

            return result;
        }

        private static void FromByHandleInformationToStat(
            in BY_HANDLE_FILE_INFORMATION fileInfo,
            out Stat fileStatus,
            string filePath)
        {
            fileStatus = default;

            var attributes = (FileAttributes)fileInfo.dwFileAttributes;

            fileStatus.st_nlink = 1;
            fileStatus.st_size = ((long)fileInfo.nFileSizeHigh << 32) | fileInfo.nFileSizeLow;

            var mode = FilePermissions.S_IRUSR;
            mode |= (attributes & FileAttributes.Directory) != 0 ? FilePermissions.S_IFDIR : FilePermissions.S_IFREG;

            if ((attributes & FileAttributes.ReadOnly) == 0)
            {
                mode |= FilePermissions.S_IWUSR;
            }

            fileStatus.st_mode = mode;

            (fileStatus.st_ctime, fileStatus.st_ctime_nsec) = ToUnixTime(in fileInfo.ftCreationTime);
            (fileStatus.st_mtime, fileStatus.st_mtime_nsec) = ToUnixTime(in fileInfo.ftLastWriteTime);
            (fileStatus.st_atime, fileStatus.st_atime_nsec) = ToUnixTime(in fileInfo.ftLastAccessTime);

            var root = Path.GetPathRoot(filePath.AsSpan());

            if (root.IsEmpty)
            {
                root = Path.GetPathRoot(Environment.CurrentDirectory.AsSpan());
            }

            fileStatus.st_rdev = fileStatus.st_dev = root.Length > 0 && char.IsAsciiLetter(root[0])
                ? (ulong)(root[0] | 0x20) - 'a'
                : 0;
        }

        private static void FromFileAttributesToStat(
            in WIN32_FILE_ATTRIBUTE_DATA fileInfo,
            out Stat fileStatus,
            string? filePath,
            out string? linkTarget)
        {
            fileStatus = default;
            linkTarget = null;

            var attributes = (FileAttributes)fileInfo.dwFileAttributes;

            fileStatus.st_nlink = 1;
            fileStatus.st_size = ((long)fileInfo.nFileSizeHigh << 32) | fileInfo.nFileSizeLow;

            var mode = FilePermissions.S_IRUSR;

            if ((attributes & FileAttributes.ReparsePoint) != 0
                && filePath != null
                && TryWin32ReadLink(filePath, out linkTarget))
            {
                mode |= StatMode.SymbolicLink;
            }
            else
            {
                mode |= (attributes & FileAttributes.Directory) != 0
                    ? FilePermissions.S_IFDIR
                    : FilePermissions.S_IFREG;
            }

            if ((attributes & FileAttributes.ReadOnly) == 0)
            {
                mode |= FilePermissions.S_IWUSR;
            }

            fileStatus.st_mode = mode;

            (fileStatus.st_ctime, fileStatus.st_ctime_nsec) = ToUnixTime(in fileInfo.ftCreationTime);
            (fileStatus.st_mtime, fileStatus.st_mtime_nsec) = ToUnixTime(in fileInfo.ftLastWriteTime);
            (fileStatus.st_atime, fileStatus.st_atime_nsec) = ToUnixTime(in fileInfo.ftLastAccessTime);

            var root = Path.GetPathRoot(filePath.AsSpan());

            if (root.IsEmpty)
            {
                root = Path.GetPathRoot(Environment.CurrentDirectory.AsSpan());
            }

            fileStatus.st_rdev = fileStatus.st_dev = root.Length > 0 && char.IsAsciiLetter(root[0])
                ? (ulong)(root[0] | 0x20) - 'a'
                : 0;
        }

        // Aggressive Inlining option likely not necessary,
        // but I figure it's best to be explicit with what I want to happen.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static (long unixSeconds, long unixNSeconds) ToUnixTime(in FILETIME time)
        {
            const long WindowsToUnixEpochTicks = 116_444_736_000_000_000L;

            long fileTime = BitConverter.IsLittleEndian
                ? Unsafe.ReadUnaligned<long>(ref Unsafe.As<FILETIME, byte>(ref Unsafe.AsRef(in time)))
                : ((long)time.dwHighDateTime << 32) | time.dwLowDateTime;

            (long unixTime, long nanoseconds) = Math.DivRem(fileTime - WindowsToUnixEpochTicks, 10_000_000L);
            return (unixTime, nanoseconds * 100);
        }
    }

    private struct UnixFileSystem : IFileSystem
    {
        public static FileSystemResult CreateDirectory(string path, UnixFileMode mode)
        {
            GitMetrics.MakeDirectoryCalls.Add(1);

            if (UnixSyscall.mkdir(path, (FilePermissions)mode) == 0)
            {
                return FileSystemResult.Success;
            }

            var error = UnixSyscall.GetLastError();
            return error switch
            {
                Errno.EEXIST => FileSystemResult.AlreadyExists,
                Errno.ENOENT => FileSystemResult.ParentNotFound,
                Errno.EACCES => FileSystemResult.AccessDenied,
                Errno.ENOTDIR => FileSystemResult.NotDirectory,
                Errno.ENAMETOOLONG => FileSystemResult.NameTooLong,
                _ => FileSystemResult.GenericError
            };
        }

        public static FileSystemResult DeleteEntry(string path)
        {
            if (UnixSyscall.unlink(path) == 0)
            {
                return FileSystemResult.Success;
            }

            var error = UnixSyscall.GetLastError();
            return error switch
            {
                Errno.ENOENT => FileSystemResult.NotFound,
                Errno.EACCES => FileSystemResult.AccessDenied,
                Errno.ENOTDIR => FileSystemResult.NotDirectory,
                Errno.ENAMETOOLONG => FileSystemResult.NameTooLong,
                _ => FileSystemResult.GenericError
            };
        }

        public static FileSystemResult QueryStat(string path, out Stat stat)
        {
            GitMetrics.StatCalls.Add(1);

            if (UnixSyscall.stat(path, out stat) == 0)
            {
                return FileSystemResult.Success;
            }

            var error = UnixSyscall.GetLastError();
            return error switch
            {
                Errno.ENOENT => FileSystemResult.NotFound,
                Errno.EACCES => FileSystemResult.AccessDenied,
                Errno.ENOTDIR => FileSystemResult.NotDirectory,
                Errno.ENAMETOOLONG => FileSystemResult.NameTooLong,
                _ => FileSystemResult.GenericError
            };
        }

        public static FileSystemResult QueryLinkStat(string path, out Stat stat, bool posixly)
        {
            GitMetrics.StatCalls.Add(1);

            if (UnixSyscall.lstat(path, out stat) == 0)
            {
                return FileSystemResult.Success;
            }

            var error = UnixSyscall.GetLastError();
            return error switch
            {
                Errno.ENOENT => FileSystemResult.NotFound,
                Errno.EACCES => FileSystemResult.AccessDenied,
                Errno.ENOTDIR => FileSystemResult.NotDirectory,
                Errno.ENAMETOOLONG => FileSystemResult.NameTooLong,
                _ => FileSystemResult.GenericError
            };
        }

        public static FileSystemResult QueryHandleStat(SafeFileHandle handle, out Stat stat)
        {
            if (UnixSyscall.fstat(checked((int)handle.DangerousGetHandle()), out stat) == 0)
            {
                return FileSystemResult.Success;
            }

            return FileSystemResult.GenericError;
        }

        public static unsafe FileSystemResult ReadLink(string path, Span<byte> buffer, out int written)
        {
            int result;
            fixed (byte* pBuffer = buffer)
            {
                result = Unix.ReadLink(path, pBuffer, (nuint)buffer.Length);

                if (result >= 0)
                {
                    written = result;
                    return FileSystemResult.Success;
                }
            }

            written = 0;

            var errno = UnixSyscall.GetLastError();

            return errno switch
            {
                Errno.EACCES => FileSystemResult.AccessDenied,
                Errno.ENOENT => FileSystemResult.NotFound,
                Errno.ENAMETOOLONG => FileSystemResult.NameTooLong,
                _ => FileSystemResult.GenericError
            };
        }

        public static Exception? GetExceptionForLastError()
        {
            return GetException();

            [UnsafeAccessor(UnsafeAccessorKind.StaticMethod, Name = "CreateExceptionForLastError")]
            static extern Exception GetException([UnsafeAccessorType("Mono.Unix.UnixMarshal, Mono.Posix.NETStandard")] object? inst = null);
        }
    }
}