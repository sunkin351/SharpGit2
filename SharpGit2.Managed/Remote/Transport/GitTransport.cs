using System.Collections.Frozen;
using System.Collections.Immutable;

using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.Remote.Push;

namespace SharpGit2.Managed.Remote.Transport;

public abstract class GitTransport : IAsyncDisposable
{
    private static readonly FrozenDictionary<string, Func<GitRemote, GitTransport>> BuiltInTransports = new Dictionary<string, Func<GitRemote, GitTransport>>(StringComparer.OrdinalIgnoreCase)
    {
        { "git", remote => CreateSmart(remote, transport => new GitSmartSubTransport(transport), false) },
        { "http", remote => CreateSmart(remote, transport => new GitSmartHttpSubTransport(transport), false) },
        { "https", remote => CreateSmart(remote, transport => new GitSmartHttpSubTransport(transport), false) },
        { "file", CreateLocal }
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private static readonly Dictionary<string, Func<GitRemote, GitTransport>> CustomTransports = new(StringComparer.OrdinalIgnoreCase);

    public static void Register(string urlScheme, Func<GitRemote, GitTransport> transportCreate)
    {
        ArgumentException.ThrowIfNullOrEmpty(urlScheme);
        ArgumentNullException.ThrowIfNull(transportCreate);

        CustomTransports.Add(urlScheme, transportCreate);
    }

    public static bool Unregister(string urlScheme)
    {
        return CustomTransports.Remove(urlScheme);
    }

    public static GitTransport Create(GitRemote remote, Uri url)
    {
        var func = FindTransportByUrl(url);

        if (func == null)
        {
            throw new GitNetException("Unsupported URL Protocol!");
        }

        var transport = func(remote);

        return transport;
    }

    public static GitTransport CreateDummy(GitRemote remote)
    {
        throw new NotImplementedException();
    }

    public static GitTransport CreateLocal(GitRemote remote)
    {
        return new GitLocalTransport(remote);
    }

    private static GitTransport CreateSmart(GitRemote remote, GitSmartSubtransportCallback callback, bool rpc)
    {
        return new GitSmartTransport(remote, callback, rpc);
    }

    public delegate IGitSmartSubTransport GitSmartSubtransportCallback(GitSmartTransport transport);

    private static Func<GitRemote, GitTransport>? FindTransportByUrl(Uri url)
    {
        return FindTransportByScheme(url.Scheme);
    }

    private static Func<GitRemote, GitTransport>? FindTransportByScheme(string scheme)
    {
        if (CustomTransports.TryGetValue(scheme, out var transportCreate) || BuiltInTransports.TryGetValue(scheme, out transportCreate))
        {
            return transportCreate;
        }

        return null;
    }

    public static IGitSmartSubTransport CreateSmartHTTPSubTransport(GitTransport owner)
    {
        return new GitSmartHttpSubTransport((GitSmartTransport)owner);
    }

    public static IGitSmartSubTransport CreateSmartGitSubTransport(GitTransport owner)
    {
        return new GitSmartSubTransport((GitSmartTransport)owner);
    }

    public static IGitSmartSubTransport CreateSmartSSHSubTransport(GitTransport owner)
    {
        throw new NotImplementedException();
    }

    public abstract GitRemoteCapabilities Capabilities { get; }

    public abstract GitObjectIDType OidType { get; }

    public abstract bool IsConnected { get; }

    public abstract void Connect(Uri url, GitDirection direction, in GitRemoteConnectOptions options);

    public virtual Task ConnectAsync(Uri url, GitDirection direction, GitRemoteConnectOptions options, CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
            return Task.FromCanceled(cancellationToken);

        try
        {
            this.Connect(url, direction, options);
            return Task.CompletedTask;
        }
        catch (Exception e)
        {
            return Task.FromException(e);
        }
    }

    public abstract void Cancel();

    public abstract void Close();

    public abstract void Dispose();

    public virtual ValueTask DisposeAsync()
    {
        try
        {
            this.Dispose();
            return ValueTask.CompletedTask;
        }
        catch (Exception e)
        {
            return ValueTask.FromException(e);
        }
    }

    public abstract void SetConnectOptions(in GitRemoteConnectOptions options);

    public abstract IEnumerable<GitRemoteHead> EnumerateRemoteReferences();

    public abstract void Push(GitPush push);

    public abstract void NegotiateFetch(GitRepository repository, in GitFetchNegotiation fetchData);

    public abstract IEnumerable<GitObjectID> GetShallowRoots();

    public abstract void DownloadPack(GitRepository repository, ref GitIndexerProgress stats);

    public void SmartCertificateCheck(GitCertificate certificate, bool valid, string hostname)
    {
        throw new NotImplementedException();
    }

    public GitCredential SmartCredentials(string user, int methods)
    {
        throw new NotImplementedException();
    }


}