using SharpGit2.Managed.Diff;

namespace SharpGit2.Managed.Tests.Diff;

/// <summary>
/// Tests of diff statistics.
/// </summary>
public class DiffStatsTests : SharpGit2RepositoryTestBase
{
    public DiffStatsTests()
    {
        this.InitSandbox(nameof(DiffStatsTests), null, "diff_format_email");
    }

    private GitDiffStats StatsFromCommit(string id, bool rename = false)
    {
        var repo = this.Repository!;
        var commit = repo.Objects.LookupCommit(GitObjectID.Parse(id, GitObjectIDType.SHA1));
        var diff = GitDiff.FromCommit(repo, commit, null);

        if (rename)
        {
            diff.FindSimilar();
        }

        return diff.GetStats();
    }

    private static void AssertTotals(GitDiffStats stats, int files, int insertions, int deletions)
    {
        Assert.Equal(files, stats.FilesChanged);
        Assert.Equal(insertions, stats.Insertions);
        Assert.Equal(deletions, stats.Deletions);
    }

    [Fact]
    public void Stat()
    {
        const string stat =
            " file1.txt | 8 +++++---\n"
            + " 1 file changed, 5 insertions(+), 3 deletions(-)\n";

        var stats = this.StatsFromCommit("9264b96c6d104d0e07ae33d3007b6a48246c6f92");
        AssertTotals(stats, 1, 5, 3);

        Assert.Equal(stat, stats.ToText(GitDiffStatsFormats.Full));
        Assert.Equal(stat, stats.ToText(GitDiffStatsFormats.Full, 80));
    }

    [Fact]
    public void MultipleHunks()
    {
        const string stat =
            " file2.txt | 5 +++--\n"
            + " file3.txt | 6 ++++--\n"
            + " 2 files changed, 7 insertions(+), 4 deletions(-)\n";

        var stats = this.StatsFromCommit("cd471f0d8770371e1bc78bcbb38db4c7e4106bd2");
        AssertTotals(stats, 2, 7, 4);

        Assert.Equal(stat, stats.ToText(GitDiffStatsFormats.Full));
    }

    [Fact]
    public void Numstat()
    {
        const string stat =
            "3       2       file2.txt\n"
            + "4       2       file3.txt\n";

        var stats = this.StatsFromCommit("cd471f0d8770371e1bc78bcbb38db4c7e4106bd2");

        Assert.Equal(stat, stats.ToText(GitDiffStatsFormats.Number));
    }

    [Fact]
    public void Shortstat()
    {
        var stats = this.StatsFromCommit("9264b96c6d104d0e07ae33d3007b6a48246c6f92");
        AssertTotals(stats, 1, 5, 3);

        Assert.Equal(" 1 file changed, 5 insertions(+), 3 deletions(-)\n", stats.ToText(GitDiffStatsFormats.Short));
    }

    [Fact]
    public void ShortstatNoInsertions()
    {
        var stats = this.StatsFromCommit("06b7b69a62cbd1e53c6c4e0c3f16473dcfdb4af6");
        AssertTotals(stats, 1, 0, 2);

        Assert.Equal(" 1 file changed, 2 deletions(-)\n", stats.ToText(GitDiffStatsFormats.Short));
    }

    [Fact]
    public void ShortstatNoDeletions()
    {
        var stats = this.StatsFromCommit("5219b9784f9a92d7bd7cb567a6d6a21bfb86697e");
        AssertTotals(stats, 1, 3, 0);

        Assert.Equal(" 1 file changed, 3 insertions(+)\n", stats.ToText(GitDiffStatsFormats.Short));
    }

    [Fact]
    public void Rename()
    {
        const string stat =
            " file2.txt => file2.txt.renamed | 1 +\n"
            + " file3.txt => file3.txt.renamed | 4 +++-\n"
            + " 2 files changed, 4 insertions(+), 1 deletion(-)\n";

        var stats = this.StatsFromCommit("8947a46e2097638ca6040ad4877246f4186ec3bd", true);
        AssertTotals(stats, 2, 4, 1);

        Assert.Equal(stat, stats.ToText(GitDiffStatsFormats.Full));
    }

    [Fact]
    public void RenameNoChanges()
    {
        const string stat =
            " file2.txt.renamed => file2.txt.renamed2 | 0\n"
            + " file3.txt.renamed => file3.txt.renamed2 | 0\n"
            + " 2 files changed, 0 insertions(+), 0 deletions(-)\n";

        var stats = this.StatsFromCommit("3991dce9e71a0641ca49a6a4eea6c9e7ff402ed4", true);
        AssertTotals(stats, 2, 0, 0);

        Assert.Equal(stat, stats.ToText(GitDiffStatsFormats.Full));
    }

    [Fact]
    public void RenameAndModify()
    {
        const string stat =
            " file2.txt.renamed2                      | 2 +-\n"
            + " file3.txt.renamed2 => file3.txt.renamed | 0\n"
            + " 2 files changed, 1 insertion(+), 1 deletion(-)\n";

        var stats = this.StatsFromCommit("4ca10087e696d2ba78d07b146a118e9a7096ed4f", true);
        AssertTotals(stats, 2, 1, 1);

        Assert.Equal(stat, stats.ToText(GitDiffStatsFormats.Full));
    }

    [Fact]
    public void RenameInSubdirectory()
    {
        const string stat =
            " dir/{orig.txt => renamed.txt} | 0\n"
            + " 1 file changed, 0 insertions(+), 0 deletions(-)\n";

        var stats = this.StatsFromCommit("0db2a262bc8c5c3cba55254730045a8258da7a37", true);
        AssertTotals(stats, 1, 0, 0);

        Assert.Equal(stat, stats.ToText(GitDiffStatsFormats.Full));
    }

    [Fact]
    public void RenameInSubdirectoryAligns()
    {
        const string stat =
            " dir/{renamed.txt => rerenamed.txt} | 0\n"
            + " file3.txt                          | 2 +-\n"
            + " 2 files changed, 1 insertion(+), 1 deletion(-)\n";

        var stats = this.StatsFromCommit("7f4c6d9d6ba363e3352f7c21807ca3a7835072b2", true);
        AssertTotals(stats, 2, 1, 1);

        Assert.Equal(stat, stats.ToText(GitDiffStatsFormats.Full));
    }

    [Fact]
    public void RenameNoFind()
    {
        const string stat =
            " file2.txt         | 5 -----\n"
            + " file2.txt.renamed | 6 ++++++\n"
            + " file3.txt         | 5 -----\n"
            + " file3.txt.renamed | 7 +++++++\n"
            + " 4 files changed, 13 insertions(+), 10 deletions(-)\n";

        var stats = this.StatsFromCommit("8947a46e2097638ca6040ad4877246f4186ec3bd");
        AssertTotals(stats, 4, 13, 10);

        Assert.Equal(stat, stats.ToText(GitDiffStatsFormats.Full));
    }

    [Fact]
    public void RenameNoChangesNoFind()
    {
        const string stat =
            " file2.txt.renamed  | 6 ------\n"
            + " file2.txt.renamed2 | 6 ++++++\n"
            + " file3.txt.renamed  | 7 -------\n"
            + " file3.txt.renamed2 | 7 +++++++\n"
            + " 4 files changed, 13 insertions(+), 13 deletions(-)\n";

        var stats = this.StatsFromCommit("3991dce9e71a0641ca49a6a4eea6c9e7ff402ed4");
        AssertTotals(stats, 4, 13, 13);

        Assert.Equal(stat, stats.ToText(GitDiffStatsFormats.Full));
    }

    [Fact]
    public void RenameAndModifyNoFind()
    {
        const string stat =
            " file2.txt.renamed2 | 2 +-\n"
            + " file3.txt.renamed  | 7 +++++++\n"
            + " file3.txt.renamed2 | 7 -------\n"
            + " 3 files changed, 8 insertions(+), 8 deletions(-)\n";

        var stats = this.StatsFromCommit("4ca10087e696d2ba78d07b146a118e9a7096ed4f");
        AssertTotals(stats, 3, 8, 8);

        Assert.Equal(stat, stats.ToText(GitDiffStatsFormats.Full));
    }

    [Fact]
    public void Binary()
    {
        const string stat =
            " binary.bin | Bin 3 -> 5 bytes\n"
            + " 1 file changed, 0 insertions(+), 0 deletions(-)\n";

        var stats = this.StatsFromCommit("8d7523f6fcb2404257889abe0d96f093d9f524f9");
        AssertTotals(stats, 1, 0, 0);

        Assert.Equal(stat, stats.ToText(GitDiffStatsFormats.Full));
    }

    [Fact]
    public void BinaryNumstat()
    {
        var stats = this.StatsFromCommit("8d7523f6fcb2404257889abe0d96f093d9f524f9");

        Assert.Equal("-       -       binary.bin\n", stats.ToText(GitDiffStatsFormats.Number));
    }

    [Fact]
    public void ModeChange()
    {
        const string stat =
            " file1.txt.renamed | 0\n"
            + " 1 file changed, 0 insertions(+), 0 deletions(-)\n"
            + " mode change 100644 => 100755 file1.txt.renamed\n";

        var stats = this.StatsFromCommit("7ade76dd34bba4733cf9878079f9fd4a456a9189");

        Assert.Equal(stat, stats.ToText(GitDiffStatsFormats.Full | GitDiffStatsFormats.IncludeSummary));
    }

    [Fact]
    public void NewFile()
    {
        const string input =
            "---\n"
            + " Gurjeet Singh | 1 +\n"
            + " 1 file changed, 1 insertion(+)\n"
            + " create mode 100644 Gurjeet Singh\n"
            + "\n"
            + "diff --git a/Gurjeet Singh b/Gurjeet Singh\n"
            + "new file mode 100644\n"
            + "index 0000000..6d0ecfd\n"
            + "--- /dev/null\n"
            + "+++ b/Gurjeet Singh\t\n"
            + "@@ -0,0 +1 @@\n"
            + "+I'm about to try git send-email\n"
            + "-- \n"
            + "2.21.0\n";

        const string stat =
            " Gurjeet Singh | 1 +\n"
            + " 1 file changed, 1 insertion(+)\n"
            + " create mode 100644 Gurjeet Singh\n";

        var stats = GitDiff.Parse(input).GetStats();

        Assert.Equal(stat, stats.ToText(GitDiffStatsFormats.Full | GitDiffStatsFormats.IncludeSummary));
    }

    [Fact]
    public void ScalesTheGraphToTheWidth()
    {
        // At a width of 30, the graph has 7 columns left, and at least one '+' and one '-' even for a side without
        // changes
        const string stat =
            " file1.txt         | 17 +-------\n"
            + " file1.txt.renamed | 17 +++++++-\n"
            + " 2 files changed, 17 insertions(+), 17 deletions(-)\n";

        var stats = this.StatsFromCommit("6e05acc5a5dab507d91a0a0cc0fb05a3dd98892d");

        Assert.Equal(stat, stats.ToText(GitDiffStatsFormats.Full, 30));

        // A width the graph fits in isn't scaled
        Assert.StartsWith(" file1.txt         | 17 -----------------\n", stats.ToText(GitDiffStatsFormats.Full, 20), StringComparison.Ordinal);
    }
}
