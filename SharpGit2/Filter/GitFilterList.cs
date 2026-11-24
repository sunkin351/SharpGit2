using System.Buffers;

using CommunityToolkit.HighPerformance;

using JetBrains.Annotations;

using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed.Filter;

/// <summary>The direction content is filtered in.</summary>
public enum GitFilterMode
{
    /// <summary>From the object database to the working directory.</summary>
    ToWorktree = 0,
    /// <summary>Same as <see cref="ToWorktree"/>, git's name for it.</summary>
    Smudge = ToWorktree,
    /// <summary>From the working directory to the object database.</summary>
    ToODB = 1,
    /// <summary>Same as <see cref="ToODB"/>, git's name for it.</summary>
    Clean = ToODB
}

/// <summary>Options for loading filters.</summary>
[Flags]
public enum GitFilterFlags
{
    /// <summary>No options.</summary>
    Default = 0,
    /// <summary>Don't fail when line ending conversion is irreversible (<c>core.safecrlf</c>).</summary>
    AllowUnsafe = 1,
    /// <summary>Ignore the system attributes file.</summary>
    NoSystemAttributes = 1 << 1,
    /// <summary>Also read the ".gitattributes" files of the HEAD commit.</summary>
    AttributesFromHead = 1 << 2,
    /// <summary>Also read the ".gitattributes" files of the commit <see cref="GitFilterOptions.AttributeCommitId"/>.</summary>
    AttributesFromCommit = 1 << 3
}

/// <summary>The file being filtered, passed to an <see cref="IGitFilter"/>.</summary>
public sealed class GitFilterSource
{
    internal GitRepository Repository;
    internal string? Path;

    /// <summary>
    /// Zero if unknown (which is likely).
    /// </summary>
    internal GitObjectID Oid;

    /// <summary>
    /// Zero if unknown
    /// </summary>
    internal UnixFileMode FileMode;

    internal GitFilterMode Mode;
    internal GitFilterOptions Options;
}

/// <summary>
/// The filters that apply to a file, in the order they run, loaded with <see cref="Load(GitRepository, GitBlob?, string, GitFilterMode, GitFilterFlags)"/>.
/// </summary>
/// <remarks>
/// The filters are chosen by the file's attributes, such as <c>text</c>, <c>eol</c> and <c>ident</c>. Towards the
/// working directory they run in ascending priority order (see <see cref="GitFilterRegistry.Register"/>), and in
/// descending order towards the object database.
/// </remarks>
[PublicAPI]
public sealed class GitFilterList
{
    /// <summary>Loads the filters that apply to a file.</summary>
    /// <param name="repo">The repository, whose attributes and configuration choose the filters.</param>
    /// <param name="blob">The blob being filtered, if known, or <see langword="null"/>.</param>
    /// <param name="path">The path of the file, relative to the working directory.</param>
    /// <param name="mode">The direction of the filtering.</param>
    /// <param name="options">Options for loading the filters.</param>
    /// <returns>The filters, or <see langword="null"/> if none apply.</returns>
    public static GitFilterList? Load(
        GitRepository repo,
        GitBlob? blob,
        string path,
        GitFilterMode mode,
        in GitFilterOptions options)
    {
        var session = new GitFilterSession()
        {
            Options = options
        };

        return GitFilterRegistry.LoadFilterList(repo, blob, path, mode, session);
    }

    /// <summary>Loads the filters that apply to a file.</summary>
    /// <param name="repo">The repository, whose attributes and configuration choose the filters.</param>
    /// <param name="blob">The blob being filtered, if known, or <see langword="null"/>.</param>
    /// <param name="path">The path of the file, relative to the working directory.</param>
    /// <param name="mode">The direction of the filtering.</param>
    /// <param name="flags">Options for loading the filters.</param>
    /// <returns>The filters, or <see langword="null"/> if none apply.</returns>
    public static GitFilterList? Load(
        GitRepository repo,
        GitBlob? blob,
        string path,
        GitFilterMode mode,
        GitFilterFlags flags)
    {
        var session = new GitFilterSession();
        session.Options.Flags = flags;

        return GitFilterRegistry.LoadFilterList(repo, blob, path, mode, session);
    }

    internal static GitFilterList? Load(
        GitRepository repo,
        GitBlob? blob,
        string path,
        GitFilterMode mode,
        GitFilterSession session)
    {
        return GitFilterRegistry.LoadFilterList(repo, blob, path, mode, session);
    }

    private GitValueList<GitFilterEntry> Filters = new();

    /// <summary>
    /// The number of filters in the list.
    /// </summary>
    public int Count => this.Filters.Count;
    private GitFilterSource Source;
    private string? Path;

    internal GitFilterList(GitRepository repo, GitFilterMode mode, GitFilterFlags flags)
        : this(new GitFilterSource()
        {
            Repository = repo,
            Mode = mode,
            Options = new GitFilterOptions() { Flags = flags }
        })
    {
    }

    internal GitFilterList(GitFilterSource source)
    {
        this.Source = source;
        this.Path = source.Path;
    }

    /// <summary>Checks whether a filter is in the list.</summary>
    /// <param name="name">The name the filter is registered with, such as <c>crlf</c> or <c>ident</c>.</param>
    /// <returns><see langword="true"/> if the list contains the filter.</returns>
    public bool Contains(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);

        for (int i = 0; i < this.Filters.Count; ++i)
        {
            if (this.Filters[i].FilterName == name)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Filters data in memory.</summary>
    /// <param name="input">The data to filter.</param>
    /// <param name="output">Receives the filtered data.</param>
    public void ApplyToBuffer(ReadOnlySpan<byte> input, IBufferWriter<byte> output)
    {
        using var destination = this.InitStream(output.AsStream());

        destination.Write(input);
    }

    /// <summary>Filters the content of a file.</summary>
    /// <param name="repo">The repository whose working directory relative paths are resolved against, or <see langword="null"/>.</param>
    /// <param name="path">The path of the file.</param>
    /// <param name="output">Receives the filtered data.</param>
    public void ApplyToFile(GitRepository? repo, string path, IBufferWriter<byte> output)
    {
        using var destination = this.InitStream(output.AsStream());

        string absPath = PathUtilities.JoinUnrooted(path, repo?.WorkingDirectory, out _);

        GitPath.ValidatePathLength(repo, absPath);

        using var source = new FileStream(absPath, FileMode.Open, FileAccess.Read, FileShare.Read);

        source.CopyTo(destination);
    }

    /// <summary>Filters the content of a blob.</summary>
    /// <param name="blob">The blob to filter.</param>
    /// <param name="output">Receives the filtered data.</param>
    public void ApplyToBlob(GitBlob blob, IBufferWriter<byte> output)
    {
        // The filters see the blob's id, which the ident filter needs to expand $Id$.
        this.Source.Oid = blob.Oid;

        using var destination = this.InitStream(output.AsStream());

        using var sourceStream = blob.GetContentStream();

        sourceStream.CopyTo(destination);
    }

    /// <summary>Filters data in memory into a stream.</summary>
    /// <param name="input">The data to filter.</param>
    /// <param name="target">The writable stream receiving the filtered data.</param>
    /// <exception cref="ArgumentException"><paramref name="target"/> is not writable.</exception>
    public void StreamFromBuffer(ReadOnlySpan<byte> input, Stream target)
    {
        using var destination = this.InitStream(target);

        destination.Write(input);
    }

    /// <summary>Filters the content of a file into a stream.</summary>
    /// <param name="repo">The repository whose working directory relative paths are resolved against, or <see langword="null"/>.</param>
    /// <param name="file">The path of the file.</param>
    /// <param name="target">The writable stream receiving the filtered data.</param>
    /// <exception cref="ArgumentException"><paramref name="target"/> is not writable.</exception>
    public void StreamFromFile(GitRepository? repo, string file, Stream target)
    {
        using var destination = this.InitStream(target);

        string absPath = PathUtilities.JoinUnrooted(file, repo?.WorkingDirectory, out _);

        GitPath.ValidatePathLength(repo, absPath);

        using var source = new FileStream(absPath, FileMode.Open, FileAccess.Read, FileShare.Read);

        source.CopyTo(destination);
    }

    /// <summary>Filters the content of a blob into a stream.</summary>
    /// <param name="blob">The blob to filter.</param>
    /// <param name="target">The writable stream receiving the filtered data.</param>
    /// <exception cref="ArgumentException"><paramref name="target"/> is not writable.</exception>
    public void StreamFromBlob(GitBlob blob, Stream target)
    {
        // The filters see the blob's id, which the ident filter needs to expand $Id$.
        this.Source.Oid = blob.Oid;

        using var destination = this.InitStream(target);

        using var sourceStream = blob.GetContentStream();

        sourceStream.CopyTo(destination);
    }

    private struct GitFilterEntry
    {
        public string FilterName;
        public IGitFilter Filter;
        public object? Context;
    }

    internal void Add(string name, IGitFilter filter, object? context)
    {
        this.Filters.Add(new GitFilterEntry { FilterName = name, Filter = filter, Context = context });
    }

    private Stream InitStream(Stream destination)
    {
        if (!destination.CanWrite)
        {
            throw new ArgumentException("Destination stream given to GitFilterList was not writable!");
        }

        var resultStream = destination;

        if (this.Filters.Count > 0)
        {
            try
            {
                var source = this.Source;
                if (source.Mode == GitFilterMode.ToWorktree)
                {
                    for (int i = this.Filters.Count - 1; i >= 0; --i)
                    {
                        ref var entry = ref this.Filters[i];
                        resultStream = entry.Filter.WriteStream(source, resultStream, ref entry.Context);
                    }
                }
                else
                {
                    int count = this.Filters.Count;
                    for (int i = 0; i < count; ++i)
                    {
                        ref var entry = ref this.Filters[i];
                        resultStream = entry.Filter.WriteStream(source, resultStream, ref entry.Context);
                    }
                }
            }
            catch
            {
                resultStream.Dispose();
                throw;
            }
        }

        return resultStream;
    }
}