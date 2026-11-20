using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

using SharpGit2.Managed.Remote;
using SharpGit2.Managed.Remote.Push;
using SharpGit2.Managed.Remote.Transport;
using SharpGit2.Managed.Tests.Network.GitProtocol;
using SharpGit2.Managed.Tests.Network.Remote;

namespace SharpGit2.Managed.Tests.Network.Http;

/// <summary>
/// The activities that <see cref="GitTrace"/> records.
/// </summary>
public sealed class TraceTests : SharpGit2RepositoryTestBase
{
    private const string TestSourceName = "SharpGit2.Tests.Trace";
    private static readonly ActivitySource TestSource = new(TestSourceName);

    /// <summary>
    /// Records the stopped activities of one test: the listener is process wide, so only the activities under the
    /// test's own root activity (its trace) are kept.
    /// </summary>
    private sealed class Recorder : IDisposable
    {
        private readonly ActivityListener listener;
        private readonly Activity root;

        public ConcurrentQueue<Activity> Stopped { get; } = new();

        public Recorder(ActivitySamplingResult sampling)
        {
            this.listener = new ActivityListener
            {
                // (by name: the test source must not be created inside of this callback, or it isn't listened to)
                ShouldListenTo = source => source.Name is GitTrace.ActivitySourceName or TestSourceName,
                Sample = (ref ActivityCreationOptions<ActivityContext> options) =>
                    options.Source.Name == TestSourceName ? ActivitySamplingResult.AllDataAndRecorded : sampling,
                ActivityStopped = activity =>
                {
                    if (activity.TraceId == this.root?.TraceId && activity.Source.Name == GitTrace.ActivitySourceName)
                    {
                        this.Stopped.Enqueue(activity);
                    }
                }
            };

            _ = TestSource;
            ActivitySource.AddActivityListener(this.listener);

            this.root = TestSource.StartActivity("test") ?? throw new InvalidOperationException("the test's root activity wasn't created");
        }

        public void Dispose()
        {
            try
            {
                this.root.Dispose();
            }
            finally
            {
                // A listener left behind would change the sampling of every later test
                this.listener.Dispose();
            }
        }
    }

    private const string RepoUrl = "http://git.test/testrepo.git";

    private GitHttpBackendHandler SetupBackend()
    {
        Assert.SkipUnless(GitHttpBackendHandler.IsGitAvailable, "git is not installed");

        this.CreateSandbox(nameof(TraceTests), null);
        FileSystemCopy(Fixture("testrepo.git"), Path.Combine(this.SandboxPath, "testrepo.git"));
        this.Repository = GitRepository.InitRepository(Path.Combine(this.SandboxPath, "client.git"), true);

        return new GitHttpBackendHandler(this.SandboxPath);
    }

    private static GitFetchOptions Options(HttpMessageHandler? handler) => new()
    {
        Callbacks = new RemoteCallbacks
        {
            transport = (remote, _) => new GitSmartTransport(remote, owner => new GitSmartHttpSubTransport(owner, handler == null ? null : _ => handler), true)
        }
    };

    [Fact]
    public async Task FetchTracesEachRequest()
    {
        var handler = this.SetupBackend();
        using var recorder = new Recorder(ActivitySamplingResult.AllDataAndRecorded);

        using (var origin = this.Repository!.Remotes.Create("origin", RepoUrl))
        {
            await origin.FetchAsync(null, Options(handler));
        }

        var requests = recorder.Stopped.Where(a => a.OperationName == GitTrace.ActivityNames.HttpRequest).ToList();

        // The ref advertisement, then the negotiation
        Assert.Equal(["GET", "POST"], requests.Select(a => a.DisplayName));

        var get = requests[0];
        Assert.Equal(ActivityKind.Client, get.Kind);
        Assert.Equal("GET", get.GetTagItem("http.request.method"));
        Assert.Equal(RepoUrl + "/info/refs?service=git-upload-pack", get.GetTagItem("url.full"));
        Assert.Equal("git.test", get.GetTagItem("server.address"));
        Assert.Equal(80, get.GetTagItem("server.port"));
        Assert.Equal("git-upload-pack", get.GetTagItem(GitTrace.TagNames.Service));
        Assert.Equal(200, get.GetTagItem("http.response.status_code"));
        Assert.Equal(ActivityStatusCode.Unset, get.Status);

        var post = requests[1];
        Assert.Equal(RepoUrl + "/git-upload-pack", post.GetTagItem("url.full"));
        Assert.True((int)post.GetTagItem(GitTrace.TagNames.RequestBodySize)! > 0);

        // With all data, the headers are events
        string sent = (string)post.Events.Single(e => e.Name == GitTrace.EventNames.RequestHeaders).Tags.Single().Value!;
        Assert.StartsWith("POST /testrepo.git/git-upload-pack HTTP/1.1\nHost: git.test\n", sent);
        Assert.Contains("Content-Type: application/x-git-upload-pack-request\n", sent);

        string received = (string)post.Events.Single(e => e.Name == GitTrace.EventNames.ResponseHeaders).Tags.Single().Value!;
        Assert.StartsWith("HTTP/1.1 200", received);
        Assert.Contains("Content-Type: application/x-git-upload-pack-result\n", received);
    }

    [Fact]
    public async Task HeadersNeedAllData()
    {
        var handler = this.SetupBackend();
        using var recorder = new Recorder(ActivitySamplingResult.PropagationData);

        using (var origin = this.Repository!.Remotes.Create("origin", RepoUrl))
        {
            await origin.FetchAsync(null, Options(handler));
        }

        // Without all data, activities exist (for propagation) but nothing is recorded on them
        var requests = recorder.Stopped.Where(a => a.OperationName == GitTrace.ActivityNames.HttpRequest).ToList();
        Assert.Equal(2, requests.Count);
        Assert.All(requests, a => Assert.Empty(a.Events));
    }

    [Fact]
    public async Task CredentialsAreNotTraced()
    {
        var handler = this.SetupBackend();
        using var recorder = new Recorder(ActivitySamplingResult.AllDataAndRecorded);

        using (var origin = this.Repository!.Remotes.Create("origin", "http://user:secret@git.test/testrepo.git"))
        {
            await origin.FetchAsync(null, Options(handler));
        }

        foreach (var activity in recorder.Stopped)
        {
            Assert.DoesNotContain("secret", (string)activity.GetTagItem("url.full")!);

            foreach (var e in activity.Events)
            {
                foreach (var tag in e.Tags)
                {
                    Assert.DoesNotContain("secret", tag.Value?.ToString() ?? "");
                }
            }
        }
    }

    [Fact]
    public async Task ConnectionsAndFailuresAreTraced()
    {
        // A real connection (the backend handler above replaces the sockets): a server that has no repository
        int port;
        using (var probe = new TcpListener(IPAddress.Loopback, 0))
        {
            probe.Start();
            port = ((IPEndPoint)probe.LocalEndpoint).Port;
        }

        using var server = new HttpListener();
        server.Prefixes.Add($"http://127.0.0.1:{port}/");
        server.Start();

        var serving = Task.Run(async () =>
        {
            var context = await server.GetContextAsync();
            context.Response.StatusCode = 404;
            context.Response.Close();
        }, TestContext.Current.CancellationToken);

        this.CreateSandbox(nameof(TraceTests), null);
        this.Repository = GitRepository.InitRepository(Path.Combine(this.SandboxPath, "client.git"), true);

        using var recorder = new Recorder(ActivitySamplingResult.AllDataAndRecorded);

        using (var origin = this.Repository.Remotes.Create("origin", $"http://127.0.0.1:{port}/missing.git"))
        {
            await Assert.ThrowsAnyAsync<GitNetException>(() => origin.FetchAsync(null, Options(null)));
        }

        await serving;

        var request = Assert.Single(recorder.Stopped, a => a.OperationName == GitTrace.ActivityNames.HttpRequest);

        var connect = Assert.Single(request.Events, e => e.Name == GitTrace.EventNames.Connect);
        var tags = connect.Tags.ToDictionary(t => t.Key, t => t.Value);
        Assert.Equal("127.0.0.1", tags["server.address"]);
        Assert.Equal(port, tags["server.port"]);
        Assert.Equal(false, tags[GitTrace.TagNames.IsProxy]);

        Assert.Equal(404, request.GetTagItem("http.response.status_code"));
        Assert.Equal(ActivityStatusCode.Error, request.Status);
        Assert.Contains(request.Events, e => e.Name == "exception");
    }

    private static Activity Single(Recorder recorder, string name) =>
        Assert.Single(recorder.Stopped, a => a.OperationName == name);

    private static IEnumerable<Activity> ChildrenOf(Recorder recorder, Activity parent) =>
        recorder.Stopped.Where(a => a.ParentSpanId == parent.SpanId);

    [Fact]
    public async Task CloneTracesItsSteps()
    {
        var handler = this.SetupBackend();
        using var recorder = new Recorder(ActivitySamplingResult.AllDataAndRecorded);

        using var repo = await GitRepository.CloneAsync(RepoUrl, Path.Combine(this.SandboxPath, "clone"),
            new GitCloneOptions { FetchOptions = Options(handler) });

        var clone = Single(recorder, GitTrace.ActivityNames.Clone);
        Assert.Equal(RepoUrl, clone.GetTagItem(GitTrace.TagNames.RemoteUrl));
        Assert.Equal(false, clone.GetTagItem(GitTrace.TagNames.Bare));
        Assert.Equal(false, clone.GetTagItem(GitTrace.TagNames.Local));
        Assert.Equal(ActivityStatusCode.Unset, clone.Status);

        // The clone connects to learn the object format, fetches, then checks out
        Assert.Equal(
            [GitTrace.ActivityNames.Connect, GitTrace.ActivityNames.Fetch, GitTrace.ActivityNames.Checkout],
            ChildrenOf(recorder, clone).OrderBy(a => a.StartTimeUtc).Select(a => a.OperationName).Distinct());

        var fetch = Single(recorder, GitTrace.ActivityNames.Fetch);
        Assert.Equal("origin", fetch.GetTagItem(GitTrace.TagNames.RemoteName));
        Assert.Equal(
            [GitTrace.ActivityNames.Negotiate, GitTrace.ActivityNames.DownloadPack, GitTrace.ActivityNames.UpdateTips],
            ChildrenOf(recorder, fetch).OrderBy(a => a.StartTimeUtc).Select(a => a.OperationName));

        var negotiate = Single(recorder, GitTrace.ActivityNames.Negotiate);
        Assert.Equal(true, negotiate.GetTagItem(GitTrace.TagNames.NeedPack));
        Assert.True((int)negotiate.GetTagItem(GitTrace.TagNames.Wants)! > 0);

        // The indexer's counts: every object of the pack was either received or already local
        var download = Single(recorder, GitTrace.ActivityNames.DownloadPack);
        long total = (long)download.GetTagItem(GitTrace.TagNames.TotalObjects)!;
        Assert.True(total > 0);
        Assert.Equal(total, (long)download.GetTagItem(GitTrace.TagNames.ReceivedObjects)! + (long)download.GetTagItem(GitTrace.TagNames.LocalObjects)!);
        Assert.True((long)download.GetTagItem(GitTrace.TagNames.ReceivedBytes)! > 0);

        // Over stateless smart HTTP the pack is the response to the negotiation's POST, so the request is under the
        // negotiation and the download only reads its body
        Assert.Equal(["POST"], ChildrenOf(recorder, negotiate).Where(a => a.OperationName == GitTrace.ActivityNames.HttpRequest).Select(a => a.DisplayName));
        Assert.DoesNotContain(ChildrenOf(recorder, download), a => a.OperationName == GitTrace.ActivityNames.HttpRequest);

        // and the reference advertisement's GET is under the connect
        var connect = Single(recorder, GitTrace.ActivityNames.Connect);
        Assert.Equal(["GET"], ChildrenOf(recorder, connect).Select(a => a.DisplayName));

        var checkout = Single(recorder, GitTrace.ActivityNames.Checkout);
        Assert.True((int)checkout.GetTagItem(GitTrace.TagNames.Updated)! > 0);
        Assert.Equal(0, checkout.GetTagItem(GitTrace.TagNames.Removed));
    }

    [Fact]
    public async Task PushTracesItsSteps()
    {
        var handler = this.SetupBackend();
        handler.GitConfig["http.receivepack"] = "true";

        // receive-pack's automatic gc/maintenance runs detached, after http-backend exits, and could still be writing
        // in the server repository when the sandbox is deleted
        handler.GitConfig["receive.autogc"] = "false";
        handler.GitConfig["gc.auto"] = "0";
        handler.GitConfig["maintenance.auto"] = "false";

        using (var origin = this.Repository!.Remotes.Create("origin", RepoUrl))
        {
            await origin.FetchAsync(null, Options(handler));
        }

        var tree = GitRevParse.RevParseSingle(this.Repository, "refs/remotes/origin/master^{tree}").Oid;
        var commit = PushTests.WriteCommit(this.Repository, in tree, "pushed\n");
        this.Repository.References.Create("refs/heads/pushed", in commit, true);

        using var recorder = new Recorder(ActivitySamplingResult.AllDataAndRecorded);

        using (var origin = this.Repository.Remotes.Lookup("origin"))
        {
            await origin.PushAsync(["refs/heads/pushed"], new GitPushOptions { Callbacks = Options(handler).Callbacks });
        }

        var push = Single(recorder, GitTrace.ActivityNames.Push);
        Assert.Equal(["refs/heads/pushed"], (string[])push.GetTagItem(GitTrace.TagNames.RefSpecs)!);

        var upload = Single(recorder, GitTrace.ActivityNames.Upload);
        Assert.Equal(push.SpanId, upload.ParentSpanId);
        Assert.Equal(1, upload.GetTagItem(GitTrace.TagNames.PushedReferences));
        Assert.Equal(0, upload.GetTagItem(GitTrace.TagNames.RejectedReferences));

        Assert.Contains(ChildrenOf(recorder, upload), a => a.OperationName == GitTrace.ActivityNames.Connect);
        Assert.Contains(ChildrenOf(recorder, push), a => a.OperationName == GitTrace.ActivityNames.UpdateTips);
    }

    [Fact]
    public async Task FailedOperationsAreErrors()
    {
        this.SetupBackend();
        using var recorder = new Recorder(ActivitySamplingResult.AllDataAndRecorded);

        // Nothing serves this repository
        using (var origin = this.Repository!.Remotes.Create("origin", "http://git.test/missing.git"))
        {
            await Assert.ThrowsAnyAsync<GitNetException>(() => origin.FetchAsync(null, Options(new GitHttpBackendHandler(this.SandboxPath))));
        }

        var fetch = Single(recorder, GitTrace.ActivityNames.Fetch);
        var connect = Single(recorder, GitTrace.ActivityNames.Connect);

        Assert.Equal(fetch.SpanId, connect.ParentSpanId);
        Assert.All((Activity[])[fetch, connect], a =>
        {
            Assert.Equal(ActivityStatusCode.Error, a.Status);
            Assert.Contains(a.Events, e => e.Name == "exception");
        });
    }

    // git:// has no requests: its connection is an event of the connect activity
    [Fact]
    public async Task GitProtocolConnectionIsTraced()
    {
        Assert.SkipUnless(GitHttpBackendHandler.IsGitAvailable, "git is not installed");

        this.CreateSandbox(nameof(TraceTests), null);
        string served = Path.Combine(this.SandboxPath, "served");
        FileSystemCopy(Fixture("testrepo.git"), Path.Combine(served, "testrepo.git"));
        this.Repository = GitRepository.InitRepository(Path.Combine(this.SandboxPath, "client.git"), true);

        using var daemon = GitDaemon.Start(served);
        using var recorder = new Recorder(ActivitySamplingResult.AllDataAndRecorded);

        using (var remote = GitRemote.CreateAnonymous(this.Repository, daemon.Url("testrepo.git")))
        {
            await remote.ConnectAsync(GitDirection.Fetch);
            remote.Disconnect();
        }

        var connect = Assert.Single(recorder.Stopped, a => a.OperationName == GitTrace.ActivityNames.Connect);
        var connecting = Assert.Single(connect.Events, e => e.Name == GitTrace.EventNames.GitConnect);
        Assert.Equal("127.0.0.1", connecting.Tags.Single(t => t.Key == "server.address").Value);
        Assert.Equal(daemon.Port, connecting.Tags.Single(t => t.Key == "server.port").Value);
        Assert.DoesNotContain(recorder.Stopped, a => a.OperationName == GitTrace.ActivityNames.HttpRequest);
    }
}
