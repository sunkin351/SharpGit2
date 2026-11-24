using SharpGit2.Managed.Apply;

using static SharpGit2.Managed.Tests.Apply.ApplyHelpers;
using static SharpGit2.Managed.Tests.Merge.MergeHelpers;

namespace SharpGit2.Managed.Tests.Apply;

/// <summary>
/// Tests applying a patch to the index (<see cref="GitApplyLocation.Index"/>).
/// </summary>
public class ApplyIndexTests() : ApplyTestBase(nameof(ApplyIndexTests), resetHard: true)
{
    private bool Apply(string diff) => this.Repo.Apply(DiffFromBuffer(diff), GitApplyLocation.Index);

    [Fact]
    public void GenerateDiff()
    {
        Assert.True(this.Repo.Apply(this.TreeToTreeDiff(), GitApplyLocation.Index));

        ValidateApplyIndex(this.Repo,
            E(100644, "ffb36e513f5fdf8a6ba850a20142676a2ac4807d", 0, "asparagus.txt"),
            E(100644, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "a7b066537e6be7109abfe4ff97b675d4e077da20", 0, "veal.txt"));
        ValidateWorkdirUnchanged(this.Repo);
    }

    [Fact]
    public void ParsedDiff()
    {
        Assert.True(this.Apply(DiffModifyTwoFiles));

        ValidateApplyIndex(this.Repo,
            E(100644, "ffb36e513f5fdf8a6ba850a20142676a2ac4807d", 0, "asparagus.txt"),
            E(100644, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "a7b066537e6be7109abfe4ff97b675d4e077da20", 0, "veal.txt"));
        ValidateWorkdirUnchanged(this.Repo);
    }

    [Fact]
    public void RemovesFile()
    {
        Assert.True(this.Apply(DiffDeleteFile));

        ValidateApplyIndex(this.Repo,
            E(100644, "f51658077d85f2264fa179b4d0848268cb3475c3", 0, "asparagus.txt"),
            E(100644, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "94d2c01087f48213bd157222d54edfefd77c9bba", 0, "veal.txt"));
        ValidateWorkdirUnchanged(this.Repo);
    }

    [Fact]
    public void AddsFile()
    {
        Assert.True(this.Apply(DiffAddFile));

        ValidateApplyIndex(this.Repo,
            E(100644, "f51658077d85f2264fa179b4d0848268cb3475c3", 0, "asparagus.txt"),
            E(100644, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "6370543fcfedb3e6516ec53b06158f3687dc1447", 0, "newfile.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "94d2c01087f48213bd157222d54edfefd77c9bba", 0, "veal.txt"));
        ValidateWorkdirUnchanged(this.Repo);
    }

    [Fact]
    public void ModifiedWorkdirWithUnmodifiedIndexIsOk()
    {
        // Mutate the working directory and leave the index matching HEAD
        this.RemoveFile("asparagus.txt");
        this.RewriteFile("veal.txt", "Hello, world.\n");

        Assert.True(this.Apply(DiffModifyTwoFiles));

        ValidateApplyIndex(this.Repo,
            E(100644, "ffb36e513f5fdf8a6ba850a20142676a2ac4807d", 0, "asparagus.txt"),
            E(100644, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "a7b066537e6be7109abfe4ff97b675d4e077da20", 0, "veal.txt"));
        ValidateApplyWorkdir(this.Repo,
            E(100644, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "f75ba05f340c51065cbea2e1fdbfe5fe13144c97", 0, "veal.txt"));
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
    }

    [Fact]
    public void KeepsNonconflictingChanges()
    {
        // Mutate the index
        this.AddIndexEntry("beef.txt", "898d12687fb35be271c27c795a6b32c8b51da79e");
        Assert.True(this.Repo.Index.Remove("bouilli.txt", 0));
        this.Repo.Index.Write();

        Assert.True(this.Apply(DiffModifyTwoFiles));

        ValidateApplyIndex(this.Repo,
            E(100644, "ffb36e513f5fdf8a6ba850a20142676a2ac4807d", 0, "asparagus.txt"),
            E(100644, "898d12687fb35be271c27c795a6b32c8b51da79e", 0, "beef.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "a7b066537e6be7109abfe4ff97b675d4e077da20", 0, "veal.txt"));
        ValidateWorkdirUnchanged(this.Repo);
    }

    [Fact]
    public void CanApplyNonconflictingFileChanges()
    {
        // Replace the index entry with a version that differs from HEAD, yet still lets the patch apply cleanly.
        // This version has a new line appended.
        this.AddIndexEntry("asparagus.txt", "06d3fefb8726ab1099acc76e02dfb85e034b2538");
        this.Repo.Index.Write();

        Assert.True(this.Apply(DiffModifyTwoFiles));

        ValidateApplyIndex(this.Repo,
            E(100644, "4f2d1645dee99ced096877911de540c65ade2ef8", 0, "asparagus.txt"),
            E(100644, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "a7b066537e6be7109abfe4ff97b675d4e077da20", 0, "veal.txt"));
        ValidateWorkdirUnchanged(this.Repo);
    }

    [Fact]
    public void ChangeMode()
    {
        Assert.True(this.Apply(DiffExecutableFile));

        ValidateApplyIndex(this.Repo,
            E(100644, "f51658077d85f2264fa179b4d0848268cb3475c3", 0, "asparagus.txt"),
            E(100755, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "94d2c01087f48213bd157222d54edfefd77c9bba", 0, "veal.txt"));
        ValidateWorkdirUnchanged(this.Repo);
    }
}
