using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Security.Cryptography;

using CommunityToolkit.HighPerformance.Buffers;

using SharpGit2.Managed.Internal;
using SharpGit2.Managed.ObjectDB.Backends.Pack;

namespace SharpGit2.Managed.CommitGraph;

/// <summary>
/// How new commits are added to an existing commit-graph chain.
/// </summary>
public enum GitCommitGraphSplitStrategy
{
    /// <summary>
    /// Don't split commit-graph files: write one <c>objects/info/commit-graph</c> file. The other split options are
    /// ignored.
    /// </summary>
    SingleFile = 0
}

/// <summary>
/// Options for <see cref="GitCommitGraphWriter"/>.
/// </summary>
public sealed class GitCommitGraphWriterOptions
{
    /// <summary>
    /// The object ID type of the commits in the graph. It must match the repositories the commits come from.
    /// </summary>
    public GitObjectIDType OidType { get; set; } = GitObjectIDType.Default;

    /// <summary>
    /// How new commits are added to an existing chain. Only <see cref="GitCommitGraphSplitStrategy.SingleFile"/> exists.
    /// </summary>
    public GitCommitGraphSplitStrategy SplitStrategy { get; set; }

    /// <summary>
    /// Level N must hold fewer commits than this many times the commits of level N + 1.
    /// Not used by <see cref="GitCommitGraphSplitStrategy.SingleFile"/>.
    /// </summary>
    public float SizeMultiple { get; set; } = 2;

    /// <summary>
    /// The number of commits that level N + 1 must exceed.
    /// Not used by <see cref="GitCommitGraphSplitStrategy.SingleFile"/>.
    /// </summary>
    public int MaxCommits { get; set; } = 64000;
}

/// <summary>
/// Writes <c>commit-graph</c> files.
/// </summary>
/// <remarks>
/// Add commits with <see cref="AddIndexFile"/> or <see cref="AddRevWalk"/>, then write the graph with
/// <see cref="Commit"/>, or get its bytes with <see cref="Dump()"/>. Every parent of an added commit must be added
/// too. Adding the same commit twice is fine. Instances are not thread safe.
/// </remarks>
public sealed class GitCommitGraphWriter
{
    // A parent position with the top bit set marks an octopus edge list.
    private const uint EdgeLastMask = 0x80000000;

    private readonly List<PackedCommit> commits = [];

    /// <summary>
    /// The <c>objects/info</c> directory the <c>commit-graph</c> file is written to.
    /// </summary>
    public string ObjectsInfoDirectory { get; }

    /// <summary>
    /// The object ID type of the commits in the graph.
    /// </summary>
    public GitObjectIDType OidType { get; }

    /// <summary>
    /// How new commits are added to an existing chain.
    /// </summary>
    public GitCommitGraphSplitStrategy SplitStrategy { get; }

    /// <summary>
    /// See <see cref="GitCommitGraphWriterOptions.SizeMultiple"/>. Stored, not used.
    /// </summary>
    public float SizeMultiple { get; }

    /// <summary>
    /// See <see cref="GitCommitGraphWriterOptions.MaxCommits"/>. Stored, not used.
    /// </summary>
    public int MaxCommits { get; }

    /// <summary>
    /// Creates a writer.
    /// </summary>
    /// <param name="objectsInfoDirectory">The <c>objects/info</c> directory; <see cref="Commit"/> writes
    /// <c>commit-graph</c> there.</param>
    /// <param name="options">The options, or <see langword="null"/> for the defaults.</param>
    public GitCommitGraphWriter(string objectsInfoDirectory, GitCommitGraphWriterOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(objectsInfoDirectory);

        options ??= new GitCommitGraphWriterOptions();

        if (options.OidType is not GitObjectIDType.SHA1 and not GitObjectIDType.SHA256)
        {
            throw new ArgumentOutOfRangeException(nameof(options), options.OidType, "Invalid object ID type.");
        }

        if (options.SplitStrategy is not GitCommitGraphSplitStrategy.SingleFile)
        {
            throw new ArgumentOutOfRangeException(nameof(options), options.SplitStrategy, "Invalid split strategy.");
        }

        this.ObjectsInfoDirectory = objectsInfoDirectory;
        this.OidType = options.OidType;
        this.SplitStrategy = options.SplitStrategy;
        this.SizeMultiple = options.SizeMultiple;
        this.MaxCommits = options.MaxCommits;
    }

    /// <summary>
    /// The number of commits added so far, counting duplicates.
    /// </summary>
    public int Count => this.commits.Count;

    /// <summary>
    /// Adds every commit in a pack.
    /// </summary>
    /// <param name="repository">The repository that owns the pack.</param>
    /// <param name="indexPath">The path of the pack's <c>.idx</c> file.</param>
    public void AddIndexFile(GitRepository repository, string indexPath)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentException.ThrowIfNullOrEmpty(indexPath);
        this.CheckOidType(repository);

        var odb = repository.ObjectDatabase;

        using var pack = GitPackFile.GetPack(indexPath, this.OidType);

        foreach (var id in pack)
        {
            if (!odb.TryReadHeader(in id, out _, out var type))
            {
                throw new GitObjectNotFoundException($"Object {id} from pack '{indexPath}' not found.");
            }

            if (type != GitObjectType.Commit)
            {
                continue;
            }

            this.commits.Add(PackedCommit.FromCommit(repository.Objects.LookupCommit(in id)));
        }
    }

    /// <summary>
    /// Adds every commit the walk returns, running it to the end.
    /// </summary>
    public void AddRevWalk(GitRevWalk walk)
    {
        ArgumentNullException.ThrowIfNull(walk);

        var repository = walk.Repository;
        this.CheckOidType(repository);

        while (walk.Next(out var id))
        {
            this.commits.Add(PackedCommit.FromCommit(repository.Objects.LookupCommit(in id)));
        }
    }

    /// <summary>
    /// Writes the graph to <c>objects/info/commit-graph</c>, replacing it atomically.
    /// </summary>
    /// <remarks>
    /// Like git, nothing is written (and an existing file is kept) when no commits were added.
    /// </remarks>
    /// <exception cref="GitObjectNotFoundException">The parent of an added commit wasn't added.</exception>
    public void Commit()
    {
        if (this.commits.Count == 0)
        {
            return;
        }

        string path = GitPath.PosixJoin(this.ObjectsInfoDirectory, "commit-graph");

        // objects/info is created when it's missing.
        var flags = GitFileBuffer.Flags.DoNotBuffer
                    | GitFileBuffer.Flags.CreateLeadingDirectories
                    | (GitRepository.FSyncGitDir ? GitFileBuffer.Flags.FSync : 0);

        const UnixFileMode mode = UnixFileMode.UserRead | UnixFileMode.UserWrite
                                  | UnixFileMode.GroupRead | UnixFileMode.OtherRead;

        using var file = new GitFileBuffer(path, flags, mode);
        using (var stream = file.GetWriteStream())
        {
            this.Write(stream);
        }

        file.Commit();
    }

    /// <summary>
    /// Returns the bytes of the graph without writing a file.
    /// </summary>
    /// <exception cref="GitObjectNotFoundException">The parent of an added commit wasn't added.</exception>
    public byte[] Dump()
    {
        using var stream = new MemoryStream();
        this.Write(stream);
        return stream.ToArray();
    }

    /// <summary>
    /// Writes the bytes of the graph to <paramref name="destination"/>.
    /// </summary>
    /// <exception cref="GitObjectNotFoundException">The parent of an added commit wasn't added.</exception>
    public void Dump(Stream destination)
    {
        ArgumentNullException.ThrowIfNull(destination);
        this.Write(destination);
    }

    private void CheckOidType(GitRepository repository)
    {
        if (repository.ObjectIdType != this.OidType)
        {
            throw new ArgumentException(
                $"The repository uses {repository.ObjectIdType} object IDs, but the commit-graph writer uses {this.OidType}.",
                nameof(repository));
        }
    }

    /// <summary>
    /// Sorts the commits by ID and drops duplicates.
    /// </summary>
    private void SortAndDeduplicate()
    {
        var commits = this.commits;
        commits.Sort(static (x, y) => GitObjectID.CompareTo(in x.CommitId, in y.CommitId));

        int count = commits.Count;
        int kept = Math.Min(count, 1);

        for (int i = 1; i < count; ++i)
        {
            if (!GitObjectID.Equals(in commits[kept - 1].CommitId, in commits[i].CommitId))
            {
                commits[kept++] = commits[i];
            }
        }

        commits.RemoveRange(kept, count - kept);
    }

    /// <summary>
    /// Resolves parent positions, then gives each commit 1 + its highest parent generation, as git computes
    /// topological levels.
    /// </summary>
    /// <remarks>
    /// Every parent is re-checked before a commit is finished, so a commit reached through another path while it
    /// waits on the stack gets the correct generation.
    /// </remarks>
    private static void ComputeGenerationNumbers(List<PackedCommit> commits)
    {
        int count = commits.Count;
        var positions = new Dictionary<GitObjectID, int>(count);

        for (int i = 0; i < count; ++i)
        {
            positions.Add(commits[i].CommitId, i);
        }

        foreach (var commit in commits)
        {
            var parents = commit.Parents;
            var parentIndices = new int[parents.Length];

            for (int j = 0; j < parentIndices.Length; ++j)
            {
                if (!positions.TryGetValue(parents[j], out parentIndices[j]))
                {
                    throw new GitObjectNotFoundException($"Parent commit {parents[j]} not found in commit graph.");
                }
            }

            commit.Generation = 0;
            commit.ParentIndices = parentIndices;
        }

        // Everything above a commit on the stack is one of its ancestors, so the stack never holds a commit twice
        // unless the history has a cycle.
        var stack = new int[count];

        for (int i = 0; i < count; ++i)
        {
            if (commits[i].Generation != 0)
            {
                continue;
            }

            int depth = 0;
            stack[depth++] = i;

            while (depth > 0)
            {
                var current = commits[stack[depth - 1]];
                bool allParentsComputed = true;
                uint maxGeneration = 0;

                foreach (int parentIndex in current.ParentIndices)
                {
                    uint generation = commits[parentIndex].Generation;

                    if (generation == 0)
                    {
                        if (depth == count)
                        {
                            throw new GitObjectDatabaseException("The commit history has a cycle; can't write a commit-graph.");
                        }

                        allParentsComputed = false;
                        stack[depth++] = parentIndex;
                        break;
                    }

                    maxGeneration = Math.Max(maxGeneration, generation);
                }

                if (allParentsComputed)
                {
                    --depth;
                    current.Generation = Math.Min(maxGeneration, (uint)GitCommitGraph.GenerationNumberMax - 1) + 1;
                }
            }
        }
    }

    private static void WriteChunkHeader(ArrayPoolBufferWriter<byte> buffer, uint chunkId, long offset)
    {
        var span = buffer.GetSpan(12);

        BinaryPrimitives.WriteUInt32BigEndian(span, chunkId);
        BinaryPrimitives.WriteInt64BigEndian(span[4..], offset);

        buffer.Advance(12);
    }

    private static void WriteUInt32(ArrayPoolBufferWriter<byte> buffer, uint value)
    {
        BinaryPrimitives.WriteUInt32BigEndian(buffer.GetSpan(4), value);
        buffer.Advance(4);
    }

    /// <summary>
    /// Writes the graph to the stream.
    /// </summary>
    private void Write(Stream destination)
    {
        this.SortAndDeduplicate();

        var commits = this.commits;
        ComputeGenerationNumbers(commits);

        int oidSize = this.OidType.HashSize;
        int count = commits.Count;

        // Commit Data and Extra Edge List chunks.
        using var commitData = new ArrayPoolBufferWriter<byte>(checked(count * (oidSize + 16)));
        using var edgeList = new ArrayPoolBufferWriter<byte>();
        uint edgeCount = 0;

        foreach (var commit in commits)
        {
            Debug.Assert(commit.CommitId.IdType == this.OidType && commit.TreeId.IdType == this.OidType);

            commit.TreeId.GetReadOnlyHashSpan().CopyTo(commitData.GetSpan(oidSize));
            commitData.Advance(oidSize);

            var parents = commit.ParentIndices;

            WriteUInt32(commitData, parents.Length == 0 ? (uint)GitCommitGraph.MissingParentValue : (uint)parents[0]);

            if (parents.Length < 2)
            {
                WriteUInt32(commitData, (uint)GitCommitGraph.MissingParentValue);
            }
            else if (parents.Length == 2)
            {
                WriteUInt32(commitData, (uint)parents[1]);
            }
            else
            {
                if (edgeCount >= EdgeLastMask)
                {
                    throw new GitObjectDatabaseException("Too many octopus edges to write a commit-graph.");
                }

                WriteUInt32(commitData, EdgeLastMask | edgeCount);

                for (int j = 1; j < parents.Length; ++j)
                {
                    WriteUInt32(edgeList, (uint)parents[j] | (j + 1 == parents.Length ? EdgeLastMask : 0));
                }

                edgeCount = checked(edgeCount + (uint)(parents.Length - 1));
            }

            uint generation = Math.Min(commit.Generation, (uint)GitCommitGraph.GenerationNumberMax);
            ulong commitTime = (ulong)commit.CommitTime;

            WriteUInt32(commitData, (generation << 2) | ((uint)(commitTime >> 32) & 0x3));
            WriteUInt32(commitData, (uint)commitTime);
        }

        int chunks = edgeList.WrittenCount > 0 ? 4 : 3;

        using var hash = IncrementalHash.CreateHash(this.OidType.GetHashAlgorithmName());
        using var buffer = new ArrayPoolBufferWriter<byte>(checked(8 + (chunks + 1) * 12 + 256 * 4 + count * oidSize));

        // Header.
        var header = buffer.GetSpan(8);
        BinaryPrimitives.WriteUInt32BigEndian(header, GitCommitGraphFile.CGSignature);
        header[4] = GitCommitGraphFile.Version;
        header[5] = this.OidType.HashVersion;
        header[6] = (byte)chunks;
        header[7] = 0; // base graph files
        buffer.Advance(8);

        // Chunk table of contents.
        long offset = 8 + (chunks + 1) * 12;
        WriteChunkHeader(buffer, GitCommitGraphFile.OidFanoutId, offset);
        offset += 256 * sizeof(uint);
        WriteChunkHeader(buffer, GitCommitGraphFile.OidLookupId, offset);
        offset += (long)count * oidSize;
        WriteChunkHeader(buffer, GitCommitGraphFile.CommitDataId, offset);
        offset += commitData.WrittenCount;

        if (edgeList.WrittenCount > 0)
        {
            WriteChunkHeader(buffer, GitCommitGraphFile.ExtraEdgeListId, offset);
            offset += edgeList.WrittenCount;
        }

        WriteChunkHeader(buffer, 0, offset);

        // OID Fanout chunk.
        int fanoutCount = 0;

        for (int i = 0; i < 256; ++i)
        {
            while (fanoutCount < count && commits[fanoutCount].CommitId.GetReadOnlyHashSpan()[0] <= i)
            {
                ++fanoutCount;
            }

            WriteUInt32(buffer, (uint)fanoutCount);
        }

        // OID Lookup chunk.
        foreach (var commit in commits)
        {
            commit.CommitId.GetReadOnlyHashSpan().CopyTo(buffer.GetSpan(oidSize));
            buffer.Advance(oidSize);
        }

        Debug.Assert(buffer.WrittenCount == offset - commitData.WrittenCount - edgeList.WrittenCount);

        hash.AppendData(buffer.WrittenSpan);
        destination.Write(buffer.WrittenSpan);

        hash.AppendData(commitData.WrittenSpan);
        destination.Write(commitData.WrittenSpan);

        hash.AppendData(edgeList.WrittenSpan);
        destination.Write(edgeList.WrittenSpan);

        // Checksum trailer.
        Span<byte> checksum = stackalloc byte[GitObjectID.MaxByteSizeConst];
        int written = hash.GetHashAndReset(checksum);

        Debug.Assert(written == oidSize);

        destination.Write(checksum[..written]);
    }

    private sealed class PackedCommit
    {
        public required GitObjectID CommitId;
        public required GitObjectID TreeId;
        public required ImmutableArray<GitObjectID> Parents;
        public required long CommitTime;
        public int[] ParentIndices = [];
        public uint Generation;

        public static PackedCommit FromCommit(GitCommit commit) => new()
        {
            CommitId = commit.ObjectID,
            TreeId = commit.TreeId,
            Parents = commit.Parents,
            CommitTime = commit.CommitTime.ToUnixTimeSeconds()
        };
    }
}
