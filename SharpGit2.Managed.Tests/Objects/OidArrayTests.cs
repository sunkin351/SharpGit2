using SharpGit2.Managed.Remote.Transport;

namespace SharpGit2.Managed.Tests.Objects;

/// <summary>
/// Shallow roots a server sends, kept with <see cref="GitSmartTransport.AddShallowRoot"/> and
/// <see cref="GitSmartTransport.RemoveShallowRoot"/>.
/// </summary>
public class OidArrayTests
{
    private const string Oid0 = "c070ad8c08840c8116da865b2d65593a6bb9cd2a";
    private const string Oid1 = "0966a434eb1a025db6b71485ab63a3bfbea520b6";
    private const string Oid2 = "83834a7afdaa1a1260568567f6ad90020389f664";
    private const string Oid3 = "746fb4c91a7b6190bc4761adf7410afc4b59812c";

    private static GitObjectID Id(string hex) => GitObjectID.Parse(hex, GitObjectIDType.SHA1);

    private static string[] Contents(GitValueList<GitObjectID> array) => [.. array.ToArray().Select(id => id.ToString())];

    [Fact]
    public void AddAndRemoveOidFromShallowArray()
    {
        var array = new GitValueList<GitObjectID>();

        // add some initial ids
        GitSmartTransport.AddShallowRoot(ref array, Id(Oid0));
        GitSmartTransport.AddShallowRoot(ref array, Id(Oid1));
        GitSmartTransport.AddShallowRoot(ref array, Id(Oid2));
        Assert.Equal([Oid0, Oid1, Oid2], Contents(array));

        // don't duplicate existing ids
        GitSmartTransport.AddShallowRoot(ref array, Id(Oid1));
        Assert.Equal([Oid0, Oid1, Oid2], Contents(array));

        // remove the last id
        Assert.True(GitSmartTransport.RemoveShallowRoot(ref array, Id(Oid2)));
        Assert.Equal([Oid0, Oid1], Contents(array));

        // add another id
        GitSmartTransport.AddShallowRoot(ref array, Id(Oid3));
        Assert.Equal([Oid0, Oid1, Oid3], Contents(array));

        // remove the first id
        Assert.True(GitSmartTransport.RemoveShallowRoot(ref array, Id(Oid0)));
        Assert.Equal([Oid1, Oid3], Contents(array));

        // removing a nonexistent oid does nothing
        Assert.False(GitSmartTransport.RemoveShallowRoot(ref array, Id(Oid2)));

        // add another id
        GitSmartTransport.AddShallowRoot(ref array, Id(Oid0));
        Assert.Equal([Oid1, Oid3, Oid0], Contents(array));

        // remove another id
        Assert.True(GitSmartTransport.RemoveShallowRoot(ref array, Id(Oid3)));
        Assert.Equal([Oid1, Oid0], Contents(array));

        // remove another id
        Assert.True(GitSmartTransport.RemoveShallowRoot(ref array, Id(Oid1)));
        Assert.Equal([Oid0], Contents(array));

        // remove the final id
        Assert.True(GitSmartTransport.RemoveShallowRoot(ref array, Id(Oid0)));
        Assert.Equal(0, array.Count);
    }
}
