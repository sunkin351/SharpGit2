using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace SharpGit2.Managed;

internal static class Constants
{
    public const string attribute_internal_true = "[internal]__TRUE__";
    public const string attribute_internal_false = "[internal]__FALSE__";
    public const string attribute_internal_unset = "[internal]__UNSET__";

    public const long MaxAttributeFileSize = 100 * 1024 * 1024;

    public const int GitRepositoryMaxVersion = 1;

    public static char PathListSeparator => OperatingSystem.IsWindows() ? ';' : ':';

    public const string DotGit = ".git";

    public const string GitDirectoryShortname = "GIT~1";

    public const UnixFileMode FileModeAllPermissions = (UnixFileMode)(7 * 64 + 7 * 8 + 7); // 0777
    public const UnixFileMode FileModeReadWritePermissions = (UnixFileMode)(6 * 64 + 6 * 8 + 6); // 0666

    public const string GitHeadFile = "HEAD";
    public const string GitFetchHeadFile = "FETCH_HEAD";
    public const string GitDirFile = "gitdir";
    public const string CommonDirFile = "commondir";

    public const string ObjectsDir = "objects/";
    public const UnixFileMode ObjectsDirMode = FileModeAllPermissions;
    public const UnixFileMode ObjectsFileMode = (UnixFileMode)(4 * 64 + 4 * 8 + 4); // 0444

    public const string RefsDir = "refs/";
    public const string RefsHeadsDir = RefsDir + "heads/";
    public const string RefsTagsDir = RefsDir + "tags/";
    public const string RefsRemotesDir = RefsDir + "remotes/";
    public const string RefsNotesDir = RefsDir + "notes/";
    public const string ReflogDir = "logs/";
    public const string WorktreesDir = "worktrees/";

    public const UnixFileMode RefsDirMode = FileModeAllPermissions;
    public const UnixFileMode RefsFileMode = FileModeReadWritePermissions;

    public const UnixFileMode ReflogDirMode = FileModeAllPermissions;
    public const UnixFileMode ReflogMode = FileModeReadWritePermissions;

    public const string RenamedRefFile = RefsDir + "RENAMED-REF";

    public const string GitFileContentPrefix = "gitdir:";
    public const string GitSymRef = "ref: ";

    public static readonly Encoding UTF8NoBOM = new UTF8Encoding(false);
    public const int RepositoryVersionDefault = 0;

    public const UnixFileMode DefaultFileMode = FileModeReadWritePermissions;

    /// <summary>0755, the permissions of a directory.</summary>
    public const UnixFileMode DirectoryMode = (UnixFileMode)(7 * 64 + 5 * 8 + 5);

    /// <summary>0644, the permissions of a blob file.</summary>
    public const UnixFileMode BlobFileMode = (UnixFileMode)(6 * 64 + 4 * 8 + 4);

    /// <summary>0755, the permissions of an executable blob file.</summary>
    public const UnixFileMode ExecutableBlobFileMode = (UnixFileMode)(7 * 64 + 5 * 8 + 5);

    public const string GitDefaultBranch = "master";

    public const int GitAbbrevDefault = 7;

    /// <summary>The shortest object id prefix.</summary>
    public const int GitOidMinPrefixLength = 4;

    public const string GitRemoteOrigin = "origin";

    public const int MaxReferenceNestingLevel = 10;
    public const int DefaultReferenceNestingLevel = 5;

    public const int MinimumObjectIDPrefixLength = 4;
    public const int MaxPathLength = 4096;
    public const string WorktreeLockFile = "locked";

    public const int AlternatesMaxDepth = 5;

    internal static readonly GitObjectID EmptyBlobSHA1 = new GitObjectID(
        GitObjectIDType.SHA1,
        [0xe6, 0x9d, 0xe2, 0x9b, 0xb2, 0xd1, 0xd6, 0x43, 0x4b, 0x8b,
            0x29, 0xae, 0x77, 0x5a, 0xd8, 0xc2, 0xe4, 0x8c, 0x53, 0x91]);
    
    internal static readonly GitObjectID EmptyTreeSHA1 = new GitObjectID(
        GitObjectIDType.SHA1,
        [0x4b, 0x82, 0x5d, 0xc6, 0x42, 0xcb, 0x6e, 0xb9, 0xa0, 0x60,
            0xe5, 0x4b, 0xf8, 0xd6, 0x92, 0x88, 0xfb, 0xee, 0x49, 0x04]);

    // 473a0f4c3be8a93681a267e3b1e9a7dcda1185436fe141f7749120a303721813
    internal static readonly GitObjectID EmptyBlobSHA256 = new GitObjectID(
        GitObjectIDType.SHA256,
        [0x47, 0x3a, 0x0f, 0x4c, 0x3b, 0xe8, 0xa9, 0x36, 0x81, 0xa2, 0x67, 0xe3, 0xb1, 0xe9, 0xa7, 0xdc,
            0xda, 0x11, 0x85, 0x43, 0x6f, 0xe1, 0x41, 0xf7, 0x74, 0x91, 0x20, 0xa3, 0x03, 0x72, 0x18, 0x13]);

    // 6ef19b41225c5369f1c104d45d8d85efa9b057b53b14b4b9b939dd74decc5321
    internal static readonly GitObjectID EmptyTreeSHA256 = new GitObjectID(
        GitObjectIDType.SHA256,
        [0x6e, 0xf1, 0x9b, 0x41, 0x22, 0x5c, 0x53, 0x69, 0xf1, 0xc1, 0x04, 0xd4, 0x5d, 0x8d, 0x85, 0xef,
            0xa9, 0xb0, 0x57, 0xb5, 0x3b, 0x14, 0xb4, 0xb9, 0xb9, 0x39, 0xdd, 0x74, 0xde, 0xcc, 0x53, 0x21]);

    public const UnixFileMode PackFileMode = (UnixFileMode)(4 * 64 + 4 * 8 + 4); // 0444
    public const uint PackSignature = 0x5041434b; // "PACK"
    public const uint PackIdxSignature = 0xff744f63; // "\377tOc"
    public const int PackVersion = 2;

    public static bool SupportedPackVersion(int version)
    {
        return version == PackVersion;
    }

    public const int PackFileOFSDelta = 6;
    public const int PackFileREFDelta = 7;

    /// <summary>
    /// The largest delta base which is buffered in memory, when it has to be read with random access.
    /// </summary>
    public const int DeltaBaseMemoryLimit = 16 * 1024 * 1024;

    public const int PackCacheMemoryLimit = 16 * 1024 * 1024;
    public const int PackCacheSizeLimit = 1024 * 1024;
    public const string MultiPackIndexFileName = "multi-pack-index";

    [DoesNotReturn]
    internal static void ThrowWindowsPlatformNotSupported()
    {
        throw new PlatformNotSupportedException("Only Windows kernel version 6.1+ is supported! (Windows 7+)");
    }
}