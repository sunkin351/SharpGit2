namespace SharpGit2.Managed.Filter;

/// <summary>Options for loading filters.</summary>
public struct GitFilterOptions
{
    /// <summary>Options for loading the filters.</summary>
    public GitFilterFlags Flags;
    /// <summary>The commit whose ".gitattributes" files are read, with <see cref="GitFilterFlags.AttributesFromCommit"/>.</summary>
    public GitObjectID AttributeCommitId;
}