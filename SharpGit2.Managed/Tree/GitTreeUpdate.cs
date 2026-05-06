namespace SharpGit2.Managed.Tree;

public enum GitTreeUpdateAction
{
    InsertOrUpdate = 0,
    Remove = 1
}

public struct GitTreeUpdate
{
    public GitTreeUpdateAction Action;
    public GitObjectID Id;
    public GitFileMode FileMode;
    public string Path;
}