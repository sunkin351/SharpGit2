using System.Buffers;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

using CommunityToolkit.HighPerformance.Buffers;

using SharpGit2.Managed.ObjectDB.Backends.Pack;

namespace SharpGit2.Managed.CommitGraph;

internal enum GitCommitGraphSplitStrategyType
{
    SingleFile = 0
}

internal class GitCommitGraphWriter
{
    public readonly string ObjectsInfoDirectory;
    public readonly GitObjectIDType OidType;
    public List<GitCommitGraphFile.PackedCommit> Commits = [];

    public GitCommitGraphWriter(string objectsInfoDirectory, GitObjectIDType oidType)
    {
        ArgumentException.ThrowIfNullOrEmpty(objectsInfoDirectory);

        if (oidType is not GitObjectIDType.SHA1 and not GitObjectIDType.SHA256)
        {
            throw new ArgumentOutOfRangeException(nameof(oidType), oidType, "Invalid Object ID Type");
        }

        this.ObjectsInfoDirectory = objectsInfoDirectory;
        this.OidType = oidType;
    }

    public GitCommitGraphWriter(
        string objectsInfoDirectory,
        GitObjectIDType oidType,
        GitCommitGraphSplitStrategyType strategy = GitCommitGraphSplitStrategyType.SingleFile,
        float sizeMultiple = 2,
        int maxCommits = 0)
        : this(objectsInfoDirectory, oidType)
    {

    }

    public void AddIndexFile(GitRepository repository, string indexPath)
    {
        var odb = repository.ObjectDatabase;

        using var pack = GitPackFile.GetPack(indexPath, this.OidType);

        foreach (var id in pack)
        {
            if (!odb.TryReadHeader(in id, out _, out var type) || type != GitObjectType.Commit)
            {
                continue;
            }

            var commit = repository.Objects.LookupCommit(in id);

            var packedCommit = GitCommitGraphFile.PackedCommit.FromCommit(commit);

            this.Commits.Add(packedCommit);
        }
    }

    public void AddRevWalk(GitRevWalk revWalk)
    {
        throw new NotImplementedException();
    }



    public void Dump(IBufferWriter<byte> writer)
    {
        throw new NotImplementedException();
    }

    private static void ComputeGenerationNumbers(List<GitCommitGraphFile.PackedCommit> commits)
    {
        var packedCommitMap = new Dictionary<GitObjectID, GitCommitGraphFile.PackedCommit>(commits.Count);

        uint i = 0;
        foreach (var childPackedCommit in commits)
        {
            childPackedCommit.Index = i;

            packedCommitMap.Add(childPackedCommit.CommitId, childPackedCommit);
        }

        foreach (var childPackedCommit in commits)
        {
            var parentIndices = new uint[childPackedCommit.Parents.Length];
            int j = 0;

            foreach (ref readonly var parent in childPackedCommit.Parents.AsSpan())
            {
                if (!packedCommitMap.TryGetValue(parent, out var parentPackedCommit))
                {
                    throw new GitObjectDatabaseException($"Parent commit {parent} was not found in commit graph!");
                }

                parentIndices[j++] = parentPackedCommit.Index;
            }

            childPackedCommit.ParentIndices = ImmutableCollectionsMarshal.AsImmutableArray(parentIndices);
        }

        // Here on is a Naive implementation of the algorithm
        Stack<uint> indexStack = new(checked(commits.Count * 3));

        int count = commits.Count;
        for (i = 0; (int)i < count; ++i)
        {
            indexStack.Push(i);
        }

        var commitStates = new GenerationNumberCommitState[count];

        while (indexStack.TryPop(out i))
        {
            if (commitStates[i] == GenerationNumberCommitState.Visited)
                continue;

            var childPackedCommit = commits[(int)i];

            if (commitStates[i] == GenerationNumberCommitState.Expanded)
            {
                uint generation = 0;

                if (!childPackedCommit.ParentIndices.IsDefaultOrEmpty)
                {
                    foreach (uint parentIndex in childPackedCommit.ParentIndices)
                    {
                        var parent = commits[(int)parentIndex];

                        generation = Math.Max(generation, parent.Generation);
                    }
                }

                if (generation < GitCommitGraph.GenerationNumberMax)
                {
                    generation += 1;
                }

                childPackedCommit.Generation = generation;
                commitStates[i] = GenerationNumberCommitState.Visited;
                continue;
            }

            if (childPackedCommit.ParentIndices.IsDefaultOrEmpty)
            {
                childPackedCommit.Generation = 1;
                commitStates[i] = GenerationNumberCommitState.Visited;
                continue;
            }

            indexStack.Push(i);

            foreach (var parentIndex in childPackedCommit.ParentIndices)
            {
                if (commitStates[parentIndex] != GenerationNumberCommitState.Unvisited)
                {
                    continue;
                }

                commitStates[parentIndex] = GenerationNumberCommitState.Added;
                indexStack.Push(parentIndex);
            }

            commitStates[i] = GenerationNumberCommitState.Expanded;
        }
    }

    private static void WriteChunkHeader(uint chunkId, long offset, IBufferWriter<byte> writer)
    {
        var span = writer.GetSpan(12);

        BinaryPrimitives.WriteInt64BigEndian(span.Slice(4), offset);
        BinaryPrimitives.WriteUInt32BigEndian(span, chunkId);

        writer.Advance(12);
    }

    private void WriteTo(Stream stream)
    {
        using var hashCtx = IncrementalHash.CreateHash(this.OidType.GetHashAlgorithmName());

        var oidFanout = new uint[256];
        Utilities.SHA256HashField checksum;

        int oidSize = this.OidType.HashSize;

        Debug.Assert(oidSize <= Unsafe.SizeOf<Utilities.SHA256HashField>());

        var commits = this.Commits;
        commits.Sort((x, y) => GitObjectID.CompareTo(in x.CommitId, in y.CommitId));

        // remove duplicates (can be optimized further)
        for (int i = 1; i < commits.Count;)
        {
            if (GitObjectID.Equals(in commits[i - 1].CommitId, in commits[i].CommitId))
            {
                commits.RemoveAt(i);
                continue;
            }

            i += 1;
        }

        ComputeGenerationNumbers(commits);

        int oidFanoutCount = 0;
        for (int i = 0; i < 256; ++i)
        {
            while (oidFanoutCount < commits.Count
                   && commits[oidFanoutCount].CommitId.Id[0] <= i)
            {
                oidFanoutCount += 1;
            }

            oidFanout[i] = BitConverter.IsLittleEndian ? BinaryPrimitives.ReverseEndianness((uint)oidFanoutCount) : (uint)oidFanoutCount;
        }

        int edgeListLength = 0;
        foreach (var commit in commits)
        {
            if (commit.ParentIndices is { IsDefault: false, Length: > 2 } indices)
            {
                edgeListLength = checked(edgeListLength + unchecked(indices.Length - 1));
            }
        }

        int chunks = edgeListLength > 0 ? 4 : 3;

        using var buffer = new ArrayPoolBufferWriter<byte>();
        var headerSpan = buffer.GetSpan(8);

        BinaryPrimitives.WriteUInt32BigEndian(headerSpan, GitCommitGraphFile.CGSignature);
        headerSpan[4] = GitCommitGraphFile.Version;
        headerSpan[5] = this.OidType switch
        {
            GitObjectIDType.SHA1 => 1,
            GitObjectIDType.SHA256 => 2
        };
        headerSpan[6] = (byte)chunks; // Chunk Count
        headerSpan[7] = 0; // Base graph files

        buffer.Advance(8);

        long offset = 8 + (chunks + 1) * 12;
        WriteChunkHeader(GitCommitGraphFile.OidFanoutId, offset, buffer);

        offset += 256 * sizeof(uint);
        WriteChunkHeader(GitCommitGraphFile.OidLookupId, offset, buffer);

        offset += (long)oidSize * commits.Count;
        WriteChunkHeader(GitCommitGraphFile.CommitDataId, offset, buffer);

        offset += (long)(oidSize + 16) * commits.Count;
        if (edgeListLength > 0)
        {
            WriteChunkHeader(GitCommitGraphFile.ExtraEdgeListId, offset, buffer);
            offset += (long)edgeListLength * sizeof(uint);
        }

        WriteChunkHeader(0, offset, buffer);

        Debug.Assert(buffer.WrittenCount == 8 + (chunks + 1) * 12);

        hashCtx.AppendData(buffer.WrittenSpan);
        stream.Write(buffer.WrittenSpan);

        // OID Fanout Chunk
        hashCtx.AppendData(MemoryMarshal.AsBytes(oidFanout));
        stream.Write(MemoryMarshal.AsBytes(oidFanout));

        buffer.FastClear();

        // OID Lookup Chunk
        foreach (var commit in commits)
        {
            var span = buffer.GetSpan(oidSize);
            var sourceSpan = commit.CommitId.GetReadOnlyHashSpan();

            Debug.Assert(commit.CommitId.IdType == this.OidType);
            Debug.Assert(sourceSpan.Length == oidSize);

            sourceSpan.CopyTo(span);

            buffer.Advance(oidSize);
        }

        Debug.Assert(buffer.WrittenCount == oidSize * commits.Count);

        hashCtx.AppendData(buffer.WrittenSpan);
        stream.Write(buffer.WrittenSpan);

        buffer.FastClear();

        // Commit Data Chunk

        throw new NotImplementedException();
    }

    private enum GenerationNumberCommitState
    {
        Unvisited = 0,
        Added = 1,
        Expanded = 2,
        Visited = 3
    }
}