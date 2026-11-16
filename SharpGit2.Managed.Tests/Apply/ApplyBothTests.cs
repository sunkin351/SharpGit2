using SharpGit2.Managed.Apply;
using SharpGit2.Managed.Tests.Merge;

using static SharpGit2.Managed.Tests.Apply.ApplyHelpers;
using static SharpGit2.Managed.Tests.Merge.MergeHelpers;

namespace SharpGit2.Managed.Tests.Apply;

/// <summary>
/// Tests applying a patch to both the index and the working directory (<see cref="GitApplyLocation.Both"/>).
/// </summary>
public class ApplyBothTests() : ApplyTestBase(nameof(ApplyBothTests), resetHard: true)
{
    private bool Apply(string diff) => this.Repo.Apply(DiffFromBuffer(diff), GitApplyLocation.Both);

    private void ValidateBoth(params MergeIndexEntry[] expected)
    {
        ValidateApplyIndex(this.Repo, expected);
        ValidateApplyWorkdir(this.Repo, expected);
    }

    [Fact]
    public void GeneratedDiff()
    {
        Assert.True(this.Repo.Apply(this.TreeToTreeDiff(), GitApplyLocation.Both));

        this.ValidateBoth(
            E(100644, "ffb36e513f5fdf8a6ba850a20142676a2ac4807d", 0, "asparagus.txt"),
            E(100644, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "a7b066537e6be7109abfe4ff97b675d4e077da20", 0, "veal.txt"));
    }

    [Fact]
    public void ParsedDiff()
    {
        Assert.True(this.Apply(DiffModifyTwoFiles));

        this.ValidateBoth(
            E(100644, "ffb36e513f5fdf8a6ba850a20142676a2ac4807d", 0, "asparagus.txt"),
            E(100644, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "a7b066537e6be7109abfe4ff97b675d4e077da20", 0, "veal.txt"));
    }

    [Fact]
    public void RemovesFile()
    {
        Assert.True(this.Apply(DiffDeleteFile));

        this.ValidateBoth(
            E(100644, "f51658077d85f2264fa179b4d0848268cb3475c3", 0, "asparagus.txt"),
            E(100644, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "94d2c01087f48213bd157222d54edfefd77c9bba", 0, "veal.txt"));
    }

    [Fact]
    public void AddsFile()
    {
        Assert.True(this.Apply(DiffAddFile));

        this.ValidateBoth(
            E(100644, "f51658077d85f2264fa179b4d0848268cb3475c3", 0, "asparagus.txt"),
            E(100644, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "6370543fcfedb3e6516ec53b06158f3687dc1447", 0, "newfile.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "94d2c01087f48213bd157222d54edfefd77c9bba", 0, "veal.txt"));
    }

    [Fact]
    public void ApplicationFailureLeavesIndexUnmodified()
    {
        // Mutate the index
        Assert.True(this.Repo.Index.Remove("veal.txt", 0));
        this.Repo.Index.Write();

        Assert.Throws<GitApplyFailedException>(() => this.Apply(DiffModifyTwoFiles));

        ValidateApplyIndex(this.Repo,
            E(100644, "f51658077d85f2264fa179b4d0848268cb3475c3", 0, "asparagus.txt"),
            E(100644, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"));
        ValidateWorkdirUnchanged(this.Repo);
    }

    [Fact]
    public void IndexMustMatchWorkdir()
    {
        // Each side adds a different extra line at the end of the file, once in the index and once in the working
        // directory. Either change alone would apply, but the two appended lines differ, so the patch must be refused.
        this.AppendToFile("asparagus.txt", "This is a modification.\n");

        this.AddIndexEntry("asparagus.txt", "06d3fefb8726ab1099acc76e02dfb85e034b2538");
        this.Repo.Index.Write();

        Assert.Throws<GitApplyFailedException>(() => this.Apply(DiffModifyTwoFiles));
    }

    [FactOnUnix]
    public void IndexModeMustMatchWorkdir()
    {
        // Make the working directory file executable
        File.SetUnixFileMode(this.WorkdirPath("asparagus.txt"), (UnixFileMode)Convert.ToInt32("755", 8));

        Assert.Throws<GitApplyFailedException>(() => this.Apply(DiffModifyTwoFiles));
    }

    [Fact]
    public void ApplicationFailureLeavesWorkdirUnmodified()
    {
        // Mutate the workdir
        this.RewriteFile("veal.txt", "This is a modification.\n");

        this.Repo.Index.AddByPath("veal.txt");
        this.Repo.Index.Write();

        Assert.Throws<GitApplyFailedException>(() => this.Apply(DiffModifyTwoFiles));

        ValidateApplyWorkdir(this.Repo,
            E(100644, "f51658077d85f2264fa179b4d0848268cb3475c3", 0, "asparagus.txt"),
            E(100644, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "8684724651336001c5dbce74bed6736d2443958d", 0, "veal.txt"));
    }

    [Fact]
    public void KeepsNonconflictingChanges()
    {
        // Mutate the index
        this.AddIndexEntry("beef.txt", "898d12687fb35be271c27c795a6b32c8b51da79e");
        Assert.True(this.Repo.Index.Remove("bouilli.txt", 0));
        this.Repo.Index.Write();

        // And mutate the working directory
        this.RemoveFile("oyster.txt");
        this.RewriteFile("gravy.txt", "Hello, world.\n");

        Assert.True(this.Apply(DiffModifyTwoFiles));

        ValidateApplyIndex(this.Repo,
            E(100644, "ffb36e513f5fdf8a6ba850a20142676a2ac4807d", 0, "asparagus.txt"),
            E(100644, "898d12687fb35be271c27c795a6b32c8b51da79e", 0, "beef.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "a7b066537e6be7109abfe4ff97b675d4e077da20", 0, "veal.txt"));
        ValidateApplyWorkdir(this.Repo,
            E(100644, "ffb36e513f5fdf8a6ba850a20142676a2ac4807d", 0, "asparagus.txt"),
            E(100644, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "f75ba05f340c51065cbea2e1fdbfe5fe13144c97", 0, "gravy.txt"),
            E(100644, "a7b066537e6be7109abfe4ff97b675d4e077da20", 0, "veal.txt"));
    }

    [Fact]
    public void CanApplyNonconflictingFileChanges()
    {
        // Replace the working directory file with a version that differs from HEAD, yet still lets the patch apply
        // cleanly. This version has a new line appended.
        this.AppendToFile("asparagus.txt", "This line is added in the index and the workdir.\n");

        this.Repo.Index.AddByPath("asparagus.txt");
        this.Repo.Index.Write();

        Assert.True(this.Apply(DiffModifyTwoFiles));

        this.ValidateBoth(
            E(100644, "f8a701c8a1a22c1729ee50faff1111f2d64f96fc", 0, "asparagus.txt"),
            E(100644, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "a7b066537e6be7109abfe4ff97b675d4e077da20", 0, "veal.txt"));
    }

    [Fact]
    public void HonorsCrlfAttributes()
    {
        this.RewriteFile(".gitattributes", "* text=auto\n");

        this.RemoveFile("asparagus.txt");
        this.RemoveFile("veal.txt");

        this.ResetHardToCommitA();

        Assert.True(this.Apply(DiffModifyTwoFiles));

        ValidateApplyIndex(this.Repo,
            E(100644, "ffb36e513f5fdf8a6ba850a20142676a2ac4807d", 0, "asparagus.txt"),
            E(100644, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "a7b066537e6be7109abfe4ff97b675d4e077da20", 0, "veal.txt"));
        ValidateApplyWorkdir(this.Repo,
            E(100644, "176a458f94e0ea5272ce67c36bf30b6be9caf623", 0, ".gitattributes"),
            E(100644, "ffb36e513f5fdf8a6ba850a20142676a2ac4807d", 0, "asparagus.txt"),
            E(100644, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "a7b066537e6be7109abfe4ff97b675d4e077da20", 0, "veal.txt"));
    }

    [Fact]
    public void Rename()
    {
        Assert.True(this.Apply(DiffRenameFile));

        this.ValidateBoth(
            E(100644, "f51658077d85f2264fa179b4d0848268cb3475c3", 0, "asparagus.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "notbeef.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "94d2c01087f48213bd157222d54edfefd77c9bba", 0, "veal.txt"));
    }

    [Fact]
    public void RenameAndModify()
    {
        Assert.True(this.Apply(DiffRenameAndModifyFile));

        this.ValidateBoth(
            E(100644, "f51658077d85f2264fa179b4d0848268cb3475c3", 0, "asparagus.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "6fa10147f00fe1fab1d5e835529a9dad53db8552", 0, "notbeef.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "94d2c01087f48213bd157222d54edfefd77c9bba", 0, "veal.txt"));
    }

    [Fact]
    public void RenameAToBToC()
    {
        Assert.True(this.Apply(DiffRenameAToBToC));

        this.ValidateBoth(
            E(100644, "f51658077d85f2264fa179b4d0848268cb3475c3", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "notbeef.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "94d2c01087f48213bd157222d54edfefd77c9bba", 0, "veal.txt"));
    }

    [Fact]
    public void RenameAToBToCExact()
    {
        Assert.True(this.Apply(DiffRenameAToBToCExact));

        this.ValidateBoth(
            E(100644, "f51658077d85f2264fa179b4d0848268cb3475c3", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "notbeef.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "94d2c01087f48213bd157222d54edfefd77c9bba", 0, "veal.txt"));
    }

    [Fact]
    public void RenameCircular()
    {
        Assert.True(this.Apply(DiffRenameCircular));

        this.ValidateBoth(
            E(100644, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "asparagus.txt"),
            E(100644, "f51658077d85f2264fa179b4d0848268cb3475c3", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "94d2c01087f48213bd157222d54edfefd77c9bba", 0, "veal.txt"));
    }

    [Fact]
    public void Rename2To1()
    {
        Assert.True(this.Apply(DiffRename2To1));

        this.ValidateBoth(
            E(100644, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "2.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "94d2c01087f48213bd157222d54edfefd77c9bba", 0, "veal.txt"));
    }

    [Fact]
    public void Rename1To2()
    {
        Assert.True(this.Apply(DiffRename1To2));

        this.ValidateBoth(
            E(100644, "f51658077d85f2264fa179b4d0848268cb3475c3", 0, "1.txt"),
            E(100644, "f51658077d85f2264fa179b4d0848268cb3475c3", 0, "2.txt"),
            E(100644, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "94d2c01087f48213bd157222d54edfefd77c9bba", 0, "veal.txt"));
    }

    [Fact]
    public void TwoDeltasOneFile()
    {
        Assert.True(this.Apply(DiffTwoDeltasOneFile));

        this.ValidateBoth(
            E(100644, "f51658077d85f2264fa179b4d0848268cb3475c3", 0, "asparagus.txt"),
            E(100644, "0a9fd4415635e72573f0f6b5e68084cfe18f5075", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "94d2c01087f48213bd157222d54edfefd77c9bba", 0, "veal.txt"));
    }

    [Fact]
    public void TwoDeltasOneNewFile()
    {
        Assert.True(this.Apply(DiffTwoDeltasOneNewFile));

        this.ValidateBoth(
            E(100644, "f51658077d85f2264fa179b4d0848268cb3475c3", 0, "asparagus.txt"),
            E(100644, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "08d4c445cf0078f3d9b604b82f32f4d87e083325", 0, "newfile.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "94d2c01087f48213bd157222d54edfefd77c9bba", 0, "veal.txt"));
    }

    [Fact]
    public void RenameAndModifyDeltas()
    {
        Assert.True(this.Apply(DiffRenameAndModifyDeltas));

        this.ValidateBoth(
            E(100644, "61c686bed39684eee8a2757ceb1291004a21333f", 0, "asdf.txt"),
            E(100644, "f51658077d85f2264fa179b4d0848268cb3475c3", 0, "asparagus.txt"),
            E(100644, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"));
    }

    [Fact]
    public void RenameDeltaAfterModifyDelta()
    {
        Assert.True(this.Apply(DiffRenameAfterModify));

        this.ValidateBoth(
            E(100644, "f51658077d85f2264fa179b4d0848268cb3475c3", 0, "asparagus.txt"),
            E(100644, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "292cb60ce5e25c337c5b6e12957bbbfe1be4bf49", 0, "other.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "c8c120f466591bbe3b8867361d5ec3cdd9fda756", 0, "veal.txt"));
    }

    [Fact]
    public void CantRenameAfterModifyNonexistentTargetPath()
    {
        Assert.Throws<GitApplyFailedException>(() => this.Apply(DiffRenameAfterModifyTargetPath));
    }

    [Fact]
    public void CantModifySourcePathAfterRename()
    {
        Assert.Throws<GitApplyFailedException>(() => this.Apply(DiffRenameAndModifySourcePath));
    }

    [Fact]
    public void ReaddDeletedFile()
    {
        Assert.True(this.Apply(DiffDeleteAndReaddFile));

        this.ValidateBoth(
            E(100644, "2dc7f8b24ba27f3888368bd180df03ff4c6c6fab", 0, "asparagus.txt"),
            E(100644, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "94d2c01087f48213bd157222d54edfefd77c9bba", 0, "veal.txt"));
    }

    [Fact]
    public void CantRemoveFileTwice()
    {
        Assert.Throws<GitApplyFailedException>(() => this.Apply(DiffRemoveFileTwice));
    }

    [Fact]
    public void CantAddInvalidFilename()
    {
        // The index refuses the postimage path
        Assert.Throws<GitIndexException>(() => this.Apply(DiffAddInvalidFilename));
    }
}
