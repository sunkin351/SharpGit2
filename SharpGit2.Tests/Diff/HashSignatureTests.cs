using System.Text;

using SharpGit2.Managed.Diff;

namespace SharpGit2.Managed.Tests.Diff;

/// <summary>
/// Tests of the file hash signatures used for similarity.
/// </summary>
public class HashSignatureTests
{
    private const string SimilarityTestData1 =
        "000\n001\n002\n003\n004\n005\n006\n007\n008\n009\n"
        + "010\n011\n012\n013\n014\n015\n016\n017\n018\n019\n"
        + "020\n021\n022\n023\n024\n025\n026\n027\n028\n029\n"
        + "030\n031\n032\n033\n034\n035\n036\n037\n038\n039\n"
        + "040\n041\n042\n043\n044\n045\n046\n047\n048\n049\n";

    private static GitHashSignature Create(string text, GitHashSignatureOptions options = GitHashSignatureOptions.Normal)
        => GitHashSignature.Create(Encoding.UTF8.GetBytes(text), options);

    [Fact]
    public void SimilarityMetric()
    {
        // In the first case, data is compared to itself, for a 100% match
        var a = Create(SimilarityTestData1);
        var b = Create(SimilarityTestData1);
        Assert.Equal(100, GitHashSignature.Compare(a, b));

        // How much does changing a single byte magnify?
        b = Create(
            "000\n001\n002\n003\n004\n005\n006\n007\n008\n009\n"
            + "010\n011\n012\n013\n014\n015\n016\n017\n018\n019\n"
            + "x020x\n021\n022\n023\n024\n025\n026\n027\n028\n029\n"
            + "030\n031\n032\n033\n034\n035\n036\n037\n038\n039\n"
            + "040\n041\n042\n043\n044\n045\n046\n047\n048\n049\n");
        Assert.InRange(GitHashSignature.Compare(a, b), 95, 100);

        // Data compared to a superset of itself: 20% lines added ~= 10% lines changed
        b = Create(SimilarityTestData1 + "050\n051\n052\n053\n054\n055\n056\n057\n058\n059\n");
        Assert.InRange(GitHashSignature.Compare(a, b), 85, 95);

        // About half of the original data kept, and half new: 50% lines changed
        b = Create(
            "000\n001\n002\n003\n004\n005\n006\n007\n008\n009\n"
            + "010\n011\n012\n013\n014\n015\n016\n017\n018\n019\n"
            + "020x\n021\n022\n023\n024\n"
            + "x25\nx26\nx27\nx28\nx29\n"
            + "x30\nx31\nx32\nx33\nx34\nx35\nx36\nx37\nx38\nx39\n"
            + "x40\nx41\nx42\nx43\nx44\nx45\nx46\nx47\nx48\nx49\n");
        Assert.InRange(GitHashSignature.Compare(a, b), 40, 60);

        // Lastly, file contents can be hashed as well
        string path = Path.Combine(Path.GetTempPath(), $"sharpgit2-hashsig-{Guid.NewGuid():N}");

        try
        {
            File.WriteAllText(path, SimilarityTestData1);
            b = GitHashSignature.CreateFromFile(path);

            Assert.Equal(100, GitHashSignature.Compare(a, b));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void SimilarityMetricWhitespace()
    {
        const string tabbed =
            "\tfor (s = 0; s < sizeof(sep) / sizeof(char); ++s) {\n"
            + "\t\tseparator = sep[s];\n"
            + "\t\texpect = expect_values[s];\n"
            + "\n"
            + "\t\tfor (j = 0; j < sizeof(b) / sizeof(char*); ++j) {\n"
            + "\t\t\tfor (i = 0; i < sizeof(a) / sizeof(char*); ++i) {\n"
            + "\t\t\t\tgit_str_join(&buf, separator, a[i], b[j]);\n"
            + "\t\t\t\tcl_assert_equal_s(*expect, buf.ptr);\n"
            + "\t\t\t\texpect++;\n"
            + "\t\t\t}\n"
            + "\t\t}\n"
            + "\t}\n";
        const string spaced =
            "   for (s = 0; s < sizeof(sep) / sizeof(char); ++s) {\n"
            + "       separator = sep[s];\n"
            + "       expect = expect_values[s];\n"
            + "\n"
            + "       for (j = 0; j < sizeof(b) / sizeof(char*); ++j) {\n"
            + "           for (i = 0; i < sizeof(a) / sizeof(char*); ++i) {\n"
            + "               git_str_join(&buf, separator, a[i], b[j]);\n"
            + "               cl_assert_equal_s(*expect, buf.ptr);\n"
            + "               expect++;\n"
            + "           }\n"
            + "       }\n"
            + "   }\n";
        const string crlfSpaced2 =
            "  for (s = 0; s < sizeof(sep) / sizeof(char); ++s) {\r\n"
            + "    separator = sep[s];\r\n"
            + "    expect = expect_values[s];\r\n"
            + "\r\n"
            + "    for (j = 0; j < sizeof(b) / sizeof(char*); ++j) {\r\n"
            + "      for (i = 0; i < sizeof(a) / sizeof(char*); ++i) {\r\n"
            + "        git_str_join(&buf, separator, a[i], b[j]);\r\n"
            + "        cl_assert_equal_s(*expect, buf.ptr);\r\n"
            + "        expect++;\r\n"
            + "      }\r\n"
            + "    }\r\n"
            + "  }\r\n";
        string[] text = [tabbed, spaced, crlfSpaced2];

        // Variations of code with whitespace changes
        for (var option = GitHashSignatureOptions.Normal; option <= GitHashSignatureOptions.SmartWhitespace; ++option)
        {
            for (int i = 0; i < 3; ++i)
            {
                for (int j = 0; j < 3; ++j)
                {
                    var a = Create(text[i], option);
                    var b = Create(text[j], option);

                    int similarity = GitHashSignature.Compare(a, b);

                    if (option == GitHashSignatureOptions.Normal)
                    {
                        if (i == j)
                        {
                            Assert.Equal(100, similarity);
                        }
                        else
                        {
                            // Pretty different
                            Assert.InRange(similarity, 0, 30);
                        }
                    }
                    else
                    {
                        Assert.Equal(100, similarity);
                    }
                }
            }
        }
    }

    [Fact]
    public void SmallDataNeedsTheOption()
    {
        // Fewer than 4 runs aren't enough without AllowSmallFiles
        Assert.Throws<GitException>(() => Create("a\nb\nc\n"));
        Assert.Equal(100, GitHashSignature.Compare(Create("a\nb\nc\n", GitHashSignatureOptions.AllowSmallFiles), Create("a\nb\nc\n", GitHashSignatureOptions.AllowSmallFiles)));
    }
}
