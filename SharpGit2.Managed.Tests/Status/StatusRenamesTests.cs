using System.Text;

using SharpGit2.Managed.Checkout;
using SharpGit2.Managed.Index;
using SharpGit2.Managed.Internal;
using SharpGit2.Managed.Status;

namespace SharpGit2.Managed.Tests.Status;

/// <summary>
/// Rename status tests.
/// </summary>
/// <remarks>
/// The precomposed unicode tests only run on Apple platforms, where precomposing happens; like core git, precomposing
/// is Apple-only here too. Elsewhere, <see cref="PrecomposeIgnoredOnOtherPlatforms"/> checks git's behavior instead.
/// </remarks>
public class StatusRenamesTests : StatusTestBase
{
    private readonly GitRepository repo;

    public StatusRenamesTests()
    {
        this.repo = this.Sandbox("renames");

        this.repo.Config.Set("core.autocrlf", false);
    }

    private void RenameFile(string from, string to, string? extra = null)
    {
        File.Move(this.P(from), this.P(to));

        if (extra != null)
        {
            this.AppendFile(to, extra);
        }
    }

    private void RenameAndEditFile(string from, string to) => this.RenameFile(from, to, "Added at the end to keep similarity!");

    private static void CheckStatus(GitStatusList list, params (GitStatusFlags Status, string? OldName, string? NewName)[] expected)
    {
        Assert.Equal(expected.Length, list.Count);

        for (int i = 0; i < expected.Length; i++)
        {
            var actual = list[i];

            string? oldName = actual.HeadToIndex?.OldFile.Path ?? actual.IndexToWorkDir?.OldFile.Path;
            string? newName = actual.IndexToWorkDir?.NewFile.Path ?? actual.HeadToIndex?.NewFile.Path;

            Assert.Equal(expected[i].Status, actual.Status);
            Assert.Equal(expected[i].OldName, oldName);

            if ((actual.Status & (GitStatusFlags.IndexRenamed | GitStatusFlags.WorkTreeRenamed)) != 0)
            {
                Assert.Equal(expected[i].NewName, newName);
            }
        }
    }

    private GitStatusList Status(GitStatusOptionFlags flags) => this.repo.GetStatus(new GitStatusOptions { Flags = flags });

    private void Stage(string[] remove, string[] add)
    {
        var index = this.repo.Index;

        foreach (string path in remove)
        {
            index.RemoveByPath(path);
        }

        foreach (string path in add)
        {
            index.AddByPath(path);
        }

        index.Write();
    }

    [Fact]
    public void HeadToIndexOne()
    {
        this.RenameFile("ikeepsix.txt", "newname.txt");
        this.Stage(["ikeepsix.txt"], ["newname.txt"]);

        CheckStatus(this.Status(GitStatusOptionFlags.RenamesHeadToIndex),
            (GitStatusFlags.IndexRenamed, "ikeepsix.txt", "newname.txt"));
    }

    [Fact]
    public void HeadToIndexTwo()
    {
        this.RenameFile("ikeepsix.txt", "ddd.txt");
        this.RenameAndEditFile("sixserving.txt", "aaa.txt");
        this.RenameFile("songof7cities.txt", "ccc.txt");
        this.RenameAndEditFile("untimely.txt", "bbb.txt");

        this.Stage(
            ["ikeepsix.txt", "sixserving.txt", "songof7cities.txt", "untimely.txt"],
            ["ddd.txt", "aaa.txt", "ccc.txt", "bbb.txt"]);

        CheckStatus(this.Status(GitStatusOptionFlags.RenamesHeadToIndex),
            (GitStatusFlags.IndexRenamed | GitStatusFlags.IndexModified, "sixserving.txt", "aaa.txt"),
            (GitStatusFlags.IndexRenamed | GitStatusFlags.IndexModified, "untimely.txt", "bbb.txt"),
            (GitStatusFlags.IndexRenamed, "songof7cities.txt", "ccc.txt"),
            (GitStatusFlags.IndexRenamed, "ikeepsix.txt", "ddd.txt"));
    }

    private void SwapIKeepSixAndSixServing()
    {
        this.RenameFile("ikeepsix.txt", "_temp_.txt");
        this.RenameFile("sixserving.txt", "ikeepsix.txt");
        this.RenameFile("_temp_.txt", "sixserving.txt");
    }

    [Fact]
    public void HeadToIndexNoRenameFromRewrite()
    {
        this.SwapIKeepSixAndSixServing();
        this.Stage([], ["ikeepsix.txt", "sixserving.txt"]);

        CheckStatus(this.Status(GitStatusOptionFlags.RenamesHeadToIndex),
            (GitStatusFlags.IndexModified, "ikeepsix.txt", "ikeepsix.txt"),
            (GitStatusFlags.IndexModified, "sixserving.txt", "sixserving.txt"));
    }

    [Fact]
    public void HeadToIndexRenameFromRewrite()
    {
        this.SwapIKeepSixAndSixServing();
        this.Stage([], ["ikeepsix.txt", "sixserving.txt"]);

        CheckStatus(this.Status(GitStatusOptionFlags.RenamesHeadToIndex | GitStatusOptionFlags.RenamesFromRewrites),
            (GitStatusFlags.IndexRenamed, "sixserving.txt", "ikeepsix.txt"),
            (GitStatusFlags.IndexRenamed, "ikeepsix.txt", "sixserving.txt"));
    }

    [Fact]
    public void IndexToWorkDirOne()
    {
        this.RenameFile("ikeepsix.txt", "newname.txt");

        CheckStatus(this.Status(GitStatusOptionFlags.IncludeUntracked | GitStatusOptionFlags.RenamesIndexToWorkDir),
            (GitStatusFlags.WorkTreeRenamed, "ikeepsix.txt", "newname.txt"));
    }

    [Fact]
    public void IndexToWorkDirTwo()
    {
        this.RenameFile("ikeepsix.txt", "ddd.txt");
        this.RenameAndEditFile("sixserving.txt", "aaa.txt");
        this.RenameFile("songof7cities.txt", "ccc.txt");
        this.RenameAndEditFile("untimely.txt", "bbb.txt");

        CheckStatus(this.Status(GitStatusOptionFlags.IncludeUntracked | GitStatusOptionFlags.RenamesIndexToWorkDir),
            (GitStatusFlags.WorkTreeRenamed | GitStatusFlags.WorkTreeModified, "sixserving.txt", "aaa.txt"),
            (GitStatusFlags.WorkTreeRenamed | GitStatusFlags.WorkTreeModified, "untimely.txt", "bbb.txt"),
            (GitStatusFlags.WorkTreeRenamed, "songof7cities.txt", "ccc.txt"),
            (GitStatusFlags.WorkTreeRenamed, "ikeepsix.txt", "ddd.txt"));
    }

    [Fact]
    public void IndexToWorkDirRenameFromRewrite()
    {
        this.SwapIKeepSixAndSixServing();

        CheckStatus(this.Status(GitStatusOptionFlags.RenamesIndexToWorkDir | GitStatusOptionFlags.RenamesFromRewrites),
            (GitStatusFlags.WorkTreeRenamed, "sixserving.txt", "ikeepsix.txt"),
            (GitStatusFlags.WorkTreeRenamed, "ikeepsix.txt", "sixserving.txt"));
    }

    private const GitStatusOptionFlags BothFlags = GitStatusOptionFlags.IncludeUntracked
        | GitStatusOptionFlags.RenamesHeadToIndex
        | GitStatusOptionFlags.RenamesIndexToWorkDir;

    [Fact]
    public void BothOne()
    {
        this.RenameFile("ikeepsix.txt", "newname-index.txt");
        this.Stage(["ikeepsix.txt"], ["newname-index.txt"]);

        this.RenameFile("newname-index.txt", "newname-workdir.txt");

        CheckStatus(this.Status(BothFlags),
            (GitStatusFlags.IndexRenamed | GitStatusFlags.WorkTreeRenamed, "ikeepsix.txt", "newname-workdir.txt"));
    }

    [Fact]
    public void BothTwo()
    {
        this.RenameAndEditFile("ikeepsix.txt", "ikeepsix-index.txt");
        this.RenameAndEditFile("sixserving.txt", "sixserving-index.txt");
        this.RenameFile("untimely.txt", "untimely-index.txt");

        this.Stage(
            ["ikeepsix.txt", "sixserving.txt", "untimely.txt"],
            ["ikeepsix-index.txt", "sixserving-index.txt", "untimely-index.txt"]);

        this.RenameAndEditFile("ikeepsix-index.txt", "ikeepsix-both.txt");
        this.RenameAndEditFile("songof7cities.txt", "songof7cities-workdir.txt");
        this.RenameFile("untimely-index.txt", "untimely-both.txt");

        CheckStatus(this.Status(BothFlags),
            (GitStatusFlags.IndexRenamed | GitStatusFlags.IndexModified | GitStatusFlags.WorkTreeRenamed | GitStatusFlags.WorkTreeModified,
                "ikeepsix.txt", "ikeepsix-both.txt"),
            (GitStatusFlags.IndexRenamed | GitStatusFlags.IndexModified, "sixserving.txt", "sixserving-index.txt"),
            (GitStatusFlags.WorkTreeRenamed | GitStatusFlags.WorkTreeModified, "songof7cities.txt", "songof7cities-workdir.txt"),
            (GitStatusFlags.IndexRenamed | GitStatusFlags.WorkTreeRenamed, "untimely.txt", "untimely-both.txt"));
    }

    [Fact]
    public void BothRenameFromRewrite()
    {
        this.RenameFile("ikeepsix.txt", "_temp_.txt");
        this.RenameFile("sixserving.txt", "ikeepsix.txt");
        this.RenameFile("songof7cities.txt", "sixserving.txt");
        this.RenameFile("_temp_.txt", "songof7cities.txt");

        this.Stage([], ["ikeepsix.txt", "sixserving.txt", "songof7cities.txt"]);

        this.RenameFile("songof7cities.txt", "_temp_.txt");
        this.RenameFile("ikeepsix.txt", "songof7cities.txt");
        this.RenameFile("sixserving.txt", "ikeepsix.txt");
        this.RenameFile("_temp_.txt", "sixserving.txt");

        CheckStatus(this.Status(BothFlags | GitStatusOptionFlags.RenamesFromRewrites),
            (GitStatusFlags.IndexRenamed | GitStatusFlags.WorkTreeRenamed, "songof7cities.txt", "ikeepsix.txt"),
            (GitStatusFlags.IndexRenamed | GitStatusFlags.WorkTreeRenamed, "ikeepsix.txt", "sixserving.txt"),
            (GitStatusFlags.IndexRenamed | GitStatusFlags.WorkTreeRenamed, "sixserving.txt", "songof7cities.txt"));
    }

    [Fact]
    public void RewritesOnlyForRenames()
    {
        this.MakeFile("ikeepsix.txt", string.Concat(Enumerable.Repeat("This is enough content for the file to be rewritten.\n", 16)));

        CheckStatus(this.Status(BothFlags | GitStatusOptionFlags.RenamesFromRewrites),
            (GitStatusFlags.WorkTreeModified, "ikeepsix.txt", "ikeepsix.txt"));
    }

    [Fact]
    public void BothCaseChangeOne()
    {
        bool ignoreCase = IgnoreCase(this.repo);

        this.RenameFile("ikeepsix.txt", "IKeepSix.txt");
        this.Stage(["ikeepsix.txt"], ["IKeepSix.txt"]);

        // The change only matters on a case-sensitive file system; it has no effect on a case-insensitive one.
        this.RenameFile("IKeepSix.txt", "IKEEPSIX.txt");

        var list = this.Status(BothFlags);

        if (ignoreCase)
        {
            CheckStatus(list, (GitStatusFlags.IndexRenamed, "ikeepsix.txt", "IKeepSix.txt"));
        }
        else
        {
            CheckStatus(list, (GitStatusFlags.IndexRenamed | GitStatusFlags.WorkTreeRenamed, "ikeepsix.txt", "IKEEPSIX.txt"));
        }
    }

    [Fact]
    public void BothCaseChangeTwo()
    {
        bool ignoreCase = IgnoreCase(this.repo);

        this.RenameAndEditFile("ikeepsix.txt", "IKeepSix.txt");
        this.RenameAndEditFile("sixserving.txt", "sixserving.txt");
        this.RenameFile("songof7cities.txt", "songof7.txt");
        this.RenameFile("untimely.txt", "untimelier.txt");

        this.Stage(
            ["ikeepsix.txt", "sixserving.txt", "songof7cities.txt", "untimely.txt"],
            ["IKeepSix.txt", "sixserving.txt", "songof7.txt", "untimelier.txt"]);

        this.RenameAndEditFile("IKeepSix.txt", "ikeepsix.txt");
        this.RenameFile("sixserving.txt", "SixServing.txt");
        this.RenameAndEditFile("songof7.txt", "SONGOF7.txt");
        this.RenameFile("untimelier.txt", "untimeliest.txt");

        var list = this.Status(BothFlags);

        if (ignoreCase)
        {
            CheckStatus(list,
                (GitStatusFlags.IndexRenamed | GitStatusFlags.IndexModified | GitStatusFlags.WorkTreeModified, "ikeepsix.txt", "IKeepSix.txt"),
                (GitStatusFlags.IndexModified, "sixserving.txt", "sixserving.txt"),
                (GitStatusFlags.IndexRenamed | GitStatusFlags.WorkTreeModified, "songof7cities.txt", "songof7.txt"),
                (GitStatusFlags.IndexRenamed | GitStatusFlags.WorkTreeRenamed, "untimely.txt", "untimeliest.txt"));
        }
        else
        {
            CheckStatus(list,
                (GitStatusFlags.IndexRenamed | GitStatusFlags.WorkTreeModified | GitStatusFlags.WorkTreeRenamed, "songof7cities.txt", "SONGOF7.txt"),
                (GitStatusFlags.IndexModified | GitStatusFlags.WorkTreeRenamed, "sixserving.txt", "SixServing.txt"),
                (GitStatusFlags.IndexRenamed | GitStatusFlags.IndexModified | GitStatusFlags.WorkTreeRenamed | GitStatusFlags.WorkTreeModified,
                    "ikeepsix.txt", "ikeepsix.txt"),
                (GitStatusFlags.IndexRenamed | GitStatusFlags.WorkTreeRenamed, "untimely.txt", "untimeliest.txt"));
        }
    }

    [Fact]
    public void ZeroByteFileDoesNotFail()
    {
        File.Delete(this.P("ikeepsix.txt"));
        this.MakeFile("zerobyte.txt", "");

        // The show index-and-workdir flag is also set; it is 0, so this changes nothing
        var flags = GitStatusOptionFlags.RenamesFromRewrites
            | GitStatusOptionFlags.RenamesHeadToIndex
            | GitStatusOptionFlags.RenamesIndexToWorkDir
            | GitStatusOptionFlags.IncludeIgnored
            | GitStatusOptionFlags.IncludeUntracked
            | GitStatusOptionFlags.RecurseUntrackedDirectories
            | GitStatusOptionFlags.RecurseIgnoredDirectories;

        CheckStatus(this.Status(flags),
            (GitStatusFlags.WorkTreeDeleted, "ikeepsix.txt", "ikeepsix.txt"),
            (GitStatusFlags.WorkTreeNew, "zerobyte.txt", "zerobyte.txt"));
    }

    private static readonly string Nfc = Encoding.UTF8.GetString([0xC3, 0x85, 0x73, 0x74, 0x72, 0xC3, 0xB6, 0x6D]);
    private static readonly string Nfd = Encoding.UTF8.GetString([0x41, 0xCC, 0x8A, 0x73, 0x74, 0x72, 0x6F, 0xCC, 0x88, 0x6D]);

    // Creates a file in NFD (canonically decomposed) form. When core.precomposeunicode is false, paths are returned
    // in NFD, but when it's true, they are returned precomposed (in NFC).
    private static void SkipUnlessPrecomposeSupported()
    {
        Assert.SkipUnless(GitPath.PrecomposeUnicodeSupported, "precomposed unicode is only supported on Apple platforms (native: GIT_I18N_ICONV)");
    }

    [Fact]
    public void PrecomposedUnicodeRename()
    {
        SkipUnlessPrecomposeSupported();
        this.RenameFile("sixserving.txt", Nfd);

        var flags = GitStatusOptionFlags.IncludeUntracked;

        this.repo.Config.Set("core.precomposeunicode", false);

        CheckStatus(this.Status(flags),
            (GitStatusFlags.WorkTreeNew, Nfd, null),
            (GitStatusFlags.WorkTreeDeleted, "sixserving.txt", null));

        flags |= GitStatusOptionFlags.RenamesIndexToWorkDir;

        CheckStatus(this.Status(flags), (GitStatusFlags.WorkTreeRenamed, "sixserving.txt", Nfd));

        this.repo.Config.Set("core.precomposeunicode", true);

        flags &= ~GitStatusOptionFlags.RenamesIndexToWorkDir;

        CheckStatus(this.Status(flags),
            (GitStatusFlags.WorkTreeDeleted, "sixserving.txt", null),
            (GitStatusFlags.WorkTreeNew, Nfc, null));

        flags |= GitStatusOptionFlags.RenamesIndexToWorkDir;

        CheckStatus(this.Status(flags), (GitStatusFlags.WorkTreeRenamed, "sixserving.txt", Nfc));
    }

    [Fact]
    public void PrecomposedUnicodeToggleIsRename()
    {
        SkipUnlessPrecomposeSupported();
        this.repo.Config.Set("core.precomposeunicode", false);
        this.RenameFile("ikeepsix.txt", Nfd);

        this.Stage(["ikeepsix.txt"], [Nfd]);

        CheckStatus(this.Status(BothFlags), (GitStatusFlags.IndexRenamed, "ikeepsix.txt", Nfd));

        CommitFromIndex(this.repo, 0, "commit nfd");

        Assert.Empty(this.Status(BothFlags));

        this.repo.Config.Set("core.precomposeunicode", true);

        CheckStatus(this.Status(BothFlags), (GitStatusFlags.WorkTreeRenamed, Nfd, Nfc));

        this.Stage([Nfd], [Nfc]);

        CheckStatus(this.Status(BothFlags), (GitStatusFlags.IndexRenamed, Nfd, Nfc));

        this.repo.Config.Set("core.precomposeunicode", false);

        CheckStatus(this.Status(BothFlags), (GitStatusFlags.IndexRenamed | GitStatusFlags.WorkTreeRenamed, Nfd, Nfd));
    }

    // Core git (2.56, Linux) ignores core.precomposeunicode off macOS: git add of an NFD file with it set to true
    // stores the NFD name, and status reports it as is.
    [Fact]
    public void PrecomposeIgnoredOnOtherPlatforms()
    {
        Assert.SkipWhen(GitPath.PrecomposeUnicodeSupported, "precomposed unicode is supported on this platform");

        this.repo.Config.Set("core.precomposeunicode", true);
        this.RenameFile("sixserving.txt", Nfd);

        CheckStatus(this.Status(GitStatusOptionFlags.IncludeUntracked),
            (GitStatusFlags.WorkTreeNew, Nfd, null),
            (GitStatusFlags.WorkTreeDeleted, "sixserving.txt", null));

        this.Stage(["sixserving.txt"], [Nfd]);

        CheckStatus(this.Status(BothFlags), (GitStatusFlags.IndexRenamed, "sixserving.txt", Nfd));
    }

    [Fact]
    public void RenameThreshold()
    {
        this.RenameFile("ikeepsix.txt", "newname.txt", "Line 1\nLine 2\nLine 3\nLine 4\nLine 5\nLine 6\nLine 7\nLine 8\nLine 9\n");

        var options = new GitStatusOptions
        {
            Flags = GitStatusOptionFlags.RenamesIndexToWorkDir | GitStatusOptionFlags.IncludeUntracked
        };

        // Default threshold
        CheckStatus(this.repo.GetStatus(options),
            (GitStatusFlags.WorkTreeRenamed | GitStatusFlags.WorkTreeModified, "ikeepsix.txt", "newname.txt"));

        // Threshold set to 90
        options.RenameThreshold = 90;

        CheckStatus(this.repo.GetStatus(options),
            (GitStatusFlags.WorkTreeDeleted, "ikeepsix.txt", null),
            (GitStatusFlags.WorkTreeNew, "newname.txt", null));

        // Threshold set to 25
        options.RenameThreshold = 25;

        CheckStatus(this.repo.GetStatus(options),
            (GitStatusFlags.WorkTreeRenamed | GitStatusFlags.WorkTreeModified, "ikeepsix.txt", "newname.txt"));
    }

    [Fact]
    public void CaseInsensitiveHeadToIndexAndIndexToWorkDir()
    {
        // Check out the correct branch
        this.repo.References.Create("HEAD", "refs/heads/case-insensitive-status", true);
        Assert.True(this.repo.CheckoutHead(new GitCheckoutOptions { Strategy = GitCheckoutStrategy.Force }));

        var index = this.repo.Index;

        // Stage the rename of sixserving.txt and the deletion of Wow.txt
        this.RenameFile("sixserving.txt", "sixserving-renamed.txt");
        File.Delete(this.P("Wow.txt"));

        index.AddAll(null, GitIndexAddOptions.Force);
        index.Write();

        // Change the content of sixserving-renamed.txt
        this.AppendFile("sixserving-renamed.txt", "New content\n");

        // Run status
        var flags = GitStatusOptionFlags.IncludeUntracked
            | GitStatusOptionFlags.RenamesIndexToWorkDir
            | GitStatusOptionFlags.RenamesHeadToIndex
            | GitStatusOptionFlags.SortCaseInsensitively;

        CheckStatus(this.Status(flags),
            (GitStatusFlags.IndexRenamed | GitStatusFlags.WorkTreeModified, "sixserving.txt", "sixserving-renamed.txt"),
            (GitStatusFlags.IndexDeleted, "Wow.txt", "Wow.txt"));
    }
}
