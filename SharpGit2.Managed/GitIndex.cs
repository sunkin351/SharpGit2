namespace SharpGit2.Managed;

[Flags]
public enum GitIndexCapabilities
{
    FromOwner = -1,

    IgnoreCase = 1,
    NoFilemode = 2,
    NoSymlinks = 4,
}

public sealed class GitIndex : IDisposable
{
    internal GitIndex(string path, GitObjectIDType type)
    {
        throw new NotImplementedException();
    }

    public void Dispose()
    {
        throw new NotImplementedException();
    }

    public ref readonly GitIndexEntry this[int index]
    {
        get
        {
            throw new NotImplementedException();
        }
    }

    internal int FindPosition(string path, int stage)
    {
        // Finds the position of an entry in the index
        throw new NotImplementedException();
    }

    internal void SetCapabilities(GitIndexCapabilities capabilities)
    {
        throw new NotImplementedException();
    }
}

public struct GitIndexEntry
{
    public GitObjectID Id;
}