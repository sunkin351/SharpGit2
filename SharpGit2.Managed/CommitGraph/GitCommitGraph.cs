using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed.CommitGraph;

/// <summary>
/// The commit-graph of an object directory: precomputed commit metadata that speeds up revision walks. Like git, this
/// also reads a commit-graph chain (<c>objects/info/commit-graphs/commit-graph-chain</c>, written by
/// <c>git maintenance</c> and <c>git commit-graph write --split</c>) when there is no single file.
/// </summary>
public class GitCommitGraph : IDisposable
{
    internal const int MissingParentValue = 0x70000000;
    internal const int GenerationNumberMax = 0x3fffffff;
    internal const int GenerationNumberInfinity = unchecked((int)0xffffffff);

    private readonly string fileName;
    private readonly string chainDirectory;
    private readonly string chainFileName;

    /// <summary>
    /// The opened file, or the tip layer of the opened chain.
    /// </summary>
    private GitCommitGraphFile? file;

    /// <summary>
    /// The contents of the chain file <see cref="file"/> was loaded from, or <see langword="null"/> for a single file.
    /// </summary>
    private byte[]? chainContents;

    private bool @checked;
    private bool disposed;

    internal GitCommitGraph(string objectsDir, bool openFile, GitObjectIDType oidType)
    {
        this.OidType = oidType;

        this.fileName = GitPath.PosixJoin(objectsDir, "info/commit-graph");
        this.chainDirectory = GitPath.PosixJoin(objectsDir, "info/commit-graphs");
        this.chainFileName = GitPath.PosixJoin(this.chainDirectory, "commit-graph-chain");

        if (openFile)
        {
            this.file = this.Load(strict: true);
            this.@checked = true;
        }
    }

    /// <summary>
    /// The object ID type of the commits in the graph.
    /// </summary>
    public GitObjectIDType OidType { get; }

    /// <summary>Releases the commit-graph files.</summary>
    public void Dispose()
    {
        if (this.disposed)
            return;

        this.disposed = true;
        this.file?.Dispose();
        this.file = null;
    }

    /// <summary>
    /// Verifies the checksum of the opened file, or of every layer of the opened chain.
    /// </summary>
    /// <exception cref="GitObjectDatabaseException">A checksum does not match the file's contents.</exception>
    internal void Validate()
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        for (var layer = this.file; layer != null; layer = layer.BaseGraph)
        {
            layer.Validate();
        }
    }

    /// <summary>
    /// Opens the commit-graph on first use, and returns <see langword="null"/> when there is none or it can't be read.
    /// Like git, an unusable commit-graph is not an error: walks read the commits from the object database instead.
    /// </summary>
    /// <remarks>
    /// The file stays owned by this graph, and closes when it's refreshed or disposed: readers which may run meanwhile
    /// use <see cref="AcquireFile"/>.
    /// </remarks>
    internal GitCommitGraphFile? GetFile()
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        if (!this.@checked)
        {
            // Checked once, whatever the result
            this.@checked = true;
            this.file = this.Load(strict: false);
        }

        return this.file;
    }

    /// <summary>
    /// <see cref="GetFile"/>, with a reference the caller must <see cref="GitCommitGraphFile.Release"/>.
    /// </summary>
    internal GitCommitGraphFile? AcquireFile()
    {
        return this.GetFile() is { } graphFile && graphFile.TryAddRef() ? graphFile : null;
    }

    internal void Refresh()
    {
        if (!this.@checked)
            return;

        if (this.file == null || this.NeedsRefresh())
        {
            this.@checked = false;

            this.file?.Dispose();
            this.file = null;
            this.chainContents = null;
        }
    }

    private bool NeedsRefresh()
    {
        Debug.Assert(this.file != null);

        if (this.chainContents == null)
        {
            return this.file.NeedsRefresh(this.fileName);
        }

        // Git prefers a single file. Chain layers are named after their checksum, so only the chain file can change.
        if (File.Exists(this.fileName))
        {
            return true;
        }

        try
        {
            return !File.ReadAllBytes(this.chainFileName).AsSpan().SequenceEqual(this.chainContents);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    /// <summary>
    /// Reads the commit-graph: the single file, otherwise the chain.
    /// </summary>
    /// <param name="strict">
    /// Whether problems throw. Otherwise (as git reads it) an unusable single file falls back to the chain, and a chain
    /// keeps its layers up to the first one which is missing or doesn't match.
    /// </param>
    private GitCommitGraphFile? Load(bool strict)
    {
        this.chainContents = null;

        if (File.Exists(this.fileName))
        {
            if (strict)
            {
                return GitCommitGraphFile.Open(this.fileName, this.OidType);
            }

            try
            {
                return GitCommitGraphFile.Open(this.fileName, this.OidType);
            }
            catch (Exception ex) when (IsLoadException(ex))
            {
                // Git falls back to the chain
            }
        }

        if (File.Exists(this.chainFileName))
        {
            try
            {
                return this.LoadChain(strict);
            }
            catch (Exception ex) when (!strict && IsLoadException(ex))
            {
                return null;
            }
        }

        if (strict)
        {
            throw new FileNotFoundException($"Commit-graph file not found - '{this.fileName}'", this.fileName);
        }

        return null;
    }

    private static bool IsLoadException(Exception ex)
    {
        return ex is GitObjectDatabaseException or IOException or UnauthorizedAccessException or OverflowException;
    }

    /// <summary>
    /// Loads the chain file, which lists the layers' checksums, base first.
    /// </summary>
    private GitCommitGraphFile? LoadChain(bool strict)
    {
        byte[] contents = File.ReadAllBytes(this.chainFileName);

        int hexSize = this.OidType.HexSize;

        // Git sizes the chain from the file's length, one hash and newline per layer
        int count = contents.Length / (hexSize + 1);

        if (count == 0)
        {
            if (strict)
            {
                ThrowChainException("Invalid commit-graph chain file!");
            }

            return null;
        }

        var ids = new GitObjectID[count];
        GitCommitGraphFile? chain = null;

        try
        {
            ReadOnlySpan<byte> remaining = contents;

            for (int i = 0; i < count; ++i)
            {
                int newline = remaining.IndexOf((byte)'\n');
                var line = newline < 0 ? remaining : remaining[..newline];
                remaining = newline < 0 ? default : remaining[(newline + 1)..];

                // Like git, the line starts with a full hash
                if (line.Length < hexSize || !GitObjectID.TryParse(line[..hexSize], out ids[i], this.OidType))
                {
                    if (strict)
                    {
                        ThrowChainException($"Invalid commit-graph chain: line {i + 1} is not a hash!");
                    }

                    break;
                }

                string layerPath = GitPath.PosixJoin(this.chainDirectory, $"graph-{ids[i]}.graph");
                GitCommitGraphFile layer;

                try
                {
                    layer = new GitCommitGraphFile(layerPath, this.OidType, chainLayer: true);
                }
                catch (Exception ex) when (!strict && IsLoadException(ex))
                {
                    break; // git: "unable to find all commit-graph files"
                }

                if (!layer.TryAttachBase(chain, ids, i))
                {
                    layer.Dispose();

                    if (strict)
                    {
                        ThrowChainException($"Commit-graph chain does not match at layer {i + 1}!");
                    }

                    break;
                }

                chain = layer;
            }
        }
        catch
        {
            chain?.Dispose();
            throw;
        }

        if (chain != null)
        {
            this.chainContents = contents;
        }

        return chain;
    }

    [DoesNotReturn]
    private static void ThrowChainException(string message)
    {
        throw new GitObjectDatabaseException(message);
    }

    /// <summary>
    /// Opens and validates the commit-graph of <paramref name="objectsDir"/>, either <c>info/commit-graph</c> or, without
    /// it, the chain in <c>info/commit-graphs</c>.
    /// </summary>
    /// <param name="objectsDir">The path to the object directory (e.g. <c>.git/objects</c>).</param>
    /// <param name="oidType">The object ID type of the repository.</param>
    /// <exception cref="GitObjectDatabaseException">
    /// A file is malformed or its checksum does not match, or the chain does not match its layers.
    /// </exception>
    /// <exception cref="IOException">There is no commit-graph, or a file could not be read.</exception>
    public static GitCommitGraph Open(string objectsDir, GitObjectIDType oidType)
    {
        ArgumentException.ThrowIfNullOrEmpty(objectsDir);

        if (oidType is not GitObjectIDType.SHA1 and not GitObjectIDType.SHA256)
        {
            throw new ArgumentOutOfRangeException(nameof(oidType), oidType, "Invalid Object ID Type");
        }

        var graph = new GitCommitGraph(objectsDir, true, oidType);

        try
        {
            graph.Validate();
        }
        catch
        {
            graph.Dispose();
            throw;
        }

        return graph;
    }

    internal class Entry
    {
        /// <summary>
        /// The generation number of the commit, as stored in the graph.
        /// </summary>
        public int Generation;

        /// <summary>
        /// Time in seconds from UNIX epoch
        /// </summary>
        public long CommitTime;

        /// <summary>
        /// The number of parents of the commit
        /// </summary>
        public int ParentCount;

        /// <summary>
        /// The indices of the parent commits in the Commit Data table. The value of
        /// <see cref="GitCommitGraph.MissingParentValue"/> marks a position that has no parent.
        /// </summary>
        public ParentList ParentIndices;

        /// <summary>
        /// The position, in the Extra Edge List, of a parent after the first two.
        /// </summary>
        public uint ExtraParentsIndex;

        public GitObjectID TreeOid;

        /// <summary>
        /// The layer holding the entry, whose extra edge list <see cref="ExtraParentsIndex"/> refers to.
        /// </summary>
        public required GitCommitGraphFile Layer;

        public GitObjectID CommitOid;

        [InlineArray(2)]
        public struct ParentList
        {
            public int element;
        }
    }

}