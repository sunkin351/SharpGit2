using System.Diagnostics;
using System.Text;

using SharpGit2.Managed.ReferenceDB.RefTable;

using static SharpGit2.Managed.Tests.RefTable.ReftableTestHelpers;

namespace SharpGit2.Managed.Tests.RefTable;

/// <summary>
/// Tables written by the git CLI are read here, and git reads the tables written here.
/// </summary>
public class ReftableGitInteropTests : ReftableDirectoryTestBase
{
    private string InitRepository(GitObjectIDType idType = GitObjectIDType.SHA1)
    {
        string repository = Path.Combine(this.Directory, "repo");

        Git(this.Directory, "init", "-q", "--ref-format=reftable", $"--object-format={(idType == GitObjectIDType.SHA1 ? "sha1" : "sha256")}",
            "-b", "main", repository);
        Git(repository, "commit", "-q", "--allow-empty", "-m", "first");
        Git(repository, "commit", "-q", "--allow-empty", "-m", "second");
        Git(repository, "tag", "-a", "v1", "-m", "a tag");
        Git(repository, "branch", "side", "HEAD~1");

        return repository;
    }

    private static string ReftableDirectory(string repository) => Path.Combine(repository, ".git", "reftable");

    private static GitObjectID ParseId(string hex, GitObjectIDType idType) => GitObjectID.Parse(hex.Trim(), idType);

    /// <summary>"refname objectname" of every ref but HEAD, as git lists them.</summary>
    private static List<string> GitRefs(string repository) =>
        [.. Git(repository, "for-each-ref", "--format=%(refname) %(objectname)").Split('\n', StringSplitOptions.RemoveEmptyEntries)];

    private static List<string> OurRefs(ReftableStack stack)
    {
        using var iterator = stack.CreateRefIterator();
        iterator.SeekRef("");

        return [.. iterator.EnumerateRefs()
            .Where(r => r.Kind is ReftableRefValueType.Val1 or ReftableRefValueType.Val2 && r.RefName.StartsWith("refs/", StringComparison.Ordinal))
            .Select(r => $"{r.RefName} {r.Value}")];
    }

    [Theory]
    [InlineData(GitObjectIDType.SHA1)]
    [InlineData(GitObjectIDType.SHA256)]
    public void GitWrittenStackIsReadable(GitObjectIDType idType)
    {
        string repository = this.InitRepository(idType);
        using var stack = ReftableStack.Open(ReftableDirectory(repository), new ReftableStackOptions { IdType = idType, SuppressDeletions = true });

        Assert.Equal(GitRefs(repository), OurRefs(stack));

        Assert.True(stack.TryReadRef("HEAD", out var head));
        Assert.Equal(ReftableRefValueType.SymRef, head.Kind);
        Assert.Equal("refs/heads/main", head.SymbolicTarget);

        // The annotated tag carries its peeled commit
        Assert.True(stack.TryReadRef("refs/tags/v1", out var tag));
        Assert.Equal(ReftableRefValueType.Val2, tag.Kind);
        Assert.Equal(ParseId(Git(repository, "rev-parse", "v1^{commit}"), idType), tag.TargetValue);

        // Reflogs, newest first
        using var logs = stack.CreateLogIterator();
        logs.SeekLog("refs/heads/main");

        var entries = logs.EnumerateLogs().TakeWhile(l => l.RefName == "refs/heads/main").ToList();
        var gitEntries = Git(repository, "reflog", "show", "--format=%H %gs", "refs/heads/main").Split('\n', StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(gitEntries, entries.Select(l => $"{l.NewId} {l.Message!.TrimEnd('\n')}"));
        Assert.Equal("C O Mitter", entries[0].Name);
        Assert.Equal("committer@example.com", entries[0].Email);
    }

    [Fact]
    public void LargeGitStackIsReadable()
    {
        string repository = this.InitRepository();
        string head = Git(repository, "rev-parse", "HEAD").Trim();
        var commands = new StringBuilder();

        for (int i = 0; i < 3000; i++)
        {
            commands.Append($"create refs/heads/many/branch{i:D4} {head}\n");
        }

        var info = new ProcessStartInfo("git", ["update-ref", "--stdin"])
        {
            WorkingDirectory = repository,
            RedirectStandardInput = true,
        };

        using (var process = Process.Start(info)!)
        {
            process.StandardInput.Write(commands.ToString());
            process.StandardInput.Close();
            process.WaitForExit();
            Assert.Equal(0, process.ExitCode);
        }

        // One table with an index and an object index
        Git(repository, "pack-refs", "--all");

        using var stack = ReftableStack.Open(ReftableDirectory(repository), new ReftableStackOptions { SuppressDeletions = true });
        var table = Assert.Single(stack.Tables);

        Assert.NotEqual(0, table.RefOffsets.IndexOffset);
        Assert.True(table.ObjOffsets.IsPresent);
        Assert.Equal(GitRefs(repository), OurRefs(stack));

        foreach (int i in new[] { 0, 1234, 2999 })
        {
            Assert.True(stack.TryReadRef($"refs/heads/many/branch{i:D4}", out var reference));
            Assert.Equal(head, reference.Value.ToString());
        }

        using var pointingIterator = table.RefsFor(ParseId(head, GitObjectIDType.SHA1));
        var pointing = pointingIterator.EnumerateRefs().Select(r => r.RefName).ToList();
        // The branches, main, and the tag through its peeled value
        Assert.Equal(3002, pointing.Count);
    }

    [Theory]
    [InlineData(GitObjectIDType.SHA1)]
    [InlineData(GitObjectIDType.SHA256)]
    public void OurTablesAreReadableByGit(GitObjectIDType idType)
    {
        string repository = this.InitRepository(idType);
        var first = ParseId(Git(repository, "rev-parse", "HEAD~1"), idType);
        var second = ParseId(Git(repository, "rev-parse", "HEAD"), idType);

        using (var stack = ReftableStack.Open(ReftableDirectory(repository), new ReftableStackOptions { IdType = idType }))
        {
            stack.Add(writer =>
            {
                ulong index = stack.NextUpdateIndex;

                writer.SetLimits(index, index);
                writer.AddRefs(
                [
                    Ref("refs/heads/ours", index, second),
                    Deletion("refs/heads/side", index),
                    new ReftableRefRecord { RefName = "refs/heads/symbolic", UpdateIndex = index, Kind = ReftableRefValueType.SymRef, SymbolicTarget = "refs/heads/ours" },
                ]);
                writer.AddLogs(
                [
                    new ReftableLogRecord
                    {
                        RefName = "refs/heads/ours", UpdateIndex = index, Kind = ReftableLogValueType.Update,
                        OldId = new GitObjectID(idType), NewId = first, Name = "Some One", Email = "some@one.example",
                        Time = 1_700_000_000, TimeZoneOffset = -130, Message = "branch: Created from HEAD~1",
                    },
                    new ReftableLogRecord
                    {
                        RefName = "refs/heads/ours", UpdateIndex = index - 1, Kind = ReftableLogValueType.Update,
                        OldId = first, NewId = second, Name = "Some One", Email = "some@one.example",
                        Time = 1_700_000_100, TimeZoneOffset = 200, Message = "moved",
                    },
                ]);
            });
        }

        Assert.Equal(second.ToString(), Git(repository, "rev-parse", "refs/heads/ours").Trim());
        Assert.Equal("refs/heads/ours", Git(repository, "symbolic-ref", "refs/heads/symbolic").Trim());
        Assert.NotEqual(0, RunGit(repository, "rev-parse", "--verify", "-q", "refs/heads/side").ExitCode);

        string reflog = Git(repository, "reflog", "show", "--format=%H %gs %gn <%ge>", "refs/heads/ours");
        Assert.Equal([$"{first} branch: Created from HEAD~1 Some One <some@one.example>", $"{second} moved Some One <some@one.example>"],
            reflog.Split('\n', StringSplitOptions.RemoveEmptyEntries));

        Assert.Equal(0, RunGit(repository, "refs", "verify").ExitCode);

        // git keeps going on top of our table, and compacts it (the symbolic ref goes, as only direct refs are compared)
        Git(repository, "update-ref", "refs/heads/after", "HEAD");
        Git(repository, "symbolic-ref", "--delete", "refs/heads/symbolic");
        Git(repository, "pack-refs", "--all");

        using var reopened = ReftableStack.Open(ReftableDirectory(repository), new ReftableStackOptions { IdType = idType, SuppressDeletions = true });

        Assert.Single(reopened.Tables);
        Assert.Equal(GitRefs(repository), OurRefs(reopened));
    }

    [Fact]
    public void GitReadsOurIndexedTables()
    {
        string repository = this.InitRepository();
        var first = ParseId(Git(repository, "rev-parse", "HEAD~1"), GitObjectIDType.SHA1);
        var second = ParseId(Git(repository, "rev-parse", "HEAD"), GitObjectIDType.SHA1);
        var existing = GitRefs(repository).ToDictionary(line => line.Split(' ')[0], line => ParseId(line.Split(' ')[1], GitObjectIDType.SHA1));

        using (var stack = ReftableStack.Open(ReftableDirectory(repository)))
        {
            // Small blocks: a multi-block, indexed ref section with an object index
            stack.Add(writer =>
            {
                ulong index = stack.NextUpdateIndex;
                var refs = existing.Select(pair => new ReftableRefRecord
                {
                    RefName = pair.Key, UpdateIndex = index,
                    Kind = pair.Key == "refs/tags/v1" ? ReftableRefValueType.Val2 : ReftableRefValueType.Val1,
                    Value = pair.Value, TargetValue = pair.Key == "refs/tags/v1" ? second : default,
                }).ToList();

                for (int i = 0; i < 1000; i++)
                {
                    refs.Add(Ref($"refs/heads/many/b{i:D4}", index, i % 2 == 0 ? first : second));
                }

                writer.SetLimits(index, index);
                writer.AddRefs(refs);
            }, new ReftableWriteOptions { BlockSize = 512, DisableAutoCompact = true });

            Assert.True(stack.Tables[^1].ObjOffsets.IsPresent);
            using var pointing = stack.Tables[^1].RefsFor(first);
            Assert.Equal(501, pointing.EnumerateRefs().Count());
        }

        var points = Git(repository, "for-each-ref", "--points-at", first.ToString(), "--format=%(refname)").Split('\n', StringSplitOptions.RemoveEmptyEntries);

        // The even branches and "side"
        Assert.Equal(501, points.Length);
        Assert.Contains("refs/heads/side", points);
        Assert.Equal(0, RunGit(repository, "refs", "verify").ExitCode);
    }
}
