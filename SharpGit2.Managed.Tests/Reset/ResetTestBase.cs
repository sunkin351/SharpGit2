namespace SharpGit2.Managed.Tests.Reset;

/// <summary>
/// Helpers for the reset tests.
/// </summary>
public abstract class ResetTestBase : SharpGit2RepositoryTestBase
{
    protected const string KnownCommitInBareRepo = "e90810b8df3e80c413d903f631643c716887138d";

    protected const string NonExistingHead = "refs/heads/hide/and/seek";

    protected GitRepository Repo => this.Repository!;

    /// <summary>
    /// Checks the reflog: the number of entries and the message of the newest one.
    /// </summary>
    protected void ReflogCheck(string referenceName, int expectedCount, string? expectedMessage)
    {
        var log = this.Repo.ReferenceLogs.Read(referenceName);

        Assert.Equal(expectedCount, log.Entries.Count);

        if (expectedMessage != null)
        {
            // The entry at index 0 is the newest one, and it is the last line of the file
            Assert.Equal(expectedMessage, log.Entries[^1].Message);
        }
    }

    protected GitObject RevParse(string spec) => this.Repo.RevParseSingle(spec)!;
}
