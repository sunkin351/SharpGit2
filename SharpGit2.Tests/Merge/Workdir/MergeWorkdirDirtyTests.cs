using SharpGit2.Managed.Checkout;
using SharpGit2.Managed.Index;
using SharpGit2.Managed.Internal;
using SharpGit2.Managed.Merge;

namespace SharpGit2.Managed.Tests.Merge.Workdir;

/// <summary>
/// Tests of merges in a work directory with dirty files.
/// </summary>
public class MergeWorkdirDirtyTests : MergeWorkdirTestBase
{
    private const string MergeBranchOid = "7cb63eed597130ba4abb87b3e544b85021905520";

    private const string AutomergeableMergedFile =
        "this file is changed in master\n" +
        "this file is automergeable\n" +
        "this file is automergeable\n" +
        "this file is automergeable\n" +
        "this file is automergeable\n" +
        "this file is automergeable\n" +
        "this file is automergeable\n" +
        "this file is automergeable\n" +
        "this file is changed in branch\n";

    private const string ChangedInBranchFile = "changed in branch\n";

    private static readonly string[][] Unaffected =
    [
        ["added-in-master.txt"],
        ["changed-in-master.txt"],
        ["unchanged.txt"],
        ["added-in-master.txt", "changed-in-master.txt"],
        ["added-in-master.txt", "unchanged.txt"],
        ["changed-in-master.txt", "unchanged.txt"],
        ["added-in-master.txt", "changed-in-master.txt", "unchanged.txt"],
        ["new_file.txt"],
        ["new_file.txt", "unchanged.txt"],
    ];

    private static readonly string[][] Affected =
    [
        ["automergeable.txt"],
        ["changed-in-branch.txt"],
        ["conflicting.txt"],
        ["removed-in-branch.txt"],
        ["automergeable.txt", "changed-in-branch.txt"],
        ["automergeable.txt", "conflicting.txt"],
        ["automergeable.txt", "removed-in-branch.txt"],
        ["changed-in-branch.txt", "conflicting.txt"],
        ["changed-in-branch.txt", "removed-in-branch.txt"],
        ["conflicting.txt", "removed-in-branch.txt"],
        ["automergeable.txt", "changed-in-branch.txt", "conflicting.txt"],
        ["automergeable.txt", "changed-in-branch.txt", "removed-in-branch.txt"],
        ["automergeable.txt", "conflicting.txt", "removed-in-branch.txt"],
        ["changed-in-branch.txt", "conflicting.txt", "removed-in-branch.txt"],
        ["automergeable.txt", "changed-in-branch.txt", "conflicting.txt", "removed-in-branch.txt"],
    ];

    // Pairs of path and content
    private static readonly string[][] ResultContents =
    [
        ["automergeable.txt", AutomergeableMergedFile],
        ["changed-in-branch.txt", ChangedInBranchFile],
        ["automergeable.txt", AutomergeableMergedFile, "changed-in-branch.txt", ChangedInBranchFile],
    ];

    public MergeWorkdirDirtyTests() : base(nameof(MergeWorkdirDirtyTests), "merge-resolve")
    {
    }

    private void MergeBranch()
    {
        var theirHead = this.Repository!.GetAnnotatedCommit(Oid(MergeBranchOid));

        this.Repository.Merge([theirHead], new GitMergeOptions(), new GitCheckoutOptions());
    }

    private void WriteFiles(string[] files)
    {
        foreach (string fileName in files)
        {
            File.WriteAllText(
                this.SandboxFilePath(fileName),
                $"This is a dirty file in the working directory!\n\nIt will not be staged!  Its filename is {fileName}.\n");
        }
    }

    private void HackIndex(string[] files)
    {
        // Update the index to say that checkout placed these files on disk, keeping their object ids but updating the cache,
        // which emulates a Git implementation's different filter.
        //
        // Set the file's timestamp to before now, as if this were an old checkout, so the racy-git protection doesn't check
        // the content.
        var time = DateTime.UtcNow.AddSeconds(-5);

        foreach (string fileName in files)
        {
            Assert.True(this.RepoIndex.TryGetByPath(fileName, 0, out var found));

            string path = this.SandboxFilePath(fileName);

            File.SetLastAccessTimeUtc(path, time);
            File.SetLastWriteTimeUtc(path, time);

            Assert.True(FileSystemHelpers.p_stat(path, out var stat));

            var entry = found;

            GitIndex.InitFromStat(ref entry, in stat, true);
            entry.Device = (uint)stat.st_dev;
            entry.Mode = found.Mode;

            this.RepoIndex.Add(in entry);
        }
    }

    private void StageRandomFiles(string[] files)
    {
        this.WriteFiles(files);

        foreach (string fileName in files)
        {
            this.RepoIndex.AddByPath(fileName);
        }
    }

    private void ResetHardToHead()
    {
        var repo = this.Repository!;

        repo.Reset(repo.References.Lookup("HEAD").Peel(GitObjectType.Commit), GitResetType.Hard);
    }

    private void StageContent(string[] content)
    {
        this.ResetHardToHead();

        for (int i = 0; i + 1 < content.Length; i += 2)
        {
            File.WriteAllText(this.SandboxFilePath(content[i]), content[i + 1]);
            this.RepoIndex.AddByPath(content[i]);
        }
    }

    private void MergeDirtyFiles(string[] dirtyFiles)
    {
        this.ResetHardToHead();
        this.WriteFiles(dirtyFiles);
        this.MergeBranch();
    }

    private void MergeDifferentlyFilteredFiles(string[] files)
    {
        this.ResetHardToHead();

        // Imitates a checkout run through a broken or misconfigured filter: some files are changed on disk, then the
        // index records their new size and mtime as if a filter had produced them. These files must not count as
        // dirty, since they were written here.
        //
        // Also update the index stamp so the racy-git check, which would rehash these files and report them dirty, is skipped.
        this.WriteFiles(files);
        this.HackIndex(files);

        this.RepoIndex.Write();

        this.MergeBranch();
    }

    private void MergeStagedFiles(string[] stagedFiles)
    {
        this.StageRandomFiles(stagedFiles);
        this.MergeBranch();
    }

    [Fact]
    public void UnaffectedDirtyFilesAllowed()
    {
        foreach (var files in Unaffected)
        {
            this.MergeDirtyFiles(files);
        }
    }

    [Fact]
    public void UnstagedDeletesMaintained()
    {
        this.ResetHardToHead();

        File.Delete(this.SandboxFilePath("unchanged.txt"));

        this.MergeBranch();
    }

    [Fact]
    public void AffectedDirtyFilesDisallowed()
    {
        foreach (var files in Affected)
        {
            Assert.Throws<GitCheckoutConflictException>(() => this.MergeDirtyFiles(files));
        }
    }

    [Fact]
    public void StagedFilesInIndexDisallowed()
    {
        foreach (var files in Unaffected)
        {
            Assert.Throws<GitCheckoutConflictException>(() => this.MergeStagedFiles(files));
        }

        foreach (var files in Affected)
        {
            Assert.Throws<GitCheckoutConflictException>(() => this.MergeStagedFiles(files));
        }
    }

    [Fact]
    public void IdenticalStagedFilesAllowed()
    {
        this.Repository!.Config.Set("core.autocrlf", false);

        foreach (var content in ResultContents)
        {
            this.StageContent(content);

            this.RepoIndex.Write();
            this.MergeBranch();
        }
    }

    [Fact]
    public void HonorsCache()
    {
        foreach (var files in Affected)
        {
            this.MergeDifferentlyFilteredFiles(files);
        }
    }
}
