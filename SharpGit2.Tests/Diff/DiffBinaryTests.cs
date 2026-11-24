using System.Text;

using SharpGit2.Managed.Diff;
using SharpGit2.Managed.Internal;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.Tests.Diff;

/// <summary>
/// Tests of binary patches: the patch text, and the binary data it's made from (its type, inflated length
/// and base85-encoded deflated bytes).
/// </summary>
public class DiffBinaryTests : SharpGit2RepositoryTestBase
{
    private GitRepository Sandbox(string fixture)
    {
        this.InitSandbox(nameof(DiffBinaryTests), null, fixture);
        return this.Repository;
    }

    private GitTree CommitTree(string id)
    {
        var commitId = GitObjectID.Parse(id, GitObjectIDType.SHA1);

        return this.Repository!.Objects.LookupCommit(in commitId).GetTree();
    }

    // The patch of the first delta between two commits (or a commit and the index), printed as a patch and
    // as a diff
    private GitPatch TestPatch(string one, string? two, GitDiffOptions options, string expected)
    {
        var repo = this.Repository!;
        var treeOne = this.CommitTree(one);

        GitTree treeTwo;

        if (two != null)
        {
            treeTwo = this.CommitTree(two);
        }
        else
        {
            var id = repo.Index.WriteTree();
            treeTwo = repo.Objects.LookupTree(in id);
        }

        var diff = GitDiff.TreeToTree(repo, treeOne, treeTwo, options);
        var patch = diff.GetPatch(0)!;

        Assert.Equal(expected, patch.ToText());
        Assert.Equal(expected, diff.ToText(GitDiffFormat.Patch));

        return patch;
    }

    private static void AssertBinaryFile(GitDiffBinaryFile file, GitDiffBinaryType type, long inflatedLength, string base85)
    {
        Assert.Equal(type, file.Type);
        Assert.Equal(inflatedLength, file.InflatedLength);
        Assert.Equal(base85, GitBase85.Encode(file.Data.Span));
    }

    private static GitDiffOptions ShowBinary(GitDiffOptionFlags flags = 0) => new()
    {
        Flags = GitDiffOptionFlags.ShowBinary | flags,
        IdAbbreviation = (ushort)GitObjectID.SHA1HexSize
    };

    [Fact]
    public void AddNormal()
    {
        this.Sandbox("diff_format_email");

        const string expected =
            "diff --git a/binary.bin b/binary.bin\n"
            + "new file mode 100644\n"
            + "index 0000000..bd474b2\n"
            + "Binary files /dev/null and b/binary.bin differ\n";

        var patch = this.TestPatch("873806f6f27e631eb0b23e4b56bea2bfac14a373", "897d3af16ca9e420cd071b1c4541bd2b91d04c8c", new GitDiffOptions(), expected);

        Assert.Equal(GitDeltaType.Added, patch.Delta.Status);
        Assert.True((patch.Delta.Flags & GitDiffFlags.Binary) != 0);
        Assert.False(patch.Binary.ContainsData);
        Assert.Empty(patch.Hunks);
    }

    [Fact]
    public void Add()
    {
        this.Sandbox("diff_format_email");

        const string expected =
            "diff --git a/binary.bin b/binary.bin\n"
            + "new file mode 100644\n"
            + "index 0000000000000000000000000000000000000000..bd474b2519cc15eab801ff851cc7d50f0dee49a1\n"
            + "GIT binary patch\n"
            + "literal 3\n"
            + "Kc${Nk-~s>u4FC%O\n"
            + "\n"
            + "literal 0\n"
            + "Hc$@<O00001\n"
            + "\n";

        var patch = this.TestPatch("873806f6f27e631eb0b23e4b56bea2bfac14a373", "897d3af16ca9e420cd071b1c4541bd2b91d04c8c", ShowBinary(), expected);

        Assert.True(patch.Binary.ContainsData);
        AssertBinaryFile(patch.Binary.NewFile, GitDiffBinaryType.Literal, 3, "c${Nk-~s>u4FC%O");
        AssertBinaryFile(patch.Binary.OldFile, GitDiffBinaryType.Literal, 0, "c$@<O00001");
    }

    [Fact]
    public void ModifyNormal()
    {
        this.Sandbox("diff_format_email");

        const string expected =
            "diff --git a/binary.bin b/binary.bin\n"
            + "index bd474b2..9ac35ff 100644\n"
            + "Binary files a/binary.bin and b/binary.bin differ\n";

        var patch = this.TestPatch("897d3af16ca9e420cd071b1c4541bd2b91d04c8c", "8d7523f6fcb2404257889abe0d96f093d9f524f9", new GitDiffOptions(), expected);

        Assert.Equal(GitDeltaType.Modified, patch.Delta.Status);
        Assert.True((patch.Delta.Flags & GitDiffFlags.Binary) != 0);
        Assert.False(patch.Binary.ContainsData);
    }

    [Fact]
    public void Modify()
    {
        this.Sandbox("diff_format_email");

        // The id length stays at the default here: the full ids come from the binary patch
        const string expected =
            "diff --git a/binary.bin b/binary.bin\n"
            + "index bd474b2519cc15eab801ff851cc7d50f0dee49a1..9ac35ff15cd8864aeafd889e4826a3150f0b06c4 100644\n"
            + "GIT binary patch\n"
            + "literal 5\n"
            + "Mc${NkU}WL~000&M4gdfE\n"
            + "\n"
            + "literal 3\n"
            + "Kc${Nk-~s>u4FC%O\n"
            + "\n";

        var patch = this.TestPatch("897d3af16ca9e420cd071b1c4541bd2b91d04c8c", "8d7523f6fcb2404257889abe0d96f093d9f524f9", new GitDiffOptions { Flags = GitDiffOptionFlags.ShowBinary }, expected);

        AssertBinaryFile(patch.Binary.NewFile, GitDiffBinaryType.Literal, 5, "c${NkU}WL~000&M4gdfE");
        AssertBinaryFile(patch.Binary.OldFile, GitDiffBinaryType.Literal, 3, "c${Nk-~s>u4FC%O");
    }

    [Fact]
    public void DeleteNormal()
    {
        this.Sandbox("diff_format_email");

        const string expected =
            "diff --git a/binary.bin b/binary.bin\n"
            + "deleted file mode 100644\n"
            + "index bd474b2..0000000\n"
            + "Binary files a/binary.bin and /dev/null differ\n";

        var patch = this.TestPatch("897d3af16ca9e420cd071b1c4541bd2b91d04c8c", "873806f6f27e631eb0b23e4b56bea2bfac14a373", new GitDiffOptions(), expected);

        Assert.Equal(GitDeltaType.Deleted, patch.Delta.Status);
        Assert.True((patch.Delta.Flags & GitDiffFlags.Binary) != 0);
        Assert.False(patch.Binary.ContainsData);
    }

    [Fact]
    public void Delete()
    {
        this.Sandbox("diff_format_email");

        const string expected =
            "diff --git a/binary.bin b/binary.bin\n"
            + "deleted file mode 100644\n"
            + "index bd474b2519cc15eab801ff851cc7d50f0dee49a1..0000000000000000000000000000000000000000\n"
            + "GIT binary patch\n"
            + "literal 0\n"
            + "Hc$@<O00001\n"
            + "\n"
            + "literal 3\n"
            + "Kc${Nk-~s>u4FC%O\n"
            + "\n";

        var patch = this.TestPatch("897d3af16ca9e420cd071b1c4541bd2b91d04c8c", "873806f6f27e631eb0b23e4b56bea2bfac14a373", ShowBinary(), expected);

        AssertBinaryFile(patch.Binary.NewFile, GitDiffBinaryType.Literal, 0, "c$@<O00001");
        AssertBinaryFile(patch.Binary.OldFile, GitDiffBinaryType.Literal, 3, "c${Nk-~s>u4FC%O");
    }

    [Fact]
    public void Delta()
    {
        var repo = this.Sandbox("renames");
        var index = repo.Index;

        string path = Path.Combine(this.SandboxPath, "songof7cities.txt");
        File.WriteAllText(path, File.ReadAllText(path).Replace("Cities", "cITIES", StringComparison.Ordinal));

        index.AddByPath("songof7cities.txt");
        index.Write();

        const string expected =
            "diff --git a/songof7cities.txt b/songof7cities.txt\n"
            + "index 4210ffd5c390b21dd5483375e75288dea9ede512..cc84ec183351c9944ed90a619ca08911924055b5 100644\n"
            + "GIT binary patch\n"
            + "delta 198\n"
            + "zc$}LmI8{(0BqLQJI6p64AwNwaIJGP_Pa)Ye#M3o+qJ$<Jl;sX*mF<MGCYv&*L7AHu\n"
            + "zGA1*^gt?gYVN82wTbPO_W)+x<&1+cP;HrPHR>PQ;Y(X&QMK*C5^Br3bjG4d=XI^5@\n"
            + "JfH567LIG)KJdFSV\n"
            + "\n"
            + "delta 198\n"
            + "zc$}LmI8{(0BqLQJI6p64AwNwaIJGP_Pr*5}Br~;mqJ$<Jl;sX*mF<MGCYv&*L7AHu\n"
            + "zGA1*^gt?gYVN82wTbPO_W)+x<&1+cP;HrPHR>PQ;Y(X&QMK*C5^Br3bjG4d=XI^5@\n"
            + "JfH567LIF3FM2!Fd\n"
            + "\n";

        var patch = this.TestPatch("19dd32dfb1520a64e5bbaae8dce6ef423dfa2f13", null, ShowBinary(GitDiffOptionFlags.ForceBinary), expected);

        AssertBinaryFile(
            patch.Binary.NewFile,
            GitDiffBinaryType.Delta,
            198,
            "c$}LmI8{(0BqLQJI6p64AwNwaIJGP_Pa)Ye#M3o+qJ$<Jl;sX*mF<MGCYv&*L7AHu"
            + "GA1*^gt?gYVN82wTbPO_W)+x<&1+cP;HrPHR>PQ;Y(X&QMK*C5^Br3bjG4d=XI^5@"
            + "fH567LIG)KJdFSV");
        AssertBinaryFile(
            patch.Binary.OldFile,
            GitDiffBinaryType.Delta,
            198,
            "c$}LmI8{(0BqLQJI6p64AwNwaIJGP_Pr*5}Br~;mqJ$<Jl;sX*mF<MGCYv&*L7AHu"
            + "GA1*^gt?gYVN82wTbPO_W)+x<&1+cP;HrPHR>PQ;Y(X&QMK*C5^Br3bjG4d=XI^5@"
            + "fH567LIF3FM2!Fd");
    }

    private const string KiplingAppend =
        "diff --git a/untimely.txt b/untimely.txt\n"
        + "index 9a69d960ae94b060f56c2a8702545e2bb1abb935..1111d4f11f4b35bf6759e0fb714fe09731ef0840 100644\n"
        + "GIT binary patch\n"
        + "delta 32\n"
        + "nc%1vf+QYWt3zLL@hC)e3Vu?a>QDRl4f_G*?PG(-ZA}<#J$+QbW\n"
        + "\n"
        + "delta 7\n"
        + "Oc%18D`@*{63ljhg(E~C7\n"
        + "\n";

    // delta 32 (the new side), then delta 7 (the old side)
    private static void AssertKiplingAppend(GitPatch patch)
    {
        Assert.Equal("untimely.txt", patch.Delta.NewFile.Path);
        Assert.Equal(GitObjectID.Parse("9a69d960ae94b060f56c2a8702545e2bb1abb935", GitObjectIDType.SHA1), patch.Delta.OldFile.Id);
        Assert.Equal(GitObjectID.Parse("1111d4f11f4b35bf6759e0fb714fe09731ef0840", GitObjectIDType.SHA1), patch.Delta.NewFile.Id);

        AssertBinaryFile(patch.Binary.NewFile, GitDiffBinaryType.Delta, 32, "c%1vf+QYWt3zLL@hC)e3Vu?a>QDRl4f_G*?PG(-ZA}<#J$+QbW");
        AssertBinaryFile(patch.Binary.OldFile, GitDiffBinaryType.Delta, 7, "c%18D`@*{63ljhg(E~C7");
    }

    [Fact]
    public void DeltaAppend()
    {
        var repo = this.Sandbox("renames");
        var index = repo.Index;

        File.AppendAllText(Path.Combine(this.SandboxPath, "untimely.txt"), "Oh that crazy Kipling!\r\n");
        index.AddByPath("untimely.txt");
        index.Write();

        AssertKiplingAppend(this.TestPatch("19dd32dfb1520a64e5bbaae8dce6ef423dfa2f13", null, ShowBinary(GitDiffOptionFlags.ForceBinary), KiplingAppend));
    }

    [Fact]
    public void EmptyForNoDiff()
    {
        var repo = this.Sandbox("renames");

        var tree = this.CommitTree("19dd32dfb1520a64e5bbaae8dce6ef423dfa2f13");
        var diff = GitDiff.TreeToTree(repo, tree, tree, ShowBinary(GitDiffOptionFlags.ForceBinary));

        Assert.Empty(diff);
        Assert.Empty(diff.EnumeratePatches());
        Assert.Equal("", diff.ToText(GitDiffFormat.Patch));
    }

    [Fact]
    public void IndexToWorkDir()
    {
        var repo = this.Sandbox("renames");
        var index = repo.Index;
        var options = ShowBinary(GitDiffOptionFlags.ForceBinary);

        File.AppendAllText(Path.Combine(this.SandboxPath, "untimely.txt"), "Oh that crazy Kipling!\r\n");

        var diff = GitDiff.IndexToWorkDir(repo, index, options);
        var patch = diff.GetPatch(0)!;
        AssertKiplingAppend(patch);
        Assert.Equal(KiplingAppend, patch.ToText());

        index.AddByPath("untimely.txt");
        index.Write();

        AssertKiplingAppend(this.TestPatch("19dd32dfb1520a64e5bbaae8dce6ef423dfa2f13", null, options, KiplingAppend));
    }

    [Fact]
    public void PrintPatchFromDiff()
    {
        var repo = this.Sandbox("renames");

        File.AppendAllText(Path.Combine(this.SandboxPath, "untimely.txt"), "Oh that crazy Kipling!\r\n");

        var diff = GitDiff.IndexToWorkDir(repo, repo.Index, ShowBinary(GitDiffOptionFlags.ForceBinary));

        // Prints the hunk header of each line in a hunk, then the line's content (without its origin)
        var actual = new StringBuilder();

        foreach (var printed in diff.Print(GitDiffFormat.Patch))
        {
            if (printed.Hunk != null)
            {
                actual.Append(printed.Hunk.Header);
            }

            actual.Append(printed.Line.ToString());
        }

        Assert.Equal(KiplingAppend, actual.ToString());
    }

    [Fact]
    public void PrintPatchFromDiffFromBuffer()
    {
        var diff = GitDiff.Parse(PatchCommon.PatchBinaryLiteral);

        var actual = new StringBuilder();

        foreach (var printed in diff.Print(GitDiffFormat.Patch))
        {
            if (printed.Hunk != null)
            {
                actual.Append(printed.Hunk.Header);
            }

            actual.Append(printed.Line.ToString());
        }

        Assert.Equal(PatchCommon.PatchBinaryLiteral, actual.ToString());
    }

    [Fact]
    public void BlobToBlob()
    {
        var repo = this.Sandbox("renames");
        var index = repo.Index;

        File.AppendAllText(Path.Combine(this.SandboxPath, "untimely.txt"), "Oh that crazy Kipling!\r\n");
        index.AddByPath("untimely.txt");
        index.Write();

        var oldId = GitObjectID.Parse("9a69d960ae94b060f56c2a8702545e2bb1abb935", GitObjectIDType.SHA1);
        var newId = GitObjectID.Parse("1111d4f11f4b35bf6759e0fb714fe09731ef0840", GitObjectIDType.SHA1);

        var patch = GitPatch.FromBlobs(
            repo.Objects.LookupBlob(in oldId),
            "untimely.txt",
            repo.Objects.LookupBlob(in newId),
            "untimely.txt",
            ShowBinary(GitDiffOptionFlags.ForceBinary));

        // Only the binary callback: no hunks or lines
        Assert.Empty(patch.Hunks);
        Assert.Equal("untimely.txt", patch.Delta.OldFile.Path);
        AssertKiplingAppend(patch);
    }
}
