namespace SharpGit2.Managed.ObjectDB;

/// <summary>Options for <see cref="GitObjectDatabase.PackBackend"/> and <see cref="GitObjectDatabase.OnePackBackend"/>.</summary>
/// <param name="objectIdType">The object ID type of the objects.</param>
public struct GitObjectDatabasePackBackendOptions(GitObjectIDType objectIdType)
{
    /// <summary>
    /// The object ID type for this object database. 0 selects the default, which is currently SHA-1.
    /// </summary>
    public GitObjectIDType ObjectIdType = objectIdType;
}