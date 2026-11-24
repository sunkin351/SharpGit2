namespace SharpGit2.Managed;

/// <summary>
/// Flags for <see cref="GitBlob.Filter(string, System.Buffers.IBufferWriter{byte}, GitBlobFilterOptions?)"/>.
/// </summary>
[Flags]
public enum GitBlobFilterFlags
{
    /// <summary>No options.</summary>
    None = 0,

    /// <summary>
    /// Filters aren't applied to binary blobs: the output stays empty.
    /// </summary>
    CheckForBinary = 1 << 0,

    /// <summary>
    /// The system-wide gitattributes file isn't read.
    /// </summary>
    NoSystemAttributes = 1 << 1,

    /// <summary>
    /// The <c>.gitattributes</c> file of the HEAD commit is read.
    /// </summary>
    AttributesFromHead = 1 << 2,

    /// <summary>
    /// The <c>.gitattributes</c> file of <see cref="GitBlobFilterOptions.AttributeCommitId"/> is read.
    /// </summary>
    AttributesFromCommit = 1 << 3
}

/// <summary>
/// Options for <see cref="GitBlob.Filter(string, System.Buffers.IBufferWriter{byte}, GitBlobFilterOptions?)"/>.
/// </summary>
public sealed class GitBlobFilterOptions
{
    /// <summary>
    /// The flags; <see cref="GitBlobFilterFlags.CheckForBinary"/> by default.
    /// </summary>
    public GitBlobFilterFlags Flags { get; set; } = GitBlobFilterFlags.CheckForBinary;

    /// <summary>
    /// The commit whose attributes are read with <see cref="GitBlobFilterFlags.AttributesFromCommit"/>.
    /// </summary>
    public GitObjectID AttributeCommitId { get; set; }
}
