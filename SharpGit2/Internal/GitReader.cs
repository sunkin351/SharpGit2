using CommunityToolkit.HighPerformance.Buffers;

using SharpGit2.Managed.Filter;
using SharpGit2.Managed.Index;
using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.Internal;

/// <summary>
/// The result of <see cref="GitReader.Read"/>.
/// </summary>
internal enum GitReaderResult
{
    /// <summary>The file was read.</summary>
    Found,

    /// <summary>There's no such file.</summary>
    NotFound,

    /// <summary>The working directory file doesn't match the index.</summary>
    Mismatch
}

/// <summary>
/// Reads the contents of files from a tree, an index or the working directory.
/// </summary>
internal abstract class GitReader
{
    /// <summary>
    /// Reads the file at <paramref name="path"/>.
    /// </summary>
    /// <param name="contents">The contents (as they would be in the object database).</param>
    /// <param name="id">The id of the contents as a blob.</param>
    /// <param name="mode">The mode of the file.</param>
    /// <param name="path">The path of the file, relative to the working directory.</param>
    public abstract GitReaderResult Read(string path, out ReadOnlyMemory<byte> contents, out GitObjectID id, out GitFileMode mode);

    /// <summary>Creates a reader for the files of a tree.</summary>
    public static GitReader ForTree(GitTree tree)
    {
        ArgumentNullException.ThrowIfNull(tree);

        return new TreeReader(tree);
    }

    /// <summary>
    /// Creates a reader for the blobs of <paramref name="index"/>'s entries, or of the repository's index when it's
    /// <see langword="null"/>.
    /// </summary>
    public static GitReader ForIndex(GitRepository repository, GitIndex? index)
    {
        ArgumentNullException.ThrowIfNull(repository);

        return new IndexReader(repository, index ?? repository.Index);
    }

    /// <summary>
    /// Creates a reader for the working directory files, read through their filters (to the object database). With
    /// <paramref name="validateIndex"/>, a file whose mode or contents differ from the repository's index (or that isn't in
    /// it) is a <see cref="GitReaderResult.Mismatch"/>.
    /// </summary>
    public static GitReader ForWorkdir(GitRepository repository, bool validateIndex)
    {
        ArgumentNullException.ThrowIfNull(repository);

        return new WorkdirReader(repository, validateIndex ? repository.Index : null);
    }

    // Reads the files of a tree
    private sealed class TreeReader(GitTree tree) : GitReader
    {
        public override GitReaderResult Read(string path, out ReadOnlyMemory<byte> contents, out GitObjectID id, out GitFileMode mode)
        {
            if (!tree.TryGetEntryByPath(path, out var entry))
            {
                contents = default;
                id = default;
                mode = default;
                return GitReaderResult.NotFound;
            }

            var blob = tree.Repository.Objects.LookupBlob(in entry.ObjectId);

            contents = blob.GetRawContent();
            id = entry.ObjectId;
            mode = entry.FileMode;
            return GitReaderResult.Found;
        }
    }

    // Reads the blobs of an index
    private sealed class IndexReader(GitRepository repository, GitIndex index) : GitReader
    {
        public override GitReaderResult Read(string path, out ReadOnlyMemory<byte> contents, out GitObjectID id, out GitFileMode mode)
        {
            if (!index.TryGetByPath(path, 0, out var entry))
            {
                contents = default;
                id = default;
                mode = default;
                return GitReaderResult.NotFound;
            }

            var blob = repository.Objects.LookupBlob(in entry.Id);

            contents = blob.GetRawContent();
            id = entry.Id;
            mode = (GitFileMode)entry.Mode;
            return GitReaderResult.Found;
        }
    }

    // Reads the working directory files
    private sealed class WorkdirReader(GitRepository repository, GitIndex? index) : GitReader
    {
        public override GitReaderResult Read(string path, out ReadOnlyMemory<byte> contents, out GitObjectID id, out GitFileMode mode)
        {
            contents = default;
            id = default;
            mode = default;

            string fullPath = repository.GetWorkingDirectoryPath(path);

            switch (FileSystemHelpers.LinkStat(fullPath, out var st, false))
            {
                case FileSystemHelpers.FileSystemResult.Success:
                    break;
                case FileSystemHelpers.FileSystemResult.NotFound:
                    return GitReaderResult.NotFound;
                default:
                    throw new GitOSException($"could not stat '{fullPath}'");
            }

            var fileMode = (GitFileMode)GitFileSystemIterator.CanonicalMode((uint)st.st_mode);
            byte[] data;

            if (fileMode == GitFileMode.Link)
            {
                // Reads the file the link points to (through the filters). The link's own text is what git diffs and what the index
                // holds.
                data = new byte[checked((int)st.st_size)];

                if (!FileSystemHelpers.p_readlink(fullPath, data, out int written) || written != data.Length)
                {
                    throw new GitOSException($"could not read symlink '{fullPath}'");
                }
            }
            else if (st.st_mode.IsDirectory)
            {
                // Reading the directory fails (EISDIR)
                throw new GitOSException($"could not read '{fullPath}': it is a directory");
            }
            else if (GitFilterList.Load(repository, null, path, GitFilterMode.ToODB, GitFilterFlags.Default) is { } filters)
            {
                // Patch application uses the filtered data, to match git
                using var filtered = new ArrayPoolBufferWriter<byte>();

                filters.ApplyToFile(repository, fullPath, filtered);
                data = filtered.WrittenSpan.ToArray();
            }
            else
            {
                data = File.ReadAllBytes(fullPath);
            }

            var dataId = GitObjectDatabase.Hash(data, GitObjectType.Blob, repository.ObjectIdType);

            if (index != null
                && (!index.TryGetByPath(path, 0, out var entry)
                    || (uint)fileMode != entry.Mode
                    || dataId != entry.Id))
            {
                return GitReaderResult.Mismatch;
            }

            contents = data;
            id = dataId;
            mode = fileMode;
            return GitReaderResult.Found;
        }
    }
}
