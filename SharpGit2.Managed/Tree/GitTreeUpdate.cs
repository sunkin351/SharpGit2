namespace SharpGit2.Managed.Tree;

/// <summary>What a <see cref="GitTreeUpdate"/> does.</summary>
public enum GitTreeUpdateAction
{
    /// <summary>Adds the entry, or replaces the existing entry at the path.</summary>
    InsertOrUpdate = 0,
    /// <summary>Removes the entry at the path.</summary>
    Remove = 1
}

/// <summary>A change to a tree, for <see cref="GitTree.CreateUpdated"/>.</summary>
public struct GitTreeUpdate
{
    /// <summary>What the update does.</summary>
    public GitTreeUpdateAction Action;
    /// <summary>The id of the object the entry points to, for <see cref="GitTreeUpdateAction.InsertOrUpdate"/>.</summary>
    public GitObjectID Id;
    /// <summary>The mode of the entry, for <see cref="GitTreeUpdateAction.InsertOrUpdate"/>.</summary>
    public GitFileMode FileMode;
    /// <summary>The path of the entry, relative to the tree, with <c>/</c> separators.</summary>
    public string Path;
}