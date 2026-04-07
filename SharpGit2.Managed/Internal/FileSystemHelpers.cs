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

namespace SharpGit2.Managed.Internal;

#pragma warning disable CA1416

/// <summary>
/// These are OS helpers that will be optimized in the future.
/// </summary>
internal static partial class FileSystemHelpers
{
    public const UnixFileMode AllPerms = Constants.FileModeAllPermissions;

    public static void CreateDirectory(string path, UnixFileMode mode)
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(path); // Ignore file mode on windows, instead of throwing an exception
        }
        else
        {
            Directory.CreateDirectory(path, mode);
        }
    }

    public static unsafe bool PathExists(ReadOnlySpan<char> path)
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

    private const bool falseOnError = false;

    public static unsafe bool PathExists(ReadOnlySpan<char> path, out FileAttributes attributes, out UnixFileMode mode)
    {
        if (OperatingSystem.IsWindows())
        {
            fixed (char* pPath = path)
            {
                uint result = Windows.GetFileAttributesW(pPath);

                if (result != Windows.INVALID_FILE_ATTRIBUTES)
                {
                    attributes = (FileAttributes)result;
                    mode = ((FileAttributes)result & FileAttributes.ReadOnly) != 0
                        ? (UnixFileMode)0x16D /*All perms RX*/
                        : (UnixFileMode)0x1ff /*All perms RWX*/;
                    return true;
                }
            }

            if (falseOnError || Marshal.GetLastWin32Error() is ERROR.ERROR_FILE_NOT_FOUND or ERROR.ERROR_PATH_NOT_FOUND)
            {
                mode = default;
                attributes = default;
                return false;
            }

            throw Marshal.GetExceptionForHR(Marshal.GetHRForLastWin32Error())!;
        }
        else
        {
            Stat x = default;

            int result = Unix.GetFileStatus_Link(path, &x);

            if (result == 0)
            {
                FileAttributes tempAttr = default;
                var unixAttrs = x.st_mode & FilePermissions.S_IFMT;

                if (unixAttrs == FilePermissions.S_IFLNK)
                {
                    tempAttr |= FileAttributes.ReparsePoint;

                    Stat y = default;
                    int err = Unix.GetFileStatus(path, &y);

                    UnixMarshal.ThrowExceptionForLastErrorIf(err);

                    unixAttrs = y.st_mode & FilePermissions.S_IFMT;
                    mode = (UnixFileMode)(y.st_mode & FilePermissions.ACCESSPERMS);
                }
                else
                {
                    mode = (UnixFileMode)(x.st_mode & FilePermissions.ACCESSPERMS);
                }

                if (unixAttrs == FilePermissions.S_IFDIR)
                {
                    tempAttr |= FileAttributes.Directory;
                }
                else
                {

                }

                attributes = tempAttr;
                return true;
            }
            else
            {
                if (!falseOnError && Syscall.GetLastError() is not Errno.ENOENT and not Errno.ENOTDIR)
                {
                    UnixMarshal.ThrowExceptionForLastError();
                }

                attributes = default;
                mode = default;
                return false;
            }
        }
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
            streamOptions.UnixCreateMode = mode;

        for (int tries = 32; tries > 0; --tries)
        {
            var rand = unchecked((ulong)Random.Shared.NextInt64());

            var pathtmp = $"{filename}_git2_{rand:X}";
            path = pathtmp;

            try
            {
                return new FileStream(pathtmp, streamOptions);
            }
            catch (IOException e)
            {
                if (e is DirectoryNotFoundException)
                    throw;
            }
        }

        throw new Git2OSException("Failed to create temporary file!");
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
            foreach (var (childPath, flag) in new FileSystemEnumerable<(string, bool)>(path, (ref entry) =>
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
    
    public static void MakeTemporary(ref string filename, UnixFileMode mode)
    {
        var options = _makeTemporary_Options ??= new FileStreamOptions()
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.ReadWrite,
            Share = FileShare.None
        };

        if (!OperatingSystem.IsWindows())
            options.UnixCreateMode = mode;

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
                stream.Dispose();

                filename = tpath;
                return;
            }
            catch (IOException e) when (e.FileAlreadyExists)
            {
            }
        }
        
        throw new Git2Exception($"Failed to create temporary file! Filename: '{builder}'");
    }
    
    
    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct SymLinkData
    {
        public ushort SubstituteNameOffset;
        public ushort SubstituteNameLength;
        public ushort PrintNameOffset;
        public ushort PrintNameLength;
        public uint Flags;
        public char PathBufferStart;
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct MountPointData
    {
        public ushort SubstituteNameOffset;
        public ushort SubstituteNameLength;
        public ushort PrintNameOffset;
        public ushort PrintNameLength;
        public char PathBufferStart;
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct ReparseDataHeader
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
            fileHandle = Windows.CreateFileW(pPath,
                Windows.GENERIC_READ,
                FILE.FILE_SHARE_READ | FILE.FILE_SHARE_DELETE,
                null,
                OPEN.OPEN_EXISTING,
                FILE.FILE_FLAG_OPEN_REPARSE_POINT | FILE.FILE_FLAG_BACKUP_SEMANTICS,
                default);

        if (fileHandle == Windows.INVALID_HANDLE_VALUE)
        {
            goto Fail;
        }

        try
        {
            const int reparseBufferSize = MAXIMUM.MAXIMUM_REPARSE_DATA_BUFFER_SIZE;
            byte* reparseBuffer = stackalloc byte[reparseBufferSize];

            uint written = 0;
            if (!Windows.DeviceIoControl(fileHandle, FSCTL.FSCTL_GET_REPARSE_POINT, null, 0, reparseBuffer, reparseBufferSize, &written, null))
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
            fileHandle = Windows.CreateFileW(pPath,
                Windows.GENERIC_READ,
                FILE.FILE_SHARE_READ | FILE.FILE_SHARE_DELETE,
                null,
                OPEN.OPEN_EXISTING,
                FILE.FILE_FLAG_OPEN_REPARSE_POINT | FILE.FILE_FLAG_BACKUP_SEMANTICS,
                default);

        if (fileHandle == Windows.INVALID_HANDLE_VALUE)
        {
            throw Marshal.GetExceptionForHR(Marshal.GetHRForLastWin32Error())!;
        }

        try
        {
            const int reparseBufferSize = MAXIMUM.MAXIMUM_REPARSE_DATA_BUFFER_SIZE;
            byte* reparseBuffer = stackalloc byte[reparseBufferSize];

            uint written = 0;
            if (!Windows.DeviceIoControl(fileHandle, FSCTL.FSCTL_GET_REPARSE_POINT, null, 0, reparseBuffer, reparseBufferSize, &written, null))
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

            if (target.StartsWith("\\??\\Volume{")) // if path is volume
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

    // Aggressive Inlining option likely not necessary,
    // but I figure it's best to be explicit with what I want to happen.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static (long unixSeconds, long unixNSeconds) ToUnixTime(in FILETIME time)
    {
        const long WindowsToUnixEpochTicks = 116_444_736_000_000_000L;

        long fileTime = BitConverter.IsLittleEndian
            ? Unsafe.ReadUnaligned<long>(ref Unsafe.As<FILETIME, byte>(ref Unsafe.AsRef(in time)))
            : ((long)time.dwHighDateTime << 32) | time.dwLowDateTime;
            
        (long unixTime, long nsec) = Math.DivRem(fileTime - WindowsToUnixEpochTicks, 10_000_000L);
        return (unixTime, nsec * 100);
    }

    [SupportedOSPlatform("windows")]
    private static unsafe string? GetPathForHandle(HANDLE handle, bool throwOnError)
    {
        const int bufferSize = Constants.MaxPathLength + 6;
        char* destination = stackalloc char[bufferSize];

        uint length = Windows.GetFinalPathNameByHandleW(handle, destination, bufferSize, 0);

        if (length == 0)
        {
            if (throwOnError)
                throw Marshal.GetExceptionForHR(Marshal.GetHRForLastWin32Error())!;

            return null;
        }

        if (length <= bufferSize)
        {
            return new ReadOnlySpan<char>(destination, (int)length).ToString();
        }
        else
        {
            char[] array = ArrayPool<char>.Shared.Rent(checked((int)length + 1));

            try
            {
                fixed (char* pPath = array)
                    length = Windows.GetFinalPathNameByHandleW(handle, pPath,
                        (uint)array.Length, 0);

                Debug.Assert(length <= (uint)array.Length);

                return array.AsSpan(0, (int)length).ToString();
            }
            finally
            {
                ArrayPool<char>.Shared.Return(array);
            }
        }
    }
    
    private static void InitStat(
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
            mode |= FilePermissions.S_IWUSR;

        fileStatus.st_mode = mode;
        
        (fileStatus.st_ctime, fileStatus.st_ctime_nsec) = ToUnixTime(in fileInfo.ftCreationTime);
        (fileStatus.st_mtime, fileStatus.st_mtime_nsec) = ToUnixTime(in fileInfo.ftLastWriteTime);
        (fileStatus.st_atime, fileStatus.st_atime_nsec) = ToUnixTime(in fileInfo.ftLastAccessTime);
        
        ReadOnlySpan<char> root = Path.GetPathRoot(filePath.AsSpan());

        if (root.IsEmpty)
        {
            root = Path.GetPathRoot(Environment.CurrentDirectory.AsSpan());
        }

        fileStatus.st_rdev = fileStatus.st_dev = root.Length > 0 && char.IsAsciiLetter(root[0])
            ? (ulong)(root[0] | 0x20) - 'a'
            : 0;
    }

    private static void FromFileAttributesToStat(in WIN32_FILE_ATTRIBUTE_DATA fileInfo, out Stat fileStatus, string? filePath, out string? linkTarget)
    {
        fileStatus = default;
        linkTarget = null;
        
        var attributes = (FileAttributes)fileInfo.dwFileAttributes;

        fileStatus.st_nlink = 1;
        fileStatus.st_size = ((long)fileInfo.nFileSizeHigh << 32) | fileInfo.nFileSizeLow;

        var mode = FilePermissions.S_IRUSR;

        if ((attributes & FileAttributes.ReparsePoint) != 0 && filePath != null && TryWin32ReadLink(filePath, out linkTarget))
        {
            mode |= FilePermissions.S_IFLNK;
        }
        else
        {
            mode |= (attributes & FileAttributes.Directory) != 0 ? FilePermissions.S_IFDIR : FilePermissions.S_IFREG;
        }

        if ((attributes & FileAttributes.ReadOnly) == 0)
            mode |= FilePermissions.S_IWUSR;

        fileStatus.st_mode = mode;
        
        (fileStatus.st_ctime, fileStatus.st_ctime_nsec) = ToUnixTime(in fileInfo.ftCreationTime);
        (fileStatus.st_mtime, fileStatus.st_mtime_nsec) = ToUnixTime(in fileInfo.ftLastWriteTime);
        (fileStatus.st_atime, fileStatus.st_atime_nsec) = ToUnixTime(in fileInfo.ftLastAccessTime);
        
        ReadOnlySpan<char> root = Path.GetPathRoot(filePath.AsSpan());

        if (root.IsEmpty)
        {
            root = Path.GetPathRoot(Environment.CurrentDirectory.AsSpan());
        }

        fileStatus.st_rdev = fileStatus.st_dev = root.Length > 0 && char.IsAsciiLetter(root[0])
            ? (ulong)(root[0] | 0x20) - 'a'
            : 0;
    }

    [SupportedOSPlatform("windows")]
    private static unsafe bool Win32_LStat(string filePath, out Stat fileStatus, out string? linkTarget, bool posixly_correct, bool throwOnError)
    {
        filePath = Path.GetFullPath(filePath);
        
        fileStatus = default;
        linkTarget = null;
            
        WIN32_FILE_ATTRIBUTE_DATA nativeinfo = default;
        BOOL success;
        fixed (char* pPath = filePath)
        {
            success = Windows.GetFileAttributesExW(pPath, GET_FILEEX_INFO_LEVELS.GetFileExInfoStandard, &nativeinfo);
        }

        if (success)
        {
            FromFileAttributesToStat(in nativeinfo, out fileStatus, filePath, out linkTarget);
            return true;
        }

        if (throwOnError)
        {
            var exception = Marshal.GetExceptionForHR(Marshal.GetHRForLastWin32Error())!;

            if (posixly_correct && Marshal.GetLastWin32Error() != ERROR.ERROR_ACCESS_DENIED)
            {
                string? tempPath = filePath;

                while (true)
                {
                    tempPath = Path.GetDirectoryName(tempPath);

                    if (tempPath == null)
                        break;

                    uint attributes;
                    fixed (char* pPath = tempPath)
                        attributes = Windows.GetFileAttributesW(pPath);

                    if (attributes != Windows.INVALID_FILE_ATTRIBUTES)
                    {
                        if (((FileAttributes)attributes & FileAttributes.Directory) == 0)
                        {
                            exception = new IOException("Component in path was not a directory!");
                        }

                        break;
                    }
                }
            }
                    
            throw new Git2OSException(
                $"There was an error obtaining the status of the file '{filePath}'.",
                exception);
        }

        return false;
    }

    internal static bool p_lstat_posixly(string filePath, out Stat fileStatus, bool throwOnError = false)
    {
        if (OperatingSystem.IsWindows())
        {
            return Win32_LStat(filePath, out fileStatus, out _, true, throwOnError);
        }
        
        return p_lstat(filePath, out fileStatus, throwOnError);
    }
    
    internal static bool p_lstat(string filePath, out Stat fileStatus, bool throwOnError = false)
    {
        if (OperatingSystem.IsWindows())
        {
            return Win32_LStat(filePath, out fileStatus, out _, false, throwOnError);
        }
        
        if (Syscall.lstat(filePath, out fileStatus) == 0)
        {
            return true;
        }

        if (throwOnError)
        {
            var err = Syscall.GetLastError();
            var msg = Syscall.strerror(err);
            
            throw err switch
            {
                Errno.EACCES => new UnauthorizedAccessException(msg),
                Errno.ENOENT => Path.EndsInDirectorySeparator(filePath)
                    ? new DirectoryNotFoundException(msg)
                    : new FileNotFoundException(msg),
                _ => new Git2OSException(msg)
            };
        }

        return false;
    }

    internal static unsafe bool p_stat(string filePath, out Stat fileStatus, bool throwOnError = false)
    {
        if (OperatingSystem.IsWindows())
        {
            if (!Win32_LStat(filePath, out fileStatus, out string? linkTarget, false, throwOnError))
                return false;

            if (linkTarget != null)
            {
                HANDLE handle;
                fixed (char* pPath = linkTarget)
                    handle = Windows.CreateFileW(pPath,
                        Windows.GENERIC_READ,
                        FILE.FILE_SHARE_READ | FILE.FILE_SHARE_DELETE,
                        null, 
                        OPEN.OPEN_EXISTING,
                        FILE.FILE_FLAG_BACKUP_SEMANTICS, // Allows opening directories too
                        default);

                if (handle == Windows.INVALID_HANDLE_VALUE)
                {
                    if (throwOnError)
                        throw Marshal.GetExceptionForHR(Marshal.GetHRForLastWin32Error())!;

                    return false;
                }

                string? realPath;
                try
                {
                    realPath = GetPathForHandle(handle, throwOnError);
                    
                    if (realPath == null)
                        return false;
                }
                finally
                {
                    Windows.CloseHandle(handle);
                }
                
                return Win32_LStat(realPath, out fileStatus, out _, false, throwOnError);
            }

            return true;
        }
        else
        {
            if (Syscall.stat(filePath, out fileStatus) == 0)
            {
                return true;
            }

            if (throwOnError)
            {
                var err = Syscall.GetLastError();
                var msg = Syscall.strerror(err);
            
                throw err switch
                {
                    Errno.EACCES => new UnauthorizedAccessException(msg),
                    Errno.ENOENT => Path.EndsInDirectorySeparator(filePath)
                        ? new DirectoryNotFoundException(msg)
                        : new FileNotFoundException(msg),
                    _ => new Git2OSException(msg)
                };
            }

            return false;
        }
    }

    internal static unsafe bool p_fstat(SafeFileHandle safeHandle, out Stat fileStatus, bool throwOnError = false)
    {
        Debug.Assert(!safeHandle.IsInvalid);

        fileStatus = default;
        
        if (OperatingSystem.IsWindows())
        {
            BY_HANDLE_FILE_INFORMATION fileInfo;
            var handle = new HANDLE((void*)safeHandle.DangerousGetHandle());

            if (!Windows.GetFileInformationByHandle(handle, &fileInfo))
            {
                if (throwOnError)
                    throw Marshal.GetExceptionForHR(Marshal.GetHRForLastWin32Error())!;

                return false;
            }
            
            InitStat(in fileInfo, out fileStatus, GetPathForHandle(handle, throwOnError) ?? "");
            return true;
        }
        else
        {
            if (Syscall.fstat(checked((int)safeHandle.DangerousGetHandle()), out fileStatus) == 0)
            {
                return true;
            }
            
            if (throwOnError)
            {
                var err = Syscall.GetLastError();
                var msg = Syscall.strerror(err);
            
                throw new Git2OSException(msg);
            }

            return false;
        }
    }

    private static unsafe class Win32
    {
        internal static void CreateDirectoryW(ReadOnlySpan<char> path)
        {
            int bufferLen = checked(path.Length + 1);

            char[]? array = null;
            try
            {
                Span<char> buffer = bufferLen <= 256 ? stackalloc char[256] : (array = ArrayPool<char>.Shared.Rent(bufferLen));

                path.CopyTo(buffer);
                buffer[path.Length] = '\0';

                bool success;
                fixed (char* pBuffer = buffer)
                    success = Windows.CreateDirectoryW(pBuffer, null);

                if (!success)
                {
                    throw Marshal.GetExceptionForHR(Marshal.GetHRForLastWin32Error())!;
                }
            }
            finally
            {
                if (array != null)
                    ArrayPool<char>.Shared.Return(array);
            }
        }
    }

    [UnsupportedOSPlatform("windows")]
    private static unsafe partial class Unix
    {
        [LibraryImport("libc", EntryPoint = "mkdir", SetLastError = true)]
        internal static partial int MakeDirectory([MarshalUsing(typeof(UnixPathMarshaller))] ReadOnlySpan<char> path, FilePermissions mode);

        [LibraryImport("libc", EntryPoint = "stat", SetLastError = true)]
        internal static partial int GetFileStatus([MarshalUsing(typeof(UnixPathMarshaller))] ReadOnlySpan<char> path, Stat* stat);

        [LibraryImport("libc", EntryPoint = "lstat", SetLastError = true)]
        internal static partial int GetFileStatus_Link([MarshalUsing(typeof(UnixPathMarshaller))] ReadOnlySpan<char> path, Stat* stat);

        [LibraryImport("libc", EntryPoint = "geteuid", SetLastError = true)]
        internal static partial uint GetEffectiveUserID();

        [CustomMarshaller(typeof(ReadOnlySpan<char>), MarshalMode.ManagedToUnmanagedIn, typeof(ManagedToUnmanagedIn))]
        private static unsafe class UnixPathMarshaller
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
                    _allocated = false;

                    if (managed.IsEmpty)
                    {
                        _unmanagedValue = null;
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
                            _allocated = true;
                        }
                    }

                    // Unsafe.AsPointer is safe since buffer must be pinned
                    _unmanagedValue = (byte*)Unsafe.AsPointer(ref MemoryMarshal.GetReference(buffer));

                    int byteCount = Encoding.UTF8.GetBytes(managed, buffer);
                    buffer[byteCount] = 0; // null-terminate
                }

                /// <summary>
                /// Converts the current managed string to an unmanaged string.
                /// </summary>
                /// <returns>An unmanaged string.</returns>
                public byte* ToUnmanaged() => _unmanagedValue;

                /// <summary>
                /// Frees any allocated unmanaged memory.
                /// </summary>
                public void Free()
                {
                    if (_allocated)
                        NativeMemory.Free(_unmanagedValue);
                }
            }

            public static byte* ConvertToUnmanaged(ReadOnlySpan<char> managed)
            {
                if (managed.IsEmpty)
                    return null;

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
}
