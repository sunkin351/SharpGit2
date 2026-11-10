using System.Net;
using System.Net.Http.Headers;
using System.Text;

using SharpGit2.Managed.Remote;
using SharpGit2.Managed.Remote.Push;
using SharpGit2.Managed.Remote.Transport;
using SharpGit2.Managed.Tests.Network.Http;
using SharpGit2.Managed.Tests.Network.Remote;

namespace SharpGit2.Managed.Tests.Network.Push;

/// <summary>
/// The online push tests over smart HTTP, against an in-process <c>git http-backend</c>
/// (see <see cref="GitHttpBackendHandler"/>).
/// </summary>
public class HttpPushTests : PushTestsBase
{
    private const string PushOptionsHook = """
        #!/bin/sh
        # Writes the push options to a file, like the hook native's CI uses for GITTEST_PUSH_OPTIONS
        : > push-options-result
        i=0
        while [ "$i" -lt "${GIT_PUSH_OPTION_COUNT:-0}" ]; do
            eval "printf '%s' \"\$GIT_PUSH_OPTION_$i\"" >> push-options-result
            i=$((i + 1))
        done
        """;

    private GitHttpBackendHandler handler = null!;
    private string targetPath = null!;
    private Func<GitCredentialRequest, GitCredential?>? credentials;

    protected override void SkipIfUnavailable()
    {
        Assert.SkipUnless(GitHttpBackendHandler.IsGitAvailable, "git is not installed");
    }

    protected override string PrepareRemote()
    {
        this.targetPath = Path.Combine(this.SandboxRoot, "target.git");
        GitRepository.InitRepository(this.targetPath, true).Dispose();

        this.handler = new GitHttpBackendHandler(this.SandboxRoot);

        // Anonymous pushes are refused unless receive-pack is enabled explicitly
        this.handler.GitConfig["http.receivepack"] = "true";
        this.handler.GitConfig["receive.advertisePushOptions"] = "true";

        if (!OperatingSystem.IsWindows())
        {
            string hook = Path.Combine(this.targetPath, "hooks", "post-receive");
            Directory.CreateDirectory(Path.GetDirectoryName(hook)!);
            File.WriteAllText(hook, PushOptionsHook.ReplaceLineEndings("\n") + "\n");
            File.SetUnixFileMode(hook, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        return "http://git.test/target.git";
    }

    protected override RemoteCallbacks CreateCallbacks()
    {
        return new RemoteCallbacks
        {
            transport = (remote, _) => new GitSmartTransport(remote, owner => new GitSmartHttpSubTransport(owner, _ => this.handler), true),
            credentials = request => this.credentials?.Invoke(request)
        };
    }

    protected override bool RecordsPushOptions => !OperatingSystem.IsWindows();

    protected override string ReadPushOptions()
    {
        return File.ReadAllText(Path.Combine(this.targetPath, "push-options-result"), Encoding.UTF8);
    }

    private static bool IsReceivePack(HttpRequestMessage request) => request.RequestUri!.ToString().Contains("git-receive-pack");

    [Fact]
    public async Task PushAsksForCredentials()
    {
        // receive-pack behind Basic authentication: the push asks for credentials.
        await this.Setup();

        string expected = GitHttpBackendHandler.BasicAuthorization("pusher", "secret");
        this.handler.Intercept = request => IsReceivePack(request) && request.Headers.Authorization?.ToString() != expected
            ? GitHttpBackendHandler.Unauthorized("Basic realm=\"git\"")
            : null;

        var requests = new List<GitCredentialRequest>();
        this.credentials = request =>
        {
            requests.Add(request);
            return new GitUserPassCredential("pusher", "secret");
        };

        await this.DoPush(["refs/heads/b1:refs/heads/b1"], [("refs/heads/b1", true)], [("refs/heads/b1", OidB1)]);

        // Asked once: the advertisement and the push itself use the same credential
        var request = Assert.Single(requests);
        Assert.Equal(GitCredentialType.UserPassPlaintext, request.AllowedTypes & GitCredentialType.UserPassPlaintext);
    }

    /// <summary>
    /// Answers the push itself (the POST) with <paramref name="body"/> instead of git.
    /// </summary>
    private void AnswerPushWith(byte[] body)
    {
        this.handler.Intercept = request =>
        {
            if (request.Method != HttpMethod.Post || !IsReceivePack(request))
            {
                return null;
            }

            var content = new ByteArrayContent(body);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/x-git-receive-pack-result");

            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        };
    }

    private static byte[] PacketLine(string data) => Encoding.ASCII.GetBytes($"{data.Length + 4:x4}{data}");

    [Fact]
    public async Task ReportSplitAcrossSideBandPackets()
    {
        // A report line that continues in the next side-band packet: "ok refs/heads/b1" is split after "refs/he".
        await this.Setup();

        this.AnswerPushWith([
            .. PacketLine("\u0001000eunpack ok\n0015ok refs/he"),
            .. PacketLine("\u0001ads/b1\n0000"),
            .. "0000"u8
        ]);

        await this.remote!.PushAsync(["refs/heads/b1:refs/heads/b1"], new GitPushOptions { Callbacks = this.CreateCallbacks() });

        var status = Assert.Single(this.remote.LastPush!.Status);
        Assert.Equal(new GitPushStatus("refs/heads/b1", null), status);
        Assert.Equal(OidB1, this.Repository!.References.NameToId("refs/remotes/test/b1"));
    }

    [Fact]
    public async Task UnpackFailureFailsThePush()
    {
        await this.Setup();

        this.AnswerPushWith([
            .. PacketLine("\u0001001dunpack index-pack failed\n0024ng refs/heads/b1 unpacker error\n0000"),
            .. "0000"u8
        ]);

        var statuses = new List<(string, string?)>();
        var callbacks = this.CreateCallbacks();
        callbacks.pushUpdateReference = (reference, message) => statuses.Add((reference, message));

        var error = await Assert.ThrowsAsync<GitNetException>(() =>
            this.remote!.PushAsync(["refs/heads/b1:refs/heads/b1"], new GitPushOptions { Callbacks = callbacks }));

        Assert.Equal("unpacking the sent packfile failed on the remote", error.Message);

        // The per-reference results are still reported, and nothing is updated locally.
        Assert.Equal([("refs/heads/b1", "unpacker error")], statuses);
        Assert.False(this.Repository!.References.TryLookup("refs/remotes/test/b1", out _));
    }

    [Fact]
    public async Task RejectedUpdateIsReportedWithoutThrowing()
    {
        await this.Setup();

        this.AnswerPushWith([
            .. PacketLine("\u0001000eunpack ok\n0026ng refs/heads/b1 pre-receive hook\n0000"),
            .. "0000"u8
        ]);

        await this.DoPush(["refs/heads/b1:refs/heads/b1"], [("refs/heads/b1", false)], []);
    }
}
