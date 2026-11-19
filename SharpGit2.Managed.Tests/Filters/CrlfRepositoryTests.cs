using System.Buffers;

using SharpGit2.Managed.Filter;

namespace SharpGit2.Managed.Tests.Filters;

/// <summary>
/// Tests of CRLF conversion in a repository.
/// </summary>
public class CrlfRepositoryTests : SharpGit2RepositoryTestBase
{
    private const string CrlfFilterName = "crlf";

    private const string SafeCrlfConfigName = "core.safecrlf";

    public CrlfRepositoryTests()
    {
        this.CreateSandbox(nameof(CrlfRepositoryTests), null);

        this.InitSandbox("crlf");

        File.WriteAllText(
            Path.Combine(this.SandboxPath, ".gitattributes"),
            "*.txt text\n*.bin binary\n*.crlf text eol=crlf\n*.lf text eol=lf\n");

        this.Repository.Config.Set("core.autocrlf", true);
    }

    [Fact]
    public void CrlfToWorktree()
    {
        var filterList = new GitFilterList(this.Repository!, GitFilterMode.ToWorktree, GitFilterFlags.Default);

        Assert.True(GitFilterRegistry.TryLookup(CrlfFilterName, out var filter));
        Assert.NotNull(filter);

        filterList.Add(CrlfFilterName, filter, null);

        var buffer = new ArrayBufferWriter<byte>();

        filterList.ApplyToBuffer("Some text\nRight here\n"u8, buffer);

        Assert.True("Some text\r\nRight here\r\n"u8.SequenceEqual(buffer.WrittenSpan));
    }

    [Fact]
    public void CrlfToOdb()
    {
        var filterList = new GitFilterList(this.Repository!, GitFilterMode.ToODB, GitFilterFlags.Default);

        Assert.True(GitFilterRegistry.TryLookup(CrlfFilterName, out var filter));
        Assert.NotNull(filter);

        filterList.Add(CrlfFilterName, filter, null);

        var buffer = new ArrayBufferWriter<byte>();

        filterList.ApplyToBuffer("Some text\r\nRight here\r\n"u8, buffer);

        Assert.True("Some text\nRight here\n"u8.SequenceEqual(buffer.WrittenSpan));
    }

    [Fact]
    public void WithSafeCrlf()
    {
        this.Repository!.Config.Set(SafeCrlfConfigName, true);

        var filterList = new GitFilterList(this.Repository!, GitFilterMode.ToODB, GitFilterFlags.Default);

        Assert.True(GitFilterRegistry.TryLookup(CrlfFilterName, out var filter));
        Assert.NotNull(filter);

        filterList.Add(CrlfFilterName, filter, null);

        var buffer = new ArrayBufferWriter<byte>();

        //  Normalized \r\n succeeds with safecrlf
        filterList.ApplyToBuffer("Normal\r\nCRLF\r\nline-endings.\r\n"u8, buffer);

        Assert.True(buffer.WrittenSpan.SequenceEqual("Normal\nCRLF\nline-endings.\n"u8));

        buffer.ResetWrittenCount();

        //  Mix of line endings fails with safecrlf
        Assert.ThrowsAny<GitException>(() =>
            filterList.ApplyToBuffer("Mixed\nup\r\nLF\nand\r\nCRLF\nline-endings.\r\n"u8, buffer));
        Assert.Equal(0, buffer.WrittenCount);

        // Normalized \n fails with autocrlf=true when safecrlf=true
        Assert.ThrowsAny<GitException>(() =>
            filterList.ApplyToBuffer("Normal\nLF\nonly\nline-endings.\n"u8, buffer));
        Assert.Equal(0, buffer.WrittenCount);

        // A string with \r but no \r\n doesn't fail with safecrlf
        filterList.ApplyToBuffer("Normal\nCR only\rand some more\nline-endings.\n"u8, buffer);
        Assert.True(buffer.WrittenSpan.SequenceEqual("Normal\nCR only\rand some more\nline-endings.\n"u8));
    }

    [Fact]
    public void WithSafeCrlfAndUnsafeAllowed()
    {
        this.Repository!.Config.Set(SafeCrlfConfigName, true);

        var filterList = new GitFilterList(this.Repository!, GitFilterMode.ToODB, GitFilterFlags.AllowUnsafe);

        Assert.True(GitFilterRegistry.TryLookup(CrlfFilterName, out var filter));
        Assert.NotNull(filter);

        filterList.Add(CrlfFilterName, filter, null);

        var buffer = new ArrayBufferWriter<byte>();

        //  Normalized \r\n succeeds with safecrlf
        filterList.ApplyToBuffer("Normal\r\nCRLF\r\nline-endings.\r\n"u8, buffer);
        Assert.True(buffer.WrittenSpan.SequenceEqual("Normal\nCRLF\nline-endings.\n"u8));

        buffer.ResetWrittenCount();

        //  Mix of line endings fails with safecrlf
        filterList.ApplyToBuffer("Mixed\nup\r\nLF\nand\r\nCRLF\nline-endings.\r\n"u8, buffer);
        Assert.True(buffer.WrittenSpan.SequenceEqual("Mixed\nup\nLF\nand\nCRLF\nline-endings.\n"u8));

        buffer.ResetWrittenCount();

        // Normalized \n fails with autocrlf=true when safecrlf=true
        filterList.ApplyToBuffer("Normal\nLF\nonly\nline-endings.\n"u8, buffer);
        Assert.True(buffer.WrittenSpan.SequenceEqual("Normal\nLF\nonly\nline-endings.\n"u8));
    }

    [Fact]
    public void NoSafeCrlf()
    {
        var filterList = new GitFilterList(this.Repository!, GitFilterMode.ToODB, GitFilterFlags.AllowUnsafe);

        Assert.True(GitFilterRegistry.TryLookup(CrlfFilterName, out var filter));
        Assert.NotNull(filter);

        filterList.Add(CrlfFilterName, filter, null);

        var buffer = new ArrayBufferWriter<byte>();

        // Normalized \r\n succeeds with safecrlf
        filterList.ApplyToBuffer("Normal\r\nCRLF\r\nline-endings.\r\n"u8, buffer);
        Assert.True(buffer.WrittenSpan.SequenceEqual("Normal\nCRLF\nline-endings.\n"u8));

        buffer.ResetWrittenCount();

        // Mix of line endings fails with safecrlf
        filterList.ApplyToBuffer("Mixed\nup\r\nLF\nand\r\nCRLF\nline-endings.\r\n"u8, buffer);
        Assert.True(buffer.WrittenSpan.SequenceEqual("Mixed\nup\nLF\nand\nCRLF\nline-endings.\n"u8));

        buffer.ResetWrittenCount();

        // Normalized \n fails with safecrlf
        filterList.ApplyToBuffer("Normal\nLF\nonly\nline-endings.\n"u8, buffer);
        Assert.True(buffer.WrittenSpan.SequenceEqual("Normal\nLF\nonly\nline-endings.\n"u8));
    }

    [Fact]
    public void SafeCrlfWarn()
    {
        this.Repository!.Config.Set(SafeCrlfConfigName, "warn");

        var filterList = new GitFilterList(this.Repository!, GitFilterMode.ToODB, GitFilterFlags.AllowUnsafe);

        Assert.True(GitFilterRegistry.TryLookup(CrlfFilterName, out var filter));
        Assert.NotNull(filter);

        filterList.Add(CrlfFilterName, filter, null);

        var buffer = new ArrayBufferWriter<byte>();

        //  Normalized \r\n succeeds with safecrlf=warn
        filterList.ApplyToBuffer("Normal\r\nCRLF\r\nline-endings.\r\n"u8, buffer);
        Assert.True(buffer.WrittenSpan.SequenceEqual("Normal\nCRLF\nline-endings.\n"u8));

        buffer.ResetWrittenCount();

        //  Mix of line endings fails with safecrlf=warn
        filterList.ApplyToBuffer("Mixed\nup\r\nLF\nand\r\nCRLF\nline-endings.\r\n"u8, buffer);
        Assert.True(buffer.WrittenSpan.SequenceEqual("Mixed\nup\nLF\nand\nCRLF\nline-endings.\n"u8));

        buffer.ResetWrittenCount();

        // Normalized \n is reversible, so it doesn't fail with safecrlf=warn
        filterList.ApplyToBuffer("Normal\nLF\nonly\nline-endings.\n"u8, buffer);
        Assert.True(buffer.WrittenSpan.SequenceEqual("Normal\nLF\nonly\nline-endings.\n"u8));
    }
}