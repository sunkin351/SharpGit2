namespace SharpGit2.Managed.ObjectDB;

[Flags]
public enum GitObjectDatabaseLooseBackendFlags
{
    FSync = 1 << 0,
}

public struct GitObjectDatabaseLooseBackendOptions
{
    public GitObjectDatabaseLooseBackendFlags Flags;
    public int CompressionLevel;
    public UnixFileMode DirectoryMode;
    public UnixFileMode FileMode;
    public GitObjectIDType ObjectIdType;
}