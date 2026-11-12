namespace SharpGit2.Managed.ReferenceDB.RefTable;

/// <summary>
/// The reftable library's error kinds.
/// </summary>
internal enum ReftableError
{
    /// <summary>Unexpected file system behaviour.</summary>
    IO = -2,

    /// <summary>Format inconsistency while reading data.</summary>
    Format = -3,

    /// <summary>A table file does not exist. The stack handles it specially (a concurrent writer may have removed it).</summary>
    NotExist = -4,

    /// <summary>Trying to access locked data.</summary>
    Lock = -5,

    /// <summary>
    /// Misuse of the API: a record without a name, records out of order or outside the writer's limits, a multi-line
    /// log message without <see cref="ReftableWriteOptions.ExactLogMessage"/>, reading the wrong record type, ...
    /// </summary>
    Api = -6,

    /// <summary>Decompression error.</summary>
    Zlib = -7,

    /// <summary>A table was written without any blocks.</summary>
    EmptyTable = -8,

    /// <summary>An entry does not fit into a block, e.g. an oversized reflog message.</summary>
    EntryTooBig = -11,

    /// <summary>Trying to write out-of-date data.</summary>
    Outdated = -12,
}

/// <summary>
/// An error raised by the reftable library. <see cref="Error"/> tells callers which kind it is, so they can
/// branch on it.
/// </summary>
internal sealed class ReftableException : GitReferenceException
{
    public ReftableError Error { get; }

    public ReftableException(ReftableError error, string message, Exception? innerException = null)
        : base(message, innerException!)
    {
        this.Error = error;
    }

    internal static ReftableException Format(string message) => new(ReftableError.Format, message);

    internal static ReftableException Api(string message) => new(ReftableError.Api, message);
}
