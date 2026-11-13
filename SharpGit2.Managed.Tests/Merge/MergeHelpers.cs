using System.Text;

using SharpGit2.Managed.Checkout;
using SharpGit2.Managed.Diff;
using SharpGit2.Managed.Index;
using SharpGit2.Managed.Merge;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.Tests.Merge;

/// <summary>
/// An index entry expected by a merge test. The mode is written with octal digits (100644); an empty id isn't compared.
/// </summary>
internal readonly record struct MergeIndexEntry(int OctalMode, string Id, int Stage, string Path)
{
    public uint Mode => Convert.ToUInt32(this.OctalMode.ToString(), 8);

    public override string ToString() => $"{this.OctalMode} {this.Id} {this.Stage} {this.Path}";
}

/// <summary>A name entry expected by a merge test; an empty path means none.</summary>
internal readonly record struct MergeNameEntry(string AncestorPath, string OurPath, string TheirPath);

/// <summary>A resolve-undo entry expected by a merge test, with octal-digit modes.</summary>
internal readonly record struct MergeReucEntry(
    string Path,
    int AncestorMode,
    int OurMode,
    int TheirMode,
    string AncestorId,
    string OurId,
    string TheirId);

/// <summary>An index entry with its delta type, as expected by a merge test.</summary>
internal readonly record struct MergeIndexWithStatus(MergeIndexEntry Entry, GitDeltaType Status);

/// <summary>The ancestor, ours and theirs index entries of a conflict, as expected by a merge test.</summary>
internal readonly record struct MergeIndexConflictData(
    MergeIndexWithStatus Ancestor,
    MergeIndexWithStatus Ours,
    MergeIndexWithStatus Theirs,
    GitMergeDiffType ChangeType);

/// <summary>
/// Helpers for the merge tests. The checks assert, and show both sides on a mismatch.
/// </summary>
internal static class MergeHelpers
{
    /// <summary>A <see cref="MergeIndexEntry"/>.</summary>
    public static MergeIndexEntry E(int octalMode, string id, int stage, string path) => new(octalMode, id, stage, path);

    /// <summary>A <see cref="MergeIndexWithStatus"/>.</summary>
    public static MergeIndexWithStatus S(MergeIndexEntry entry, GitDeltaType status) => new(entry, status);

    /// <summary>A <see cref="MergeReucEntry"/>.</summary>
    public static MergeReucEntry R(string path, int ancestorMode, int ourMode, int theirMode, string ancestorId, string ourId, string theirId)
        => new(path, ancestorMode, ourMode, theirMode, ancestorId, ourId, theirId);

    /// <summary>A <see cref="MergeNameEntry"/>.</summary>
    public static MergeNameEntry N(string ancestor, string ours, string theirs) => new(ancestor, ours, theirs);

    private static uint Octal(int octalDigits) => Convert.ToUInt32(octalDigits.ToString(), 8);

    private static GitObjectID Oid(string hex) => GitObjectID.Parse(hex, GitObjectIDType.SHA1);

    public static GitIndex MergeTreesFromBranches(GitRepository repo, string oursName, string theirsName, GitMergeOptions? options)
    {
        var ourCommit = repo.Objects.LookupCommit(repo.References.Lookup("refs/heads/" + oursName).Peel(GitObjectType.Commit).Oid);
        var theirCommit = repo.Objects.LookupCommit(repo.References.Lookup("refs/heads/" + theirsName).Peel(GitObjectType.Commit).Oid);

        GitTree? ancestorTree = null;

        if (repo.TryFindMergeBase(ourCommit.Oid, theirCommit.Oid, out var ancestorId))
        {
            ancestorTree = repo.Objects.LookupCommit(in ancestorId).GetTree();
        }

        return repo.MergeTrees(ancestorTree, ourCommit.GetTree(), theirCommit.GetTree(), options);
    }

    public static GitIndex MergeCommitsFromBranches(GitRepository repo, string oursName, string theirsName, GitMergeOptions? options)
    {
        var ourCommit = repo.Objects.LookupCommit(repo.References.Lookup("refs/heads/" + oursName).Peel(GitObjectType.Commit).Oid);
        var theirCommit = repo.Objects.LookupCommit(repo.References.Lookup("refs/heads/" + theirsName).Peel(GitObjectType.Commit).Oid);

        return repo.MergeCommits(ourCommit, theirCommit, options);
    }

    /// <summary>
    /// Checks out <paramref name="oursBranch"/> (forcibly) and merges <paramref name="theirsBranch"/> into it
    /// with <see cref="GitRepository.Merge"/>.
    /// </summary>
    public static void MergeBranches(
        GitRepository repo,
        string oursBranch,
        string theirsBranch,
        GitMergeOptions? mergeOptions,
        GitCheckoutOptions? checkoutOptions)
    {
        repo.References.Create("HEAD", oursBranch, true);
        repo.CheckoutHead(new GitCheckoutOptions { Strategy = GitCheckoutStrategy.Force });

        var theirsHead = repo.GetAnnotatedCommit(repo.References.Lookup(theirsBranch));

        repo.Merge([theirsHead], mergeOptions, checkoutOptions);
    }

    /// <summary>
    /// Checks the work directory: it has as many (top-level) entries as expected, besides .git, and the expected
    /// files have the expected contents (with the filters applied).
    /// </summary>
    public static void AssertWorkdir(GitRepository repo, params MergeIndexEntry[] expected)
    {
        string workdir = repo.WorkingDirectory!;
        int actualCount = Directory.EnumerateFileSystemEntries(workdir).Count(p => Path.GetFileName(p) != ".git");
        var mismatches = new List<string>();

        foreach (var e in expected)
        {
            var actual = File.Exists(Path.Join(workdir, e.Path)) ? repo.CreateBlobFromWorkdir(e.Path).ToString() : "(missing)";

            if (actual != e.Id)
            {
                mismatches.Add($"  {e.Path}: expected {e.Id}, actual {actual}");
            }
        }

        if (actualCount != expected.Length || mismatches.Count > 0)
        {
            Assert.Fail($"Working directory mismatch ({actualCount} entries, expected {expected.Length}):\n" + string.Join("\n", mismatches));
        }
    }

    private static bool IndexEntryEquals(in MergeIndexEntry expected, in GitIndexEntry actual)
    {
        bool testId = expected.Id.Length != 0;

        if (actual.Mode != expected.Mode
            || (testId && actual.Id != Oid(expected.Id))
            || actual.Stage != expected.Stage)
        {
            return false;
        }

        if (actual.Mode == 0 && (actual.Path != null || expected.Path.Length > 0))
        {
            return false;
        }

        if (actual.Mode != 0 && actual.Path != expected.Path)
        {
            return false;
        }

        return true;
    }

    private static string Format(in GitIndexEntry entry)
        => $"{Convert.ToString(entry.Mode, 8)} {entry.Id} {entry.Stage} {entry.Path}";

    public static void AssertIndex(GitIndex index, params MergeIndexEntry[] expected)
    {
        bool equal = index.EntryCount == expected.Length;

        for (int i = 0; equal && i < expected.Length; i++)
        {
            equal = IndexEntryEquals(in expected[i], in index[i]);
        }

        if (!equal)
        {
            var message = new StringBuilder("Index mismatch.\nExpected:\n");

            foreach (var e in expected)
            {
                message.Append("  ").Append(e).Append('\n');
            }

            message.Append("Actual:\n");

            for (int i = 0; i < index.EntryCount; i++)
            {
                message.Append("  ").Append(Format(in index[i])).Append('\n');
            }

            Assert.Fail(message.ToString());
        }
    }

    private static bool NameEquals(string expected, string? actual)
        => expected.Length == 0 ? actual == null : expected == actual;

    public static void AssertNames(GitIndex index, params MergeNameEntry[] expected)
    {
        bool equal = index.NameEntryCount == expected.Length;

        for (int i = 0; equal && i < expected.Length; i++)
        {
            var actual = index.GetNameEntry(i);

            equal = NameEquals(expected[i].AncestorPath, actual.Ancestor)
                && NameEquals(expected[i].OurPath, actual.Ours)
                && NameEquals(expected[i].TheirPath, actual.Theirs);
        }

        if (!equal)
        {
            var message = new StringBuilder("Conflict names mismatch.\nExpected:\n");

            foreach (var e in expected)
            {
                message.Append($"  {e.AncestorPath} {e.OurPath} {e.TheirPath}\n");
            }

            message.Append("Actual:\n");

            for (int i = 0; i < index.NameEntryCount; i++)
            {
                var n = index.GetNameEntry(i);
                message.Append($"  {n.Ancestor} {n.Ours} {n.Theirs}\n");
            }

            Assert.Fail(message.ToString());
        }
    }

    public static void AssertReuc(GitIndex index, params MergeReucEntry[] expected)
    {
        bool equal = index.ReucEntryCount == expected.Length;

        for (int i = 0; equal && i < expected.Length; i++)
        {
            var actual = index.GetReucEntry(i);
            var e = expected[i];

            equal = actual.Path == e.Path
                && actual.AncestorMode == Octal(e.AncestorMode)
                && actual.OurMode == Octal(e.OurMode)
                && actual.TheirMode == Octal(e.TheirMode)
                && (e.AncestorMode == 0 || actual.AncestorId == Oid(e.AncestorId))
                && (e.OurMode == 0 || actual.OurId == Oid(e.OurId))
                && (e.TheirMode == 0 || actual.TheirId == Oid(e.TheirId));
        }

        if (!equal)
        {
            var message = new StringBuilder("REUC mismatch.\nExpected:\n");

            foreach (var e in expected)
            {
                message.Append($"  {e}\n");
            }

            message.Append("Actual:\n");

            for (int i = 0; i < index.ReucEntryCount; i++)
            {
                var r = index.GetReucEntry(i);
                message.Append(
                    $"  {r.Path} {Convert.ToString(r.AncestorMode, 8)} {Convert.ToString(r.OurMode, 8)} {Convert.ToString(r.TheirMode, 8)} "
                    + $"{r.AncestorId} {r.OurId} {r.TheirId}\n");
            }

            Assert.Fail(message.ToString());
        }
    }

    private static bool ConflictEquals(in MergeIndexConflictData expected, GitMergeDiff actual)
    {
        return IndexEntryEquals(expected.Ancestor.Entry, in actual.AncestorEntry)
            && IndexEntryEquals(expected.Ours.Entry, in actual.OurEntry)
            && IndexEntryEquals(expected.Theirs.Entry, in actual.TheirEntry)
            && expected.Ours.Status == actual.OurStatus
            && expected.Theirs.Status == actual.TheirStatus;
    }

    /// <summary>
    /// Checks merge conflicts. The change type isn't compared.
    /// </summary>
    public static void AssertMergeConflicts(List<GitMergeDiff> conflicts, params MergeIndexConflictData[] expected)
    {
        bool equal = conflicts.Count == expected.Length;

        for (int i = 0; equal && i < expected.Length; i++)
        {
            equal = ConflictEquals(in expected[i], conflicts[i]);
        }

        if (!equal)
        {
            var message = new StringBuilder("Merge conflicts mismatch.\nExpected:\n");

            foreach (var e in expected)
            {
                message.Append($"  {e.Ancestor.Entry} | {e.Ours.Entry} ({e.Ours.Status}) | {e.Theirs.Entry} ({e.Theirs.Status})\n");
            }

            message.Append("Actual:\n");

            foreach (var c in conflicts)
            {
                message.Append(
                    $"  {Format(in c.AncestorEntry)} | {Format(in c.OurEntry)} ({c.OurStatus}) | {Format(in c.TheirEntry)} ({c.TheirStatus})\n");
            }

            Assert.Fail(message.ToString());
        }
    }

    /// <summary>The number of conflict entries (stages 1 to 3) in the index.</summary>
    public static int ConflictEntryCount(GitIndex index)
    {
        int count = 0;

        for (int i = 0; i < index.EntryCount; i++)
        {
            if (index[i].IsConflict)
            {
                count++;
            }
        }

        return count;
    }
}
