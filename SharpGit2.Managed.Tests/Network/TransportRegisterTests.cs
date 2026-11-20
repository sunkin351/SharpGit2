using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.Remote;
using SharpGit2.Managed.Remote.Push;
using SharpGit2.Managed.Remote.Transport;

namespace SharpGit2.Managed.Tests.Network;

/// <summary>
/// The tests that register built-in schemes ("ssh", "bundle"): registration is process-wide, so they don't run in
/// parallel with the tests that use those transports.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class TransportRegistryCollection
{
    public const string Name = "Transport registry";
}

/// <summary>
/// Transport registration.
/// </summary>
/// <remarks>
/// Transport registration is process-wide, so every test here uses its own scheme, except for "ssh" and "bundle"
/// (hence <see cref="TransportRegistryCollection"/>).
/// </remarks>
[Collection(TransportRegistryCollection.Name)]
public class TransportRegisterTests
{
    private const string ProxyUrl = "https://proxy";

    private static GitRemote DetachedRemote() => GitRemote.CreateDetached("https://example.com/repo.git");

    [Fact]
    public void CustomTransport()
    {
        var dummy = new DummyTransport();

        GitTransport.Register("something", _ => dummy);

        try
        {
            var transport = GitTransport.Create(DetachedRemote(), "something://somepath");

            Assert.Same(dummy, transport);
        }
        finally
        {
            Assert.True(GitTransport.Unregister("something"));
        }
    }

    [Fact]
    public void CustomTransport_ErrorDoubleRegister()
    {
        GitTransport.Register("something-double", _ => new DummyTransport());

        try
        {
            Assert.Throws<GitTransportExistsException>(() => GitTransport.Register("something-double", _ => new DummyTransport()));
        }
        finally
        {
            Assert.True(GitTransport.Unregister("something-double"));
        }
    }

    [Fact]
    public void CustomTransport_ErrorRemoveNonExisting()
    {
        Assert.False(GitTransport.Unregister("something-missing"));
    }

    [Fact]
    public void CustomTransport_Ssh()
    {
        string[] urls =
        [
            "ssh://somehost:somepath",
            "ssh+git://somehost:somepath",
            "git+ssh://somehost:somepath",
            "git@somehost:somepath",
            "ssh://somehost:somepath%20with%20%spaces",
            "ssh://somehost:somepath with spaces"
        ];

        // SSH is not built in yet
        foreach (string url in urls)
        {
            Assert.Throws<NotSupportedException>(() => GitTransport.Create(DetachedRemote(), url));
        }

        var dummy = new DummyTransport();
        GitTransport.Register("ssh", _ => dummy);

        try
        {
            Assert.Same(dummy, GitTransport.Create(DetachedRemote(), "git@somehost:somepath"));
        }
        finally
        {
            Assert.True(GitTransport.Unregister("ssh"));
        }

        foreach (string url in urls)
        {
            Assert.Throws<NotSupportedException>(() => GitTransport.Create(DetachedRemote(), url));
        }
    }

    private static string NewTemporaryDirectory()
    {
        string path = Path.Combine(SharpGit2RepositoryTestBase.TemporaryDirectory, $"register-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    [FactOnUnix]
    public void CustomSshPrecedesColonBundlePath()
    {
        string directory = NewTemporaryDirectory();

        try
        {
            string path = Path.Combine(directory, "colon-path", "host:like.bundle");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.Copy(SharpGit2BasicTests.Fixture("bundle/testrepo.bundle"), path);

            var dummy = new DummyTransport();
            GitTransport.Register("ssh", _ => dummy);

            try
            {
                Assert.Same(dummy, GitTransport.Create(DetachedRemote(), path));
            }
            finally
            {
                Assert.True(GitTransport.Unregister("ssh"));
            }
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    // A custom bundle transport overrides the built-in one: registration has the last word
    [Fact]
    public void CustomBundleOverridesProbe()
    {
        string directory = NewTemporaryDirectory();

        try
        {
            string path = Path.Combine(directory, "bundle-path", "probed.bundle");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.Copy(SharpGit2BasicTests.Fixture("bundle/testrepo.bundle"), path);

            var dummy = new DummyTransport();
            GitTransport.Register("bundle", _ => dummy);

            try
            {
                Assert.Same(dummy, GitTransport.Create(DetachedRemote(), path));
            }
            finally
            {
                Assert.True(GitTransport.Unregister("bundle"));
            }

            // without it, the built-in one
            var transport = GitTransport.Create(DetachedRemote(), path);
            Assert.IsType<GitBundleTransport>(transport);
            transport.Dispose();
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    // A custom bundle transport overrides the absolute-path probe: on Windows, the drive-rooted probe
    // runs before the colon check
    [Fact]
    public void CustomBundleOverridesAbsoluteProbe()
    {
        string path = Path.GetFullPath(SharpGit2BasicTests.Fixture("bundle/testrepo.bundle"));
        Assert.True(Path.IsPathRooted(path));

        var dummy = new DummyTransport();
        GitTransport.Register("bundle", _ => dummy);

        try
        {
            Assert.Same(dummy, GitTransport.Create(DetachedRemote(), path));
        }
        finally
        {
            Assert.True(GitTransport.Unregister("bundle"));
        }
    }

    [Fact]
    public async Task CustomTransport_Callbacks()
    {
        int called = 0;
        const string Url = "custom://somepath";

        GitTransport.Register("custom", remote => new GitSmartTransport(remote, owner => new CustomSubTransport(owner, () => called++, () => called++), false));

        try
        {
            var transport = GitTransport.Create(GitRemote.CreateDetached(Url), Url);

            var options = new GitRemoteConnectOptions
            {
                FollowRedirects = GitRemoteRedirectType.None,
                ProxyOptions = new GitProxyOptions { Url = ProxyUrl }
            };

            // This is expected to fail, since the sub-transport's stream is not implemented
            await Assert.ThrowsAnyAsync<Exception>(async () => await transport.ConnectAsync(Url, GitDirection.Fetch, options));

            // The counter goes up twice when everything goes as planned
            Assert.Equal(2, called);

            transport.Close();
            transport.Dispose();
        }
        finally
        {
            Assert.True(GitTransport.Unregister("custom"));
        }
    }

    [Fact]
    public void BuiltInTransports()
    {
        var remote = DetachedRemote();

        Assert.IsType<GitSmartTransport>(GitTransport.Create(remote, "https://example.com/repo.git"));
        Assert.IsType<GitSmartTransport>(GitTransport.Create(remote, "HTTP://example.com/repo.git"));
        Assert.IsType<GitSmartTransport>(GitTransport.Create(remote, "git://example.com/repo.git"));
        Assert.Equal("GitLocalTransport", GitTransport.Create(remote, "file:///tmp/repo.git").GetType().Name);
        Assert.Equal("GitLocalTransport", GitTransport.Create(remote, SharpGit2BasicTests.Fixture("testrepo.git")).GetType().Name);

        Assert.Throws<GitNetException>(() => GitTransport.Create(remote, "unknown://example.com/repo.git"));
        Assert.Throws<GitNetException>(() => GitTransport.Create(remote, SharpGit2BasicTests.Fixture("does-not-exist.git")));
    }

    private sealed class CustomSubTransport(GitSmartTransport owner, Action calledAtAll, Action calledWithProxy) : IGitSmartSubTransport
    {
        public Stream Action(string url, GitSmartServiceType action)
        {
            // The counter goes up once if this is called at all, and once more if the proxy URL gets through
            calledAtAll();

            if (owner.connectOptions.ProxyOptions?.Url == ProxyUrl)
            {
                calledWithProxy();
            }

            return new UnimplementedStream();
        }

        public void Close()
        {
        }

        public void Dispose()
        {
        }
    }

    private sealed class UnimplementedStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotImplementedException("unimplemented");

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotImplementedException("unimplemented");
    }

    private sealed class DummyTransport : GitTransport
    {
        public override GitRemoteCapabilities Capabilities => default;
        public override GitObjectIDType OidType => GitObjectIDType.SHA1;
        public override bool IsConnected => false;

        public override ValueTask ConnectAsync(string url, GitDirection direction, GitRemoteConnectOptions? options, CancellationToken cancelToken = default)
            => throw new NotSupportedException();

        public override void Close()
        {
        }

        public override void Dispose()
        {
        }

        public override void SetConnectOptions(GitRemoteConnectOptions options) => throw new NotSupportedException();

        public override IEnumerable<GitRemoteHead> EnumerateRemoteReferences() => throw new NotSupportedException();

        public override ValueTask PushAsync(GitPush push, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public override ValueTask NegotiateFetchAsync(GitRepository repository, GitFetchNegotiation fetchData, CancellationToken cancelToken)
            => throw new NotSupportedException();

        public override IEnumerable<GitObjectID> GetShallowRoots() => throw new NotSupportedException();

        public override ValueTask DownloadPackAsync(GitRepository repository, GitIndexerProgress stats, CancellationToken cancelToken)
            => throw new NotSupportedException();
    }
}
