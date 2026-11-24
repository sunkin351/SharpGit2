using SharpGit2.Managed.Apply;

using static SharpGit2.Managed.Tests.Apply.ApplyHelpers;
using static SharpGit2.Managed.Tests.Merge.MergeHelpers;

namespace SharpGit2.Managed.Tests.Apply;

/// <summary>
/// Tests applying a patch to the working directory (<see cref="GitApplyLocation.WorkDir"/>).
/// </summary>
public class ApplyWorkdirTests() : ApplyTestBase(nameof(ApplyWorkdirTests), resetHard: true)
{
    private bool Apply(string diff, GitApplyOptions? options = null)
        => this.Repo.Apply(DiffFromBuffer(diff), GitApplyLocation.WorkDir, options);

    [Fact]
    public void GeneratedDiff()
    {
        Assert.True(this.Repo.Apply(this.TreeToTreeDiff(), GitApplyLocation.WorkDir));

        ValidateIndexUnchanged(this.Repo);
        ValidateApplyWorkdir(this.Repo,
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

        ValidateIndexUnchanged(this.Repo);
        ValidateApplyWorkdir(this.Repo,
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

        ValidateIndexUnchanged(this.Repo);
        ValidateApplyWorkdir(this.Repo,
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

        ValidateIndexUnchanged(this.Repo);
        ValidateApplyWorkdir(this.Repo,
            E(100644, "f51658077d85f2264fa179b4d0848268cb3475c3", 0, "asparagus.txt"),
            E(100644, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "6370543fcfedb3e6516ec53b06158f3687dc1447", 0, "newfile.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "94d2c01087f48213bd157222d54edfefd77c9bba", 0, "veal.txt"));
    }

    [Fact]
    public void ModifiedIndexWithUnmodifiedWorkdirIsOk()
    {
        // Mutate the index and leave the working directory matching HEAD
        this.AddIndexEntry("veal.txt", "ffb36e513f5fdf8a6ba850a20142676a2ac4807d");
        Assert.True(this.Repo.Index.Remove("asparagus.txt", 0));
        this.Repo.Index.Write();

        Assert.True(this.Apply(DiffModifyTwoFiles));

        ValidateApplyIndex(this.Repo,
            E(100644, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "ffb36e513f5fdf8a6ba850a20142676a2ac4807d", 0, "veal.txt"));
        ValidateApplyWorkdir(this.Repo,
            E(100644, "ffb36e513f5fdf8a6ba850a20142676a2ac4807d", 0, "asparagus.txt"),
            E(100644, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "a7b066537e6be7109abfe4ff97b675d4e077da20", 0, "veal.txt"));
    }

    [Fact]
    public void ApplicationFailureLeavesWorkdirUnmodified()
    {
        // Mutate the workdir
        this.RewriteFile("veal.txt", "This is a modification.\n");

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
        this.RemoveFile("oyster.txt");
        this.RewriteFile("gravy.txt", "Hello, world.\n");

        Assert.True(this.Apply(DiffModifyTwoFiles));

        ValidateIndexUnchanged(this.Repo);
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
        this.AppendToFile("asparagus.txt", "This line is added in the workdir.\n");

        Assert.True(this.Apply(DiffModifyTwoFiles));

        ValidateIndexUnchanged(this.Repo);
        ValidateApplyWorkdir(this.Repo,
            E(100644, "5db1a0fef164cb66cc0c00d35cc5af979ddc1a64", 0, "asparagus.txt"),
            E(100644, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "a7b066537e6be7109abfe4ff97b675d4e077da20", 0, "veal.txt"));
    }

    [FactOnUnix]
    public void ChangeMode()
    {
        Assert.True(this.Apply(DiffExecutableFile));

        ValidateIndexUnchanged(this.Repo);
        ValidateApplyWorkdir(this.Repo,
            E(100644, "f51658077d85f2264fa179b4d0848268cb3475c3", 0, "asparagus.txt"),
            E(100755, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "94d2c01087f48213bd157222d54edfefd77c9bba", 0, "veal.txt"));
    }

    [Fact]
    public void ApplyManyChangesOne()
    {
        Assert.True(this.Apply(DiffManyChangesOne, new GitApplyOptions()));

        ValidateIndexUnchanged(this.Repo);
        ValidateApplyWorkdir(this.Repo,
            E(100644, "f51658077d85f2264fa179b4d0848268cb3475c3", 0, "asparagus.txt"),
            E(100644, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "c9d7d5d58088bc91f6e06f17ca3a205091568d3a", 0, "veal.txt"));
    }

    [Fact]
    public void ApplyManyChangesTwo()
    {
        Assert.True(this.Apply(DiffManyChangesTwo, new GitApplyOptions()));

        ValidateIndexUnchanged(this.Repo);
        ValidateApplyWorkdir(this.Repo,
            E(100644, "f51658077d85f2264fa179b4d0848268cb3475c3", 0, "asparagus.txt"),
            E(100644, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "6b943d65af6d8db74d747284fa4ca7d716ad5bbb", 0, "veal.txt"));
    }
}
