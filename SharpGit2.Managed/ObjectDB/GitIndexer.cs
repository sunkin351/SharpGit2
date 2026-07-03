using System.IO.MemoryMappedFiles;
using System.Security.Cryptography;
using System.Text.Unicode;

using SharpGit2.Managed.Internal;
using SharpGit2.Managed.ObjectDB.Backends.Pack;

namespace SharpGit2.Managed.ObjectDB;

public sealed class GitIndexer : IDisposable
{
    internal static uint MaxObjects = uint.MaxValue;

    private bool parsedHeader,
        packCommitted,
        haveStream,
        haveDelta,
        doFsync,
        doVerify;
    private GitObjectIDType oidType;
    private GitPackHeader packHeader;
    private GitPackFile pack;
    private UnixFileMode mode;
    private long offset;
    private long entryStart;
    private GitObjectType entryType;
    private ValueList<byte> entryData;
    //private GitPackFileStream stream;
    private uint objectCount;
    private List<object> objects;
    private List<object> deltas;
    private readonly uint[] fanout = new uint[256];
    private IncrementalHash hashContext;
    private GitObjectID.IdByteArray checksum;
    private string name;
    private GitIndexerProgressCallback progressCallback;
    private readonly byte[] objectBuffer = new byte[1024 * 8];

    private readonly Dictionary<GitObjectID, GitObjectID> expectedOids = [];

    private GitObjectDatabase odb;

    private GitObjectID.IdByteArray inBuffer;
    private int inBufferLength;
    private IncrementalHash trailer;

    public GitIndexer(string prefix, UnixFileMode mode, GitObjectDatabase odb, GitIndexerProgressCallback progress, bool doVerify = true, GitObjectIDType oidType = GitObjectIDType.SHA1)
    {
        const string suffix = "/pack";

        if (!Enum.IsDefined(oidType))
            throw new ArgumentOutOfRangeException(nameof(oidType));

        this.oidType = oidType;
        this.odb = odb;
        this.progressCallback = progress;
        this.mode = mode == default ? Constants.PackFileMode : mode;

        bool fileCreated = false;
        string? tmpPath = null;
        try
        {
            var hashName = oidType.GetHashAlgorithmName();

            this.hashContext = IncrementalHash.CreateHash(hashName);
            this.trailer = IncrementalHash.CreateHash(hashName);

            this.doVerify = doVerify;

            if (GitRepository.FSyncGitDir)
                this.doFsync = true;

            string path = Path.Combine(prefix, suffix);

            tmpPath = path;

            FileSystemHelpers.MakeTemporary(ref tmpPath, this.mode);
            fileCreated = true;

            this.pack = new GitPackFile(tmpPath, this.oidType);

            //this.pack.MWindowFile.File = MemoryMappedFile.CreateFromFile(tmpPath, FileMode.OpenOrCreate);
        }
        catch
        {
            this.hashContext?.Dispose();
            this.trailer?.Dispose();

            if (tmpPath != null)
                FileSystemHelpers.p_unlink(tmpPath);

            if (fileCreated && this.pack != null)
                File.Delete(this.pack.PackName);

            throw;
        }
    }
    
    public void Dispose()
    {
        throw new NotImplementedException();
    }

    internal string Name => this.name;

    public void Append(ReadOnlySpan<byte> data, ref GitIndexerProgress stats)
    {
        throw new NotImplementedException();
    }

    public void Commit(ref GitIndexerProgress stats)
    {
        throw new NotImplementedException();
    }

    internal void SetFSync(bool doFsync) => this.doFsync = doFsync;

    private struct DeltaInfo
    {
        public long Offset;
    }
}