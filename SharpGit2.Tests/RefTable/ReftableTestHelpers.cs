using System.Buffers.Binary;
using System.Diagnostics;

using SharpGit2.Managed.ReferenceDB.RefTable;

namespace SharpGit2.Managed.Tests.RefTable;

internal static class ReftableTestHelpers
{
    public static GitObjectID Id(byte fill, GitObjectIDType type = GitObjectIDType.SHA1)
    {
        Span<byte> bytes = stackalloc byte[type.HashSize];
        bytes.Fill(fill);
        return new GitObjectID(type, bytes);
    }

    public static GitObjectID Id(int value, GitObjectIDType type = GitObjectIDType.SHA1)
    {
        Span<byte> bytes = stackalloc byte[type.HashSize];
        bytes.Clear();
        BinaryPrimitives.WriteInt32BigEndian(bytes, value);
        bytes[^1] = (byte)value;
        return new GitObjectID(type, bytes);
    }

    public static ReftableRefRecord Ref(string name, ulong updateIndex, GitObjectID value) => new()
    {
        RefName = name,
        UpdateIndex = updateIndex,
        Kind = ReftableRefValueType.Val1,
        Value = value,
    };

    public static ReftableRefRecord Deletion(string name, ulong updateIndex) => new()
    {
        RefName = name,
        UpdateIndex = updateIndex,
        Kind = ReftableRefValueType.Deletion,
    };

    public static ReftableLogRecord Log(string name, ulong updateIndex, GitObjectID oldId, GitObjectID newId, string message = "message") => new()
    {
        RefName = name,
        UpdateIndex = updateIndex,
        Kind = ReftableLogValueType.Update,
        OldId = oldId,
        NewId = newId,
        Name = "Some Name",
        Email = "someone@example.com",
        Time = 1_700_000_000 + updateIndex,
        TimeZoneOffset = 100,
        Message = message,
    };

    /// <summary>Writes a table into memory and opens it.</summary>
    public static ReftableTable WriteTable(Action<ReftableWriter> write, GitObjectIDType idType = GitObjectIDType.SHA1,
        ReftableWriteOptions? options = null, string name = "test.ref") => WriteTable(write, out _, idType, options, name);

    public static ReftableTable WriteTable(Action<ReftableWriter> write, out ReftableStats stats, GitObjectIDType idType = GitObjectIDType.SHA1,
        ReftableWriteOptions? options = null, string name = "test.ref")
    {
        using var stream = new MemoryStream();
        var writer = new ReftableWriter(stream, idType, options);

        write(writer);
        writer.Close();
        stats = writer.Stats;

        return new ReftableTable(stream.ToArray(), name);
    }

    public static (int ExitCode, string Output, string Error) RunGit(string workingDirectory, params string[] arguments) =>
        RunGitWithEnvironment(workingDirectory, null, arguments);

    public static (int ExitCode, string Output, string Error) RunGitWithEnvironment(string workingDirectory,
        IReadOnlyDictionary<string, string>? environment, params string[] arguments)
    {
        var info = new ProcessStartInfo("git")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };

        foreach (string argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        // Keep the user's and the system's configuration out
        info.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        info.Environment["GIT_CONFIG_GLOBAL"] = "/dev/null";
        info.Environment["GIT_AUTHOR_NAME"] = "A U Thor";
        info.Environment["GIT_AUTHOR_EMAIL"] = "author@example.com";
        info.Environment["GIT_COMMITTER_NAME"] = "C O Mitter";
        info.Environment["GIT_COMMITTER_EMAIL"] = "committer@example.com";

        foreach (var (name, value) in environment ?? new Dictionary<string, string>())
        {
            info.Environment[name] = value;
        }

        using var process = Process.Start(info)!;
        var output = process.StandardOutput.ReadToEndAsync();
        string error = process.StandardError.ReadToEnd();

        process.WaitForExit();
        return (process.ExitCode, output.Result, error);
    }

    public static string Git(string workingDirectory, params string[] arguments)
    {
        var (exitCode, output, error) = RunGit(workingDirectory, arguments);
        Assert.True(exitCode == 0, $"git {string.Join(' ', arguments)} failed: {error}");
        return output;
    }
}

/// <summary>A scratch directory per test, deleted afterwards.</summary>
public abstract class ReftableDirectoryTestBase : IDisposable
{
    protected ReftableDirectoryTestBase()
    {
        this.Directory = Path.Combine(SharpGit2RepositoryTestBase.TemporaryDirectory, "reftable-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(this.Directory);
    }

    protected string Directory { get; }

    /// <summary>Releases what the test holds before its directory is deleted.</summary>
    protected virtual void DisposeResources()
    {
    }

    public void Dispose()
    {
        this.DisposeResources();

        try
        {
            System.IO.Directory.Delete(this.Directory, true);
        }
        catch (DirectoryNotFoundException)
        {
        }

        GC.SuppressFinalize(this);
    }
}
