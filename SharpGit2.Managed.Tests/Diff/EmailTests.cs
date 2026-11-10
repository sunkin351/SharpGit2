using System.Text;

using SharpGit2.Managed.Diff;

namespace SharpGit2.Managed.Tests.Diff;

/// <summary>
/// Tests of creating emails from commits and diffs, through <see cref="GitEmail.CreateFromDiff"/>.
/// </summary>
/// <remarks>
/// The emails end with SharpGit2's signature.
/// </remarks>
public class EmailTests : SharpGit2RepositoryTestBase
{
    private static readonly string Signature = GitEmail.Signature;

    public EmailTests()
    {
        this.InitSandbox(nameof(EmailTests), null, "diff_format_email");
    }

    private GitCommit LookupCommit(string id) => this.Repository!.Objects.LookupCommit(GitObjectID.Parse(id, GitObjectIDType.SHA1));

    private string EmailForCommit(string id, GitEmailCreateOptions? options)
    {
        return Encoding.UTF8.GetString(GitEmail.CreateFromCommit(this.LookupCommit(id), options));
    }

    private void AssertSubjectMatch(string expected, string id, GitEmailCreateOptions options)
    {
        string email = this.EmailForCommit(id, options);

        int start = email.IndexOf("\nSubject: ", StringComparison.Ordinal);
        Assert.True(start >= 0);
        start += "\nSubject: ".Length;

        int end = email.IndexOf('\n', start);

        Assert.Equal(expected, email[start..(end < 0 ? email.Length : end)]);
    }

    // Compares the email with the email formatted from the commit's diff (without binary data)
    private string FormatEmail(string id, string? summary = null, string? body = null, int patchIndex = 1, int patchCount = 1, GitEmailCreateOptions? options = null)
    {
        var commit = this.LookupCommit(id);
        var diff = GitDiff.FromCommit(this.Repository!, commit, null);

        return Encoding.UTF8.GetString(
            GitEmail.CreateFromDiff(diff, patchIndex, patchCount, commit.ObjectID, summary ?? commit.Summary, body, commit.Author, options));
    }

    [Fact]
    public void Commit()
    {
        string expected =
                        "From 9264b96c6d104d0e07ae33d3007b6a48246c6f92 Mon Sep 17 00:00:00 2001\n"
            + "From: Jacques Germishuys <jacquesg@striata.com>\n"
            + "Date: Wed, 9 Apr 2014 20:57:01 +0200\n"
            + "Subject: [PATCH] Modify some content\n"
            + "\n"
            + "---\n"
            + " file1.txt | 8 +++++---\n"
            + " 1 file changed, 5 insertions(+), 3 deletions(-)\n"
            + "\n"
            + "diff --git a/file1.txt b/file1.txt\n"
            + "index 94aaae8..af8f41d 100644\n"
            + "--- a/file1.txt\n"
            + "+++ b/file1.txt\n"
            + "@@ -1,15 +1,17 @@\n"
            + " file1.txt\n"
            + " file1.txt\n"
            + "+_file1.txt_\n"
            + " file1.txt\n"
            + " file1.txt\n"
            + " file1.txt\n"
            + " file1.txt\n"
            + "+\n"
            + "+\n"
            + " file1.txt\n"
            + " file1.txt\n"
            + " file1.txt\n"
            + " file1.txt\n"
            + " file1.txt\n"
            + "-file1.txt\n"
            + "-file1.txt\n"
            + "-file1.txt\n"
            + "+_file1.txt_\n"
            + "+_file1.txt_\n"
            + " file1.txt\n"
            + "--\n"
            + Signature + "\n"
            + "\n";

        Assert.Equal(expected, this.EmailForCommit("9264b96c6d104d0e07ae33d3007b6a48246c6f92", null));
    }

    [Fact]
    public void Rename()
    {
        string expected =
            "From 6e05acc5a5dab507d91a0a0cc0fb05a3dd98892d Mon Sep 17 00:00:00 2001\n"
            + "From: Jacques Germishuys <jacquesg@striata.com>\n"
            + "Date: Wed, 9 Apr 2014 21:15:56 +0200\n"
            + "Subject: [PATCH] Renamed file1.txt -> file1.txt.renamed\n"
            + "\n"
            + "---\n"
            + " file1.txt => file1.txt.renamed | 4 ++--\n"
            + " 1 file changed, 2 insertions(+), 2 deletions(-)\n"
            + "\n"
            + "diff --git a/file1.txt b/file1.txt.renamed\n"
            + "similarity index 86%\n"
            + "rename from file1.txt\n"
            + "rename to file1.txt.renamed\n"
            + "index af8f41d..a97157a 100644\n"
            + "--- a/file1.txt\n"
            + "+++ b/file1.txt.renamed\n"
            + "@@ -3,13 +3,13 @@ file1.txt\n"
            + " _file1.txt_\n"
            + " file1.txt\n"
            + " file1.txt\n"
            + "-file1.txt\n"
            + "+file1.txt_renamed\n"
            + " file1.txt\n"
            + " \n"
            + " \n"
            + " file1.txt\n"
            + " file1.txt\n"
            + "-file1.txt\n"
            + "+file1.txt_renamed\n"
            + " file1.txt\n"
            + " file1.txt\n"
            + " _file1.txt_\n"
            + "--\n"
            + Signature + "\n"
            + "\n";

        Assert.Equal(expected, this.EmailForCommit("6e05acc5a5dab507d91a0a0cc0fb05a3dd98892d", null));
    }

    [Fact]
    public void RenameAsAddDelete()
    {
        string expected =
                        "From 6e05acc5a5dab507d91a0a0cc0fb05a3dd98892d Mon Sep 17 00:00:00 2001\n"
            + "From: Jacques Germishuys <jacquesg@striata.com>\n"
            + "Date: Wed, 9 Apr 2014 21:15:56 +0200\n"
            + "Subject: [PATCH] Renamed file1.txt -> file1.txt.renamed\n"
            + "\n"
            + "---\n"
            + " file1.txt         | 17 -----------------\n"
            + " file1.txt.renamed | 17 +++++++++++++++++\n"
            + " 2 files changed, 17 insertions(+), 17 deletions(-)\n"
            + " delete mode 100644 file1.txt\n"
            + " create mode 100644 file1.txt.renamed\n"
            + "\n"
            + "diff --git a/file1.txt b/file1.txt\n"
            + "deleted file mode 100644\n"
            + "index af8f41d..0000000\n"
            + "--- a/file1.txt\n"
            + "+++ /dev/null\n"
            + "@@ -1,17 +0,0 @@\n"
            + "-file1.txt\n"
            + "-file1.txt\n"
            + "-_file1.txt_\n"
            + "-file1.txt\n"
            + "-file1.txt\n"
            + "-file1.txt\n"
            + "-file1.txt\n"
            + "-\n"
            + "-\n"
            + "-file1.txt\n"
            + "-file1.txt\n"
            + "-file1.txt\n"
            + "-file1.txt\n"
            + "-file1.txt\n"
            + "-_file1.txt_\n"
            + "-_file1.txt_\n"
            + "-file1.txt\n"
            + "diff --git a/file1.txt.renamed b/file1.txt.renamed\n"
            + "new file mode 100644\n"
            + "index 0000000..a97157a\n"
            + "--- /dev/null\n"
            + "+++ b/file1.txt.renamed\n"
            + "@@ -0,0 +1,17 @@\n"
            + "+file1.txt\n"
            + "+file1.txt\n"
            + "+_file1.txt_\n"
            + "+file1.txt\n"
            + "+file1.txt\n"
            + "+file1.txt_renamed\n"
            + "+file1.txt\n"
            + "+\n"
            + "+\n"
            + "+file1.txt\n"
            + "+file1.txt\n"
            + "+file1.txt_renamed\n"
            + "+file1.txt\n"
            + "+file1.txt\n"
            + "+_file1.txt_\n"
            + "+_file1.txt_\n"
            + "+file1.txt\n"
            + "--\n"
            + Signature + "\n"
            + "\n";

        Assert.Equal(expected, this.EmailForCommit("6e05acc5a5dab507d91a0a0cc0fb05a3dd98892d", new GitEmailCreateOptions { Flags = GitEmailCreateFlags.NoRenames }));
    }

    [Fact]
    public void Binary()
    {
        string expected =
                        "From 8d7523f6fcb2404257889abe0d96f093d9f524f9 Mon Sep 17 00:00:00 2001\n"
            + "From: Jacques Germishuys <jacquesg@striata.com>\n"
            + "Date: Sun, 13 Apr 2014 18:10:18 +0200\n"
            + "Subject: [PATCH] Modified binary file\n"
            + "\n"
            + "---\n"
            + " binary.bin | Bin 3 -> 5 bytes\n"
            + " 1 file changed, 0 insertions(+), 0 deletions(-)\n"
            + "\n"
            + "diff --git a/binary.bin b/binary.bin\n"
            + "index bd474b2519cc15eab801ff851cc7d50f0dee49a1..9ac35ff15cd8864aeafd889e4826a3150f0b06c4 100644\n"
            + "GIT binary patch\n"
            + "literal 5\n"
            + "Mc${NkU}WL~000&M4gdfE\n"
            + "\n"
            + "literal 3\n"
            + "Kc${Nk-~s>u4FC%O\n"
            + "\n"
            + "--\n"
            + Signature + "\n"
            + "\n";

        Assert.Equal(expected, this.EmailForCommit("8d7523f6fcb2404257889abe0d96f093d9f524f9", null));
    }

    [Fact]
    public void BinaryNotIncluded()
    {
        string expected =
                        "From 8d7523f6fcb2404257889abe0d96f093d9f524f9 Mon Sep 17 00:00:00 2001\n"
            + "From: Jacques Germishuys <jacquesg@striata.com>\n"
            + "Date: Sun, 13 Apr 2014 18:10:18 +0200\n"
            + "Subject: [PATCH] Modified binary file\n"
            + "\n"
            + "---\n"
            + " binary.bin | Bin 3 -> 5 bytes\n"
            + " 1 file changed, 0 insertions(+), 0 deletions(-)\n"
            + "\n"
            + "diff --git a/binary.bin b/binary.bin\n"
            + "index bd474b2..9ac35ff 100644\n"
            + "Binary files a/binary.bin and b/binary.bin differ\n"
            + "--\n"
            + Signature + "\n"
            + "\n";

        var options = new GitEmailCreateOptions();
        options.DiffOptions.Flags &= ~GitDiffOptionFlags.ShowBinary;

        Assert.Equal(expected, this.EmailForCommit("8d7523f6fcb2404257889abe0d96f093d9f524f9", options));
    }

    [Fact]
    public void CustomSummaryAndBody()
    {
        string expected =
                        "From 627e7e12d87e07a83fad5b6bfa25e86ead4a5270 Mon Sep 17 00:00:00 2001\n"
            + "From: Patrick Steinhardt <ps@pks.im>\n"
            + "Date: Tue, 24 Nov 2015 13:34:39 +0100\n"
            + "Subject: [PPPPPATCH 2/4] This is a subject\n"
            + "\n"
            + "Modify content of file3.txt by appending a new line. Make this\n"
            + "commit message somewhat longer to test behavior with newlines\n"
            + "embedded in the message body.\n"
            + "\n"
            + "Also test if new paragraphs are included correctly.\n"
            + "---\n"
            + " file3.txt | 1 +\n"
            + " 1 file changed, 1 insertion(+)\n"
            + "\n"
            + "diff --git a/file3.txt b/file3.txt\n"
            + "index 9a2d780..7309653 100644\n"
            + "--- a/file3.txt\n"
            + "+++ b/file3.txt\n"
            + "@@ -3,3 +3,4 @@ file3!\n"
            + " file3\n"
            + " file3\n"
            + " file3\n"
            + "+file3\n"
            + "--\n"
            + Signature + "\n"
            + "\n";

        const string summary = "This is a subject\nwith\nnewlines";
        const string body = "Modify content of file3.txt by appending a new line. Make this\n"
            + "commit message somewhat longer to test behavior with newlines\n"
            + "embedded in the message body.\n"
            + "\n"
            + "Also test if new paragraphs are included correctly.";

        var commit = this.LookupCommit("627e7e12d87e07a83fad5b6bfa25e86ead4a5270");
        var diff = GitDiff.FromCommit(this.Repository!, commit, null);

        var options = new GitEmailCreateOptions { SubjectPrefix = "PPPPPATCH" };

        string actual = Encoding.UTF8.GetString(GitEmail.CreateFromDiff(diff, 2, 4, commit.ObjectID, summary, body, commit.Author, options));

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void CommitSubjects()
    {
        const string id = "9264b96c6d104d0e07ae33d3007b6a48246c6f92";

        var options = new GitEmailCreateOptions();
        this.AssertSubjectMatch("[PATCH] Modify some content", id, options);

        options.RerollNumber = 42;
        this.AssertSubjectMatch("[PATCH v42] Modify some content", id, options);

        options.Flags |= GitEmailCreateFlags.AlwaysNumber;
        this.AssertSubjectMatch("[PATCH v42 1/1] Modify some content", id, options);

        options.StartNumber = 9;
        this.AssertSubjectMatch("[PATCH v42 9/9] Modify some content", id, options);

        options.SubjectPrefix = "";
        this.AssertSubjectMatch("[v42 9/9] Modify some content", id, options);

        options.RerollNumber = 0;
        this.AssertSubjectMatch("[9/9] Modify some content", id, options);

        options.StartNumber = 0;
        this.AssertSubjectMatch("[1/1] Modify some content", id, options);

        options.Flags = GitEmailCreateFlags.OmitNumbers;
        this.AssertSubjectMatch("Modify some content", id, options);
    }

    [Fact]
    public void FormatEmailSimple()
    {
        string expected =
                        "From 9264b96c6d104d0e07ae33d3007b6a48246c6f92 Mon Sep 17 00:00:00 2001\n"
            + "From: Jacques Germishuys <jacquesg@striata.com>\n"
            + "Date: Wed, 9 Apr 2014 20:57:01 +0200\n"
            + "Subject: [PATCH] Modify some content\n"
            + "\n"
            + "---\n"
            + " file1.txt | 8 +++++---\n"
            + " 1 file changed, 5 insertions(+), 3 deletions(-)\n"
            + "\n"
            + "diff --git a/file1.txt b/file1.txt\n"
            + "index 94aaae8..af8f41d 100644\n"
            + "--- a/file1.txt\n"
            + "+++ b/file1.txt\n"
            + "@@ -1,15 +1,17 @@\n"
            + " file1.txt\n"
            + " file1.txt\n"
            + "+_file1.txt_\n"
            + " file1.txt\n"
            + " file1.txt\n"
            + " file1.txt\n"
            + " file1.txt\n"
            + "+\n"
            + "+\n"
            + " file1.txt\n"
            + " file1.txt\n"
            + " file1.txt\n"
            + " file1.txt\n"
            + " file1.txt\n"
            + "-file1.txt\n"
            + "-file1.txt\n"
            + "-file1.txt\n"
            + "+_file1.txt_\n"
            + "+_file1.txt_\n"
            + " file1.txt\n"
            + "--\n"
            + Signature + "\n"
            + "\n";

        Assert.Equal(expected, this.FormatEmail("9264b96c6d104d0e07ae33d3007b6a48246c6f92"));
    }

    [Fact]
    public void FormatEmailWithMessage()
    {
        string expected =
                        "From 627e7e12d87e07a83fad5b6bfa25e86ead4a5270 Mon Sep 17 00:00:00 2001\n"
            + "From: Patrick Steinhardt <ps@pks.im>\n"
            + "Date: Tue, 24 Nov 2015 13:34:39 +0100\n"
            + "Subject: [PATCH] Modify content with message\n"
            + "\n"
            + "Modify content of file3.txt by appending a new line. Make this\n"
            + "commit message somewhat longer to test behavior with newlines\n"
            + "embedded in the message body.\n"
            + "\n"
            + "Also test if new paragraphs are included correctly.\n"
            + "---\n"
            + " file3.txt | 1 +\n"
            + " 1 file changed, 1 insertion(+)\n"
            + "\n"
            + "diff --git a/file3.txt b/file3.txt\n"
            + "index 9a2d780..7309653 100644\n"
            + "--- a/file3.txt\n"
            + "+++ b/file3.txt\n"
            + "@@ -3,3 +3,4 @@ file3!\n"
            + " file3\n"
            + " file3\n"
            + " file3\n"
            + "+file3\n"
            + "--\n"
            + Signature + "\n"
            + "\n";

        const string body = "Modify content of file3.txt by appending a new line. Make this\n"
            + "commit message somewhat longer to test behavior with newlines\n"
            + "embedded in the message body.\n"
            + "\n"
            + "Also test if new paragraphs are included correctly.";

        Assert.Equal(expected, this.FormatEmail("627e7e12d87e07a83fad5b6bfa25e86ead4a5270", body: body));
    }

    [Fact]
    public void FormatEmailMultiple()
    {
        string expected =
                        "From 10808fe9c9be5a190c0ba68d1a002233fb363508 Mon Sep 17 00:00:00 2001\n"
            + "From: Jacques Germishuys <jacquesg@striata.com>\n"
            + "Date: Thu, 10 Apr 2014 19:37:05 +0200\n"
            + "Subject: [PATCH 1/2] Added file2.txt file3.txt\n"
            + "\n"
            + "---\n"
            + " file2.txt | 5 +++++\n"
            + " file3.txt | 5 +++++\n"
            + " 2 files changed, 10 insertions(+)\n"
            + " create mode 100644 file2.txt\n"
            + " create mode 100644 file3.txt\n"
            + "\n"
            + "diff --git a/file2.txt b/file2.txt\n"
            + "new file mode 100644\n"
            + "index 0000000..e909123\n"
            + "--- /dev/null\n"
            + "+++ b/file2.txt\n"
            + "@@ -0,0 +1,5 @@\n"
            + "+file2\n"
            + "+file2\n"
            + "+file2\n"
            + "+file2\n"
            + "+file2\n"
            + "diff --git a/file3.txt b/file3.txt\n"
            + "new file mode 100644\n"
            + "index 0000000..9435022\n"
            + "--- /dev/null\n"
            + "+++ b/file3.txt\n"
            + "@@ -0,0 +1,5 @@\n"
            + "+file3\n"
            + "+file3\n"
            + "+file3\n"
            + "+file3\n"
            + "+file3\n"
            + "--\n"
            + Signature + "\n"
            + "\n"
            + "From 873806f6f27e631eb0b23e4b56bea2bfac14a373 Mon Sep 17 00:00:00 2001\n"
            + "From: Jacques Germishuys <jacquesg@striata.com>\n"
            + "Date: Thu, 10 Apr 2014 19:37:36 +0200\n"
            + "Subject: [PATCH 2/2] Modified file2.txt, file3.txt\n"
            + "\n"
            + "---\n"
            + " file2.txt | 2 +-\n"
            + " file3.txt | 2 +-\n"
            + " 2 files changed, 2 insertions(+), 2 deletions(-)\n"
            + "\n"
            + "diff --git a/file2.txt b/file2.txt\n"
            + "index e909123..7aff11d 100644\n"
            + "--- a/file2.txt\n"
            + "+++ b/file2.txt\n"
            + "@@ -1,5 +1,5 @@\n"
            + " file2\n"
            + " file2\n"
            + " file2\n"
            + "-file2\n"
            + "+file2!\n"
            + " file2\n"
            + "diff --git a/file3.txt b/file3.txt\n"
            + "index 9435022..9a2d780 100644\n"
            + "--- a/file3.txt\n"
            + "+++ b/file3.txt\n"
            + "@@ -1,5 +1,5 @@\n"
            + " file3\n"
            + "-file3\n"
            + "+file3!\n"
            + " file3\n"
            + " file3\n"
            + " file3\n"
            + "--\n"
            + Signature + "\n"
            + "\n";

        // The second email is appended to the same buffer
        string actual = this.FormatEmail("10808fe9c9be5a190c0ba68d1a002233fb363508", patchIndex: 1, patchCount: 2)
            + this.FormatEmail("873806f6f27e631eb0b23e4b56bea2bfac14a373", patchIndex: 2, patchCount: 2);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void FormatEmailExcludeMarker()
    {
        string expected =
                        "From 9264b96c6d104d0e07ae33d3007b6a48246c6f92 Mon Sep 17 00:00:00 2001\n"
            + "From: Jacques Germishuys <jacquesg@striata.com>\n"
            + "Date: Wed, 9 Apr 2014 20:57:01 +0200\n"
            + "Subject: Modify some content\n"
            + "\n"
            + "---\n"
            + " file1.txt | 8 +++++---\n"
            + " 1 file changed, 5 insertions(+), 3 deletions(-)\n"
            + "\n"
            + "diff --git a/file1.txt b/file1.txt\n"
            + "index 94aaae8..af8f41d 100644\n"
            + "--- a/file1.txt\n"
            + "+++ b/file1.txt\n"
            + "@@ -1,15 +1,17 @@\n"
            + " file1.txt\n"
            + " file1.txt\n"
            + "+_file1.txt_\n"
            + " file1.txt\n"
            + " file1.txt\n"
            + " file1.txt\n"
            + " file1.txt\n"
            + "+\n"
            + "+\n"
            + " file1.txt\n"
            + " file1.txt\n"
            + " file1.txt\n"
            + " file1.txt\n"
            + " file1.txt\n"
            + "-file1.txt\n"
            + "-file1.txt\n"
            + "-file1.txt\n"
            + "+_file1.txt_\n"
            + "+_file1.txt_\n"
            + " file1.txt\n"
            + "--\n"
            + Signature + "\n"
            + "\n";

        // The exclude-subject-patch-marker option is an empty subject prefix
        var options = new GitEmailCreateOptions { SubjectPrefix = "" };

        Assert.Equal(expected, this.FormatEmail("9264b96c6d104d0e07ae33d3007b6a48246c6f92", options: options));
    }

    [Fact]
    public void FormatEmailInvalidNumber()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => this.FormatEmail("9264b96c6d104d0e07ae33d3007b6a48246c6f92", patchIndex: 2, patchCount: 1));
    }

    [Fact]
    public void FormatEmailModeChange()
    {
        string expected =
                        "From 7ade76dd34bba4733cf9878079f9fd4a456a9189 Mon Sep 17 00:00:00 2001\n"
            + "From: Jacques Germishuys <jacquesg@striata.com>\n"
            + "Date: Thu, 10 Apr 2014 10:05:03 +0200\n"
            + "Subject: [PATCH] Update permissions\n"
            + "\n"
            + "---\n"
            + " file1.txt.renamed | 0\n"
            + " 1 file changed, 0 insertions(+), 0 deletions(-)\n"
            + " mode change 100644 => 100755 file1.txt.renamed\n"
            + "\n"
            + "diff --git a/file1.txt.renamed b/file1.txt.renamed\n"
            + "old mode 100644\n"
            + "new mode 100755\n"
            + "--\n"
            + Signature + "\n"
            + "\n";

        Assert.Equal(expected, this.FormatEmail("7ade76dd34bba4733cf9878079f9fd4a456a9189"));
    }

    [Fact]
    public void FormatEmailRenameAddRemove()
    {
        string expected =
                        "From 6e05acc5a5dab507d91a0a0cc0fb05a3dd98892d Mon Sep 17 00:00:00 2001\n"
            + "From: Jacques Germishuys <jacquesg@striata.com>\n"
            + "Date: Wed, 9 Apr 2014 21:15:56 +0200\n"
            + "Subject: [PATCH] Renamed file1.txt -> file1.txt.renamed\n"
            + "\n"
            + "---\n"
            + " file1.txt         | 17 -----------------\n"
            + " file1.txt.renamed | 17 +++++++++++++++++\n"
            + " 2 files changed, 17 insertions(+), 17 deletions(-)\n"
            + " delete mode 100644 file1.txt\n"
            + " create mode 100644 file1.txt.renamed\n"
            + "\n"
            + "diff --git a/file1.txt b/file1.txt\n"
            + "deleted file mode 100644\n"
            + "index af8f41d..0000000\n"
            + "--- a/file1.txt\n"
            + "+++ /dev/null\n"
            + "@@ -1,17 +0,0 @@\n"
            + "-file1.txt\n"
            + "-file1.txt\n"
            + "-_file1.txt_\n"
            + "-file1.txt\n"
            + "-file1.txt\n"
            + "-file1.txt\n"
            + "-file1.txt\n"
            + "-\n"
            + "-\n"
            + "-file1.txt\n"
            + "-file1.txt\n"
            + "-file1.txt\n"
            + "-file1.txt\n"
            + "-file1.txt\n"
            + "-_file1.txt_\n"
            + "-_file1.txt_\n"
            + "-file1.txt\n"
            + "diff --git a/file1.txt.renamed b/file1.txt.renamed\n"
            + "new file mode 100644\n"
            + "index 0000000..a97157a\n"
            + "--- /dev/null\n"
            + "+++ b/file1.txt.renamed\n"
            + "@@ -0,0 +1,17 @@\n"
            + "+file1.txt\n"
            + "+file1.txt\n"
            + "+_file1.txt_\n"
            + "+file1.txt\n"
            + "+file1.txt\n"
            + "+file1.txt_renamed\n"
            + "+file1.txt\n"
            + "+\n"
            + "+\n"
            + "+file1.txt\n"
            + "+file1.txt\n"
            + "+file1.txt_renamed\n"
            + "+file1.txt\n"
            + "+file1.txt\n"
            + "+_file1.txt_\n"
            + "+_file1.txt_\n"
            + "+file1.txt\n"
            + "--\n"
            + Signature + "\n"
            + "\n";

        Assert.Equal(expected, this.FormatEmail("6e05acc5a5dab507d91a0a0cc0fb05a3dd98892d"));
    }

    [Fact]
    public void FormatEmailMultilineSummary()
    {
        string expected =
                        "From 9264b96c6d104d0e07ae33d3007b6a48246c6f92 Mon Sep 17 00:00:00 2001\n"
            + "From: Jacques Germishuys <jacquesg@striata.com>\n"
            + "Date: Wed, 9 Apr 2014 20:57:01 +0200\n"
            + "Subject: [PATCH] Modify some content\n"
            + "\n"
            + "---\n"
            + " file1.txt | 8 +++++---\n"
            + " 1 file changed, 5 insertions(+), 3 deletions(-)\n"
            + "\n"
            + "diff --git a/file1.txt b/file1.txt\n"
            + "index 94aaae8..af8f41d 100644\n"
            + "--- a/file1.txt\n"
            + "+++ b/file1.txt\n"
            + "@@ -1,15 +1,17 @@\n"
            + " file1.txt\n"
            + " file1.txt\n"
            + "+_file1.txt_\n"
            + " file1.txt\n"
            + " file1.txt\n"
            + " file1.txt\n"
            + " file1.txt\n"
            + "+\n"
            + "+\n"
            + " file1.txt\n"
            + " file1.txt\n"
            + " file1.txt\n"
            + " file1.txt\n"
            + " file1.txt\n"
            + "-file1.txt\n"
            + "-file1.txt\n"
            + "-file1.txt\n"
            + "+_file1.txt_\n"
            + "+_file1.txt_\n"
            + " file1.txt\n"
            + "--\n"
            + Signature + "\n"
            + "\n";

        Assert.Equal(expected, this.FormatEmail("9264b96c6d104d0e07ae33d3007b6a48246c6f92", summary: "Modify some content\nSome extra stuff here"));
    }

    [Fact]
    public void FormatEmailBinary()
    {
        string expected =
                        "From 8d7523f6fcb2404257889abe0d96f093d9f524f9 Mon Sep 17 00:00:00 2001\n"
            + "From: Jacques Germishuys <jacquesg@striata.com>\n"
            + "Date: Sun, 13 Apr 2014 18:10:18 +0200\n"
            + "Subject: [PATCH] Modified binary file\n"
            + "\n"
            + "---\n"
            + " binary.bin | Bin 3 -> 5 bytes\n"
            + " 1 file changed, 0 insertions(+), 0 deletions(-)\n"
            + "\n"
            + "diff --git a/binary.bin b/binary.bin\n"
            + "index bd474b2..9ac35ff 100644\n"
            + "Binary files a/binary.bin and b/binary.bin differ\n"
            + "--\n"
            + Signature + "\n"
            + "\n";

        Assert.Equal(expected, this.FormatEmail("8d7523f6fcb2404257889abe0d96f093d9f524f9", summary: "Modified binary file"));
    }

    [Theory]
    [InlineData(0, "Wed, 9 Apr 2014 20:57:01 +0000")]
    [InlineData(120, "Wed, 9 Apr 2014 22:57:01 +0200")]
    [InlineData(-300, "Wed, 9 Apr 2014 15:57:01 -0500")]
    [InlineData(-330, "Wed, 9 Apr 2014 15:27:01 -0530")]
    [InlineData(345, "Thu, 10 Apr 2014 02:42:01 +0545")]
    public void FormatsDatesLikeRfc2822(int offsetMinutes, string expected)
    {
        // 2014-04-09 20:57:01 UTC; an offset of -0530 is printed as -05-30 here
        var when = new DateTimeOffset(2014, 4, 9, 20, 57, 1, TimeSpan.Zero).ToOffset(TimeSpan.FromMinutes(offsetMinutes));

        Assert.Equal(expected, GitEmail.FormatRfc2822(when));
    }
}
