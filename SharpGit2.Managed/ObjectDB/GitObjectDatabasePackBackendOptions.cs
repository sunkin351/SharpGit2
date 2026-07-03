namespace SharpGit2.Managed.ObjectDB;

public struct GitObjectDatabasePackBackendOptions(GitObjectIDType objectIdType)
{
    /// <summary>
    /// The object ID type for this object database. 0 selects the default, which is currently SHA-1.
    /// </summary>
    public GitObjectIDType ObjectIdType = objectIdType;
}