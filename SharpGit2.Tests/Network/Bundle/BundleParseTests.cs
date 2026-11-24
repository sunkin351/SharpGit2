using System.Buffers;
using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Text;

using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.Remote;

namespace SharpGit2.Managed.Tests.Network.Bundle;

/// <summary>
/// Parsing of bundle headers from memory and from files. <see cref="GitBundleParser.Parse"/> borrows a
/// <see cref="Stream"/> and returns a new header, so the tests check that the stream is left open and where it is left.
/// </summary>
public sealed class BundleParseTests : SharpGit2RepositoryTestBase
{
    private const string Sha1A = "a65fedf39aefe402d3bb6e24df4d4f5fe4547750";
    private const string Sha1B = "a4a7dce85cf63874e984719f4fdd239f5145052f";

    private const string Sha256A = "decaff3051968d1f3a2defd3d4a80ced03101555e1fd8913b3544026c0717d4f";
    private const string Sha256B = "a4813ef6708e6011e8187224297e83e4a285f58bf5eabb1db270351388603c95";

    private const string V2Header =
        "# v2 git bundle\n" +
        "-" + Sha1A + " a comment\n" +
        Sha1B + " refs/heads/br2\n" +
        Sha1A + " HEAD\n" +
        "\n";

    private static readonly byte[] PackBytes = "PACK\0\0\0\u0002rest"u8.ToArray();

    public BundleParseTests()
    {
        this.CreateSandbox(nameof(BundleParseTests), null);
    }

    private string TmpBundle => Path.Combine(this.SandboxPath, "parse_tmp.bundle");

    /// <summary>
    /// Parses through a memory stream and a file, asserts they agree, and returns the memory one's header (or
    /// rethrows the memory one's exception, after checking the file's was the same type).
    /// </summary>
    private GitBundleHeader ParseBoth(byte[] data)
    {
        File.WriteAllBytes(this.TmpBundle, data);

        Exception? memoryError = null, fileError = null;
        GitBundleHeader? fromMemory = null, fromFile = null;
        long position = 0;

        using (var memory = new MemoryStream(data))
        {
            try
            {
                fromMemory = GitBundleParser.Parse(memory);
            }
            catch (Exception e)
            {
                memoryError = e;
            }

            // the source is borrowed: still open
            Assert.True(memory.CanRead);
        }

        using (var file = File.OpenRead(this.TmpBundle))
        {
            try
            {
                fromFile = GitBundleParser.Parse(file);
            }
            catch (Exception e)
            {
                fileError = e;
            }

            Assert.True(file.CanRead);
            position = file.Position;
        }

        Assert.Equal(memoryError?.GetType(), fileError?.GetType());

        if (memoryError != null)
        {
            throw memoryError;
        }

        AssertHeadersEqual(fromMemory!, fromFile!);

        // After parsing, the file is positioned at the first byte of the pack.
        if (fromMemory!.UnsupportedReason == null)
        {
            Assert.Equal(fromMemory.PackOffset, position);
        }

        return fromMemory;
    }

    private GitBundleHeader ParseBoth(string data) => this.ParseBoth(Encoding.UTF8.GetBytes(data));

    private static void AssertHeadersEqual(GitBundleHeader a, GitBundleHeader b)
    {
        Assert.Equal(a.Version, b.Version);
        Assert.Equal(a.ObjectIdType, b.ObjectIdType);
        Assert.Equal(a.PackOffset, b.PackOffset);
        Assert.Equal(a.Prerequisites, b.Prerequisites);
        Assert.Equal(a.References.Select(r => (r.Name, r.Oid)), b.References.Select(r => (r.Name, r.Oid)));
        Assert.Equal(a.UnsupportedReason, b.UnsupportedReason);
    }

    // Asserts that the data is rejected as an invalid bundle.
    private void AssertInvalid(string data) => Assert.Throws<GitBundleException>(() => this.ParseBoth(data));

    // Asserts that the data is a bundle this code doesn't support.
    private void AssertUnsupported(string data)
    {
        var header = this.ParseBoth(data);

        Assert.NotNull(header.UnsupportedReason);
        Assert.Equal(3, header.Version);
    }

    private static GitObjectID Sha1(string hex) => GitObjectID.Parse(hex, GitObjectIDType.SHA1);

    [Fact]
    public void V2Sha1()
    {
        var header = this.ParseBoth([.. Encoding.UTF8.GetBytes(V2Header), .. PackBytes]);

        Assert.Equal(2, header.Version);
        Assert.Equal(GitObjectIDType.SHA1, header.ObjectIdType);
        Assert.Equal(V2Header.Length, header.PackOffset);

        // prerequisites are preserved; their comments are not
        Assert.Equal([Sha1(Sha1A)], header.Prerequisites);

        // References keep their names, ids and input order.
        Assert.Equal(2, header.References.Count);
        Assert.Equal("refs/heads/br2", header.References[0].Name);
        Assert.Equal(Sha1(Sha1B), header.References[0].Oid);
        Assert.Equal("HEAD", header.References[1].Name);
        Assert.Null(header.References[1].SymRefTarget);
    }

    [Fact]
    public void V3Sha1()
    {
        var header = this.ParseBoth("# v3 git bundle\n@object-format=sha1\n" + Sha1A + " refs/heads/master\n\n");

        Assert.Equal(3, header.Version);
        Assert.Equal(GitObjectIDType.SHA1, header.ObjectIdType);
        Assert.Single(header.References);
    }

    [Fact]
    public void V3Sha256()
    {
        var header = this.ParseBoth(
            "# v3 git bundle\n@object-format=sha256\n-" + Sha256B + " boundary\n" + Sha256A + " refs/heads/master\n\n");

        Assert.Equal(3, header.Version);
        Assert.Equal(GitObjectIDType.SHA256, header.ObjectIdType);
        Assert.Equal([GitObjectID.Parse(Sha256B, GitObjectIDType.SHA256)], header.Prerequisites);

        var head = Assert.Single(header.References);
        Assert.Equal("refs/heads/master", head.Name);
        Assert.Equal(GitObjectID.Parse(Sha256A, GitObjectIDType.SHA256), head.Oid);
    }

    [Fact]
    public void V2DefaultIsSha1()
    {
        Assert.Equal(GitObjectIDType.SHA1, this.ParseBoth("# v2 git bundle\n" + Sha1A + " refs/heads/master\n\n").ObjectIdType);
    }

    [Fact]
    public void V3DefaultIsSha1()
    {
        Assert.Equal(GitObjectIDType.SHA1, this.ParseBoth("# v3 git bundle\n" + Sha1A + " refs/heads/master\n\n").ObjectIdType);
    }

    [Fact]
    public void EmptyHeader()
    {
        const string data = "# v2 git bundle\n\n";
        var header = this.ParseBoth(data);

        Assert.Empty(header.References);
        Assert.Empty(header.Prerequisites);
        Assert.Equal(data.Length, header.PackOffset);
    }

    [Fact]
    public void LongAndChunkSpanningLines()
    {
        string name = "refs/heads/" + new string('a', 20000);
        string data = $"# v2 git bundle\n{Sha1A} {name}\n\n";

        var header = this.ParseBoth(data);

        Assert.Equal(name, Assert.Single(header.References).Name);
        Assert.Equal(data.Length, header.PackOffset);
    }

    [Fact]
    public void RejectsBadSignature()
    {
        this.AssertInvalid("");
        this.AssertInvalid("PACK\n");
        this.AssertInvalid("# v1 git bundle\n\n");
        this.AssertInvalid("# v4 git bundle\n\n");
        this.AssertInvalid("# v2 git bundle extra\n\n");
        this.AssertInvalid(" # v2 git bundle\n\n");

        // A signature cut off before its newline is a truncated file, not a bundle.
        this.AssertInvalid("# v2 git bundle");
    }

    /// <summary>A stream that produces what a callback writes, counting the reads.</summary>
    private sealed class CallbackStream(Func<int, Memory<byte>, int> read) : Stream
    {
        public int Calls { get; private set; }

        public override int Read(byte[] buffer, int offset, int count) => read(++this.Calls, buffer.AsMemory(offset, count));

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Fact]
    public void BoundsSignatureReads()
    {
        var source = new CallbackStream((calls, buffer) =>
        {
            Assert.True(calls <= 1, "signature read was not bounded");
            buffer.Span.Fill((byte)'x');
            return buffer.Length;
        });

        Assert.Throws<GitBundleException>(() => GitBundleParser.Parse(source));

        // Probing a non-bundle doesn't buffer its whole first line.
        Assert.Equal(1, source.Calls);
    }

    [Fact]
    public void BoundsHeaderLineReads()
    {
        var source = new CallbackStream((calls, buffer) =>
        {
            Assert.True(calls <= 200, "bundle header read was not bounded");
            buffer.Span.Fill((byte)'x');

            if (calls == 1)
            {
                "# v2 git bundle\n"u8.CopyTo(buffer.Span);
            }

            return buffer.Length;
        });

        var e = Assert.Throws<GitBundleException>(() => GitBundleParser.Parse(source));
        Assert.True(source.Calls < 200);
        Assert.Contains("line is too long", e.Message);
    }

    /// <summary>A backend whose header reads fail.</summary>
    private sealed class FailingBackend : IGitObjectDatabaseBackend
    {
        public GitObjectDatabase Database { get; set; } = null!;
        public GitOdbBackendSupportedOperations SupportedOperations => GitOdbBackendSupportedOperations.ReadHeader;

        public bool TryReadHeader(in GitObjectID id, out long size, out GitObjectType type) =>
            throw new GitObjectDatabaseException("injected object database failure");

        public bool TryRead(in GitObjectID id, IBufferWriter<byte> destination, out GitObjectType type) { type = default; return false; }
        public GitOdbPrefixResult TryReadPrefix(in GitObjectID prefixId, ushort prefixLength, out GitObjectID foundId, IBufferWriter<byte> destination, out GitObjectType type) => throw new NotSupportedException();
        public GitOdbPrefixResult TryReadHeaderPrefix(in GitObjectID prefixId, ushort prefixLength, out GitObjectID foundId, out long size, out GitObjectType type) => throw new NotSupportedException();
        public bool TryReadStream(in GitObjectID id, out GitObjectType type, out long size, [NotNullWhen(true)] out Stream? stream) => throw new NotSupportedException();
        public void Write(in GitObjectID id, ReadOnlySpan<byte> objectData, GitObjectType type) => throw new NotSupportedException();
        public GitOdbStream WriteStream(long sizeHint, GitObjectType type) => throw new NotSupportedException();
        public bool Exists(in GitObjectID id) => throw new NotSupportedException();
        public GitOdbPrefixResult ExistsPrefix(in GitObjectID prefixId, ushort prefixLength, out GitObjectID foundId) => throw new NotSupportedException();
        public void Refresh() { }
        public IGitObjectDatabaseWritePack WritePack(GitObjectDatabase objectDatabase, GitIndexerProgressCallback? progressCallback) => throw new NotSupportedException();
        public void WriteMultiPackIndex() => throw new NotSupportedException();
        public bool Freshen(in GitObjectID id) => false;
        public IEnumerator<GitObjectID> GetEnumerator() => Enumerable.Empty<GitObjectID>().GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();
        public void Dispose() { }
    }

    [Fact]
    public void PrerequisiteCheckPropagatesOdbErrors()
    {
        var header = GitBundleParser.Parse(new MemoryStream(Encoding.UTF8.GetBytes("# v2 git bundle\n-" + Sha1A + "\n\n")));

        using var repo = GitRepository.InitRepository(Path.Combine(this.SandboxPath, "prereq.git"), true);
        repo.ObjectDatabase.AddBackend(new FailingBackend(), 100);

        var e = Assert.Throws<GitObjectDatabaseException>(() => GitBundleParser.CheckPrerequisites(header, repo));
        Assert.Equal("injected object database failure", e.Message);
    }

    [Fact]
    public void RejectsMissingSeparator() => this.AssertInvalid("# v2 git bundle\n" + Sha1A + " refs/heads/master\n");

    [Fact]
    public void RejectsMalformedOid()
    {
        this.AssertInvalid("# v2 git bundle\nnotanoid refs/heads/master\n\n");
        this.AssertInvalid("# v2 git bundle\nzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzz refs/heads/master\n\n");
        this.AssertInvalid("# v2 git bundle\n-notanoid\n\n");

        // A SHA-256 id appears in a bundle that didn't declare SHA-256.
        this.AssertInvalid("# v2 git bundle\n" + Sha256A + " refs/heads/master\n\n");
    }

    [Fact]
    public void RejectsBadRefNames()
    {
        this.AssertInvalid("# v2 git bundle\n" + Sha1A + "\n\n");
        this.AssertInvalid("# v2 git bundle\n" + Sha1A + " \n\n");
        this.AssertInvalid("# v2 git bundle\n" + Sha1A + " refs/heads/\n\n");
        this.AssertInvalid("# v2 git bundle\n" + Sha1A + " refs/heads/a..b\n\n");
        this.AssertInvalid("# v2 git bundle\n" + Sha1A + " refs/heads/a b\n\n");
    }

    // Here by the reference name's validation, not a NUL check (see
    // GitBundleParser's remarks)
    [Fact]
    public void RejectsEmbeddedNul() => this.AssertInvalid("# v2 git bundle\n" + Sha1A + " refs/heads/mas\0ter\n\n");

    [Fact]
    public void RejectsEmbeddedCarriageReturn()
    {
        this.AssertInvalid("# v2 git bundle\r\n\r\n");
        this.AssertInvalid("# v2 git bundle\n" + Sha1A + " refs/heads/master\r\n\n");
    }

    [Fact]
    public void RejectsCapabilitiesInV2() => this.AssertInvalid("# v2 git bundle\n@object-format=sha1\n\n");

    [Fact]
    public void RejectsMalformedCapabilities()
    {
        this.AssertInvalid("# v3 git bundle\n@\n\n");
        this.AssertInvalid("# v3 git bundle\n@=sha1\n\n");
        this.AssertInvalid("# v3 git bundle\n@object-format\n\n");
        this.AssertInvalid("# v3 git bundle\n@object-format=\n\n");

        // conflicting declarations
        this.AssertInvalid("# v3 git bundle\n@object-format=sha1\n@object-format=sha256\n\n");
        this.AssertInvalid("# v3 git bundle\n@object-format=sha1\n@object-format=sha1\n\n");

        // a capability that follows a reference
        this.AssertInvalid("# v3 git bundle\n" + Sha1A + " refs/heads/master\n@object-format=sha1\n\n");
    }

    [Fact]
    public void RejectsUnknownCapability()
    {
        this.AssertUnsupported("# v3 git bundle\n@nonsense\n" + Sha1A + " refs/heads/master\n\n");
        this.AssertUnsupported("# v3 git bundle\n@nonsense=1\n" + Sha1A + " refs/heads/master\n\n");
    }

    [Fact]
    public void RejectsFilter() => this.AssertUnsupported("# v3 git bundle\n@filter=blob:none\n" + Sha1A + " refs/heads/master\n\n");

    [Fact]
    public void RejectsUnknownObjectFormat() => this.AssertUnsupported("# v3 git bundle\n@object-format=sha512\n\n");

    // So that transport probing doesn't select it
    [Fact]
    public void MalformedWinsOverUnsupported() => this.AssertInvalid("# v3 git bundle\n@filter=blob:none\nnotanoid HEAD\n\n");

    [Fact]
    public void RejectsPrerequisiteAfterRef() => this.AssertInvalid("# v2 git bundle\n" + Sha1A + " refs/heads/master\n-" + Sha1B + "\n\n");

    /// <summary>A stream whose reads fail.</summary>
    private sealed class FailingStream : Stream
    {
        public override int Read(byte[] buffer, int offset, int count) => throw new IOException("failed to read bundle");

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    // An operational failure, not a format miss
    [Fact]
    public void PropagatesReadErrors()
    {
        Assert.Throws<IOException>(() => GitBundleParser.Parse(new FailingStream()));
    }

    [Fact]
    public void ParsesFixtureFiles()
    {
        using (var file = File.OpenRead(Fixture("bundle/testrepo.bundle")))
        {
            var header = GitBundleParser.Parse(file);

            Assert.Equal(2, header.Version);
            Assert.Equal(GitObjectIDType.SHA1, header.ObjectIdType);
            Assert.Empty(header.Prerequisites);

            // HEAD is written last and keeps its place in header order.
            Assert.Equal("HEAD", header.References[^1].Name);
        }

        using (var file = File.OpenRead(Fixture("bundle/incremental.bundle")))
        {
            var header = GitBundleParser.Parse(file);

            Assert.Single(header.Prerequisites);
            Assert.Single(header.References);
        }

        using (var file = File.OpenRead(Fixture("bundle/testrepo_256.bundle")))
        {
            var header = GitBundleParser.Parse(file);

            Assert.Equal(3, header.Version);
            Assert.Equal(GitObjectIDType.SHA256, header.ObjectIdType);
        }
    }

    // Each parse is its own header
    [Fact]
    public void ReparseReleasesPreviousResult()
    {
        var first = GitBundleParser.Parse(new MemoryStream(Encoding.UTF8.GetBytes(V2Header)));
        var second = GitBundleParser.Parse(new MemoryStream(Encoding.UTF8.GetBytes("# v2 git bundle\n" + Sha1B + " refs/heads/only\n\n")));

        Assert.Equal(2, first.References.Count);
        Assert.Single(first.Prerequisites);

        Assert.Equal("refs/heads/only", Assert.Single(second.References).Name);
        Assert.Empty(second.Prerequisites);
    }

    [Fact(Skip = "Tests git_bundle_parser_dispose; the managed parser returns a header and keeps nothing to dispose")]
    public void DisposeIsIdempotent()
    {
    }

    // The stream stays open and the caller's, whatever the parse
    // returns
    [Fact]
    public void ReleasesSourceOnEveryOutcome()
    {
        File.WriteAllText(this.TmpBundle, V2Header);

        using (var file = File.OpenRead(this.TmpBundle))
        {
            Assert.Equal(2, GitBundleParser.Parse(file).Version);
            Assert.True(file.CanRead);
        }

        File.WriteAllText(this.TmpBundle, "# v3 git bundle\n@filter=blob:none\n" + Sha1A + " refs/heads/master\n\n");

        using (var file = File.OpenRead(this.TmpBundle))
        {
            Assert.NotNull(GitBundleParser.Parse(file).UnsupportedReason);
            Assert.True(file.CanRead);
        }

        File.WriteAllText(this.TmpBundle, "not a bundle\n");

        using (var file = File.OpenRead(this.TmpBundle))
        {
            Assert.Throws<GitBundleException>(() => GitBundleParser.Parse(file));
            Assert.True(file.CanRead);
        }
    }
}
