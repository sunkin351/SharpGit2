namespace SharpGit2.Managed.Attributes;

/// <summary>Options for looking up attributes.</summary>
public struct GitAttributeOptions
{
    /// <summary>Where the attributes are read from.</summary>
    public GitAttributeCheckFlags Flags;
    /// <summary>The commit whose ".gitattributes" files are read, with <see cref="GitAttributeCheckFlags.IncludeCommit"/>.</summary>
    public GitObjectID AttributeCommitId;
}