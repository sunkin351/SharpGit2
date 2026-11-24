namespace SharpGit2.Managed.ObjectDB;

/// <summary>Options of the loose object backend.</summary>
[Flags]
public enum GitObjectDatabaseLooseBackendFlags
{
    /// <summary>Flush object files to disk before they are moved into place.</summary>
    FSync = 1 << 0
}

/// <summary>Options for <see cref="GitObjectDatabase.LooseBackend"/>.</summary>
public struct GitObjectDatabaseLooseBackendOptions
{
    /// <summary>Options of the backend.</summary>
    public GitObjectDatabaseLooseBackendFlags Flags;
    /// <summary>
    /// The zlib compression level of written objects: 1 (fastest) to 9 (smallest), 0 for no compression, or a negative
    /// value for the default (1).
    /// </summary>
    public int CompressionLevel;
    /// <summary>The permissions of created directories, or 0 for the default.</summary>
    public UnixFileMode DirectoryMode;
    /// <summary>The permissions of created object files, or 0 for the default (read-only).</summary>
    public UnixFileMode FileMode;
    /// <summary>The object ID type of the objects (SHA-1 by default).</summary>
    public GitObjectIDType ObjectIdType;
}