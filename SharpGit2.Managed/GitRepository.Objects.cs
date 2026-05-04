namespace SharpGit2.Managed;

public partial class GitRepository
{
    internal GitObject ObjectLookup(in GitObjectID id, GitObjectType type)
    {
        throw new NotImplementedException();
    }

    internal GitObject ObjectLookupPrefix(in GitObjectID id, ushort prefixLength, GitObjectType type)
    {
        if (prefixLength < Constants.MinimumObjectIDPrefixLength)
        {
            throw new Git2Exception("Ambiguous Lookup - OID Prefix is too short!");
        }

        var database = this.ObjectDatabase;

        var hexSize = this.ObjectIdType.HexSize;
        if (prefixLength > hexSize)
            prefixLength = (ushort)hexSize;

        if (prefixLength == hexSize)
        {
                
        }
        else
        {
                
        }
        
        throw new NotImplementedException();
    }
}