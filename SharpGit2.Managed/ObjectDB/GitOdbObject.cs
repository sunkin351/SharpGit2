namespace SharpGit2.Managed.ObjectDB;

internal sealed class GitOdbObject
{
    public GitObjectID Oid;
    public GitRawObject RawObject;
    
    public GitOdbObject(in GitObjectID id, in GitRawObject rawObject)
    {
        Oid = id;
        RawObject = rawObject;
    }
}
