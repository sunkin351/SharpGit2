using System.Text;

namespace SharpGit2.Managed.Tests.References;

/// <summary>
/// Helpers for checking reflogs.
/// </summary>
internal static class ReflogHelpers
{
    /// <summary>Counts the entries of a reflog.</summary>
    public static int EntryCount(GitRepository repo, string name) => repo.ReferenceLogs.Read(name).Count;

    /// <summary>
    /// Checks a reflog entry: <paramref name="oldSpec"/> and <paramref name="newSpec"/> are revspecs,
    /// or object ids when they don't parse; null arguments aren't checked.
    /// </summary>
    public static void CheckEntry(
        GitRepository repo,
        string reflog,
        int index,
        string? oldSpec,
        string? newSpec,
        string? email,
        string? message)
    {
        var log = repo.ReferenceLogs.Read(reflog);

        Assert.True(index < log.Count, "Reflog has no such entry");

        var entry = log[index];
        var result = new StringBuilder();

        if (oldSpec != null)
        {
            var expected = ResolveSpec(repo, oldSpec);
            if (expected != entry.OldId)
            {
                result.Append($"\tOld OID: \"{expected}\" != \"{entry.OldId}\"\n");
            }
        }

        if (newSpec != null)
        {
            var expected = ResolveSpec(repo, newSpec);
            if (expected != entry.NewId)
            {
                result.Append($"\tNew OID: \"{expected}\" != \"{entry.NewId}\"\n");
            }
        }

        if (email != null && email != entry.Committer.Email)
        {
            result.Append($"\tEmail: \"{email}\" != \"{entry.Committer.Email}\"\n");
        }

        if (message != null)
        {
            string entryMessage = entry.Message ?? "";
            if (message != entryMessage)
            {
                result.Append($"\tMessage: \"{message}\" != \"{entryMessage}\"\n");
            }
        }

        Assert.True(result.Length == 0, "Reflog entry mismatch\n" + result);
    }

    private static GitObjectID ResolveSpec(GitRepository repo, string spec)
    {
        try
        {
            if (repo.RevParseSingle(spec) is { } obj)
            {
                return obj.ObjectID;
            }
        }
        catch (GitException)
        {
        }

        return GitObjectID.Parse(spec, GitObjectIDType.SHA1);
    }
}
