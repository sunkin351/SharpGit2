using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;

using SharpGit2.Managed.Attributes;
using SharpGit2.Managed.Config;
using SharpGit2.Managed.Diff;
using SharpGit2.Managed.Index;
using SharpGit2.Managed.Internal;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.Checkout;

/// <summary>
/// A checkout in progress. The public entry points are in GitRepository.Checkout.cs.
/// </summary>
internal sealed partial class GitCheckout
{
    private const GitCheckoutStrategy IndexDontWriteMask =
        GitCheckoutStrategy.DontUpdateIndex | GitCheckoutStrategy.DontWriteIndex;

    private readonly GitRepository repository;
    private readonly GitIterator target;

    /// <summary>
    /// A copy of the caller's options, with the defaults filled in.
    /// </summary>
    private readonly GitCheckoutOptions options;

    /// <summary>
    /// The repository's index (which is not always the one being checked out).
    /// </summary>
    private readonly GitIndex index;

    private readonly string targetDirectory;

    /// <summary>
    /// <see cref="targetDirectory"/> ending in a separator.
    /// </summary>
    private readonly string targetPath;

    private readonly string? prefix;

    private readonly bool canSymlink;
    private readonly bool respectFileMode;

    private readonly GitAttributeSession attributeSession;

    private GitCheckoutStrategy strategy;

    private GitDiff? diff;

    private int totalSteps;

    /// <summary>How many of each action the checkout has (or would have, for a dry run), for tracing.</summary>
    private int[]? counts;
    private int completedSteps;

    /// <summary>
    /// Initializes the checkout data from the options.
    /// </summary>
    private GitCheckout(GitIterator target, GitCheckoutOptions? proposed)
    {
        var repo = target.Repository ?? throw new GitException("cannot checkout nothing");

        if (proposed?.TargetDirectory == null && repo.IsBare)
        {
            throw new GitBareRepositoryException(
                "cannot checkout. This operation is not allowed against bare repositories.");
        }

        this.repository = repo;
        this.target = target;
        this.options = proposed?.Clone() ?? new GitCheckoutOptions();

        if (this.options.TargetDirectory == null)
        {
            this.options.TargetDirectory = repo.WorkingDirectory;
        }
        else
        {
            this.ValidateTargetDirectory(this.options.TargetDirectory);
        }

        this.targetDirectory = this.options.TargetDirectory!;

        this.index = repo.Index;

        // Refresh the index unless NoRefresh is given
        if ((this.options.Strategy & GitCheckoutStrategy.NoRefresh) == 0)
        {
            // Reload the repository index, unless it is the one being checked out: then it has the changes to check
            // out, which must not be overwritten.
            if (this.index != target.Index)
            {
                if ((this.options.Strategy & GitCheckoutStrategy.Force) != 0)
                {
                    // When forcing, the index can be re-read blindly
                    this.index.Read(false);
                }
                else
                {
                    // Otherwise, unresolved conflicts and unsaved index changes stop the checkout
                    if (this.index.HasConflicts())
                    {
                        throw new GitCheckoutConflictException("unresolved conflicts exist in the index");
                    }

                    this.index.ReadSafely();
                }

                // Clean the conflict data in the current index
                this.index.ClearNames();
                this.index.ClearReuc();
            }
        }

        // Forcing allows all safe updates, plus recreating missing files
        if ((this.options.Strategy & GitCheckoutStrategy.Force) != 0)
        {
            this.options.Strategy |= GitCheckoutStrategy.RecreateMissing;
        }

        // Without an index file this is an initial checkout (perhaps from a clone), so safe updates are allowed
        if (!this.index.IsOnDisk)
        {
            this.options.Strategy |= GitCheckoutStrategy.RecreateMissing;
        }

        this.strategy = this.options.Strategy;

        if (this.options.DirectoryMode == 0)
        {
            this.options.DirectoryMode = Constants.DirectoryMode;
        }

        this.prefix = GitPathspec.GetPrefix(this.options.Paths);

        this.canSymlink = repo.ConfigMapLookup(GitConfigMapItem.Symlinks) != 0;
        this.respectFileMode = repo.ConfigMapLookup(GitConfigMapItem.FileMode) != 0;

        if (this.options.Baseline == null)
        {
            // Without an index file, this is an initial checkout against an empty baseline
            if (this.index.IsOnDisk && TryLookupHeadTree(repo, out var headTree))
            {
                this.options.Baseline = headTree;
            }
        }

        // Note: ZDiff3 is not part of this test
        if ((this.options.Strategy & (GitCheckoutStrategy.ConflictStyleMerge | GitCheckoutStrategy.ConflictStyleDiff3)) == 0
            && repo.Config.TryGetEntry("merge.conflictstyle", out var conflictStyle))
        {
            this.options.Strategy |= conflictStyle.Value switch
            {
                "merge" => GitCheckoutStrategy.ConflictStyleMerge,
                "diff3" => GitCheckoutStrategy.ConflictStyleDiff3,
                "zdiff3" => GitCheckoutStrategy.ConflictStyleZDiff3,
                _ => throw new GitException($"unknown style '{conflictStyle.Value}' given for 'merge.conflictstyle'")
            };
        }

        // The path with a trailing separator
        this.targetPath = this.targetDirectory.EndsWith('/') ? this.targetDirectory : this.targetDirectory + "/";

        this.attributeSession = new GitAttributeSession(repo);
    }

    /// <summary>
    /// Validates the target directory: its path length is checked, and it is made if needed.
    /// </summary>
    private void ValidateTargetDirectory(string directory)
    {
        GitPath.ValidatePathLength(this.repository, directory);

        if (Directory.Exists(directory))
        {
            return;
        }

        // Only the last component is made (no mkdir cache yet)
        FileSystemHelpers.CreateDirectoryRelative(
            directory,
            null,
            Constants.DirectoryMode,
            DirectoryCreateOptions.VerifyDirectory);
    }

    /// <summary>
    /// Gets HEAD's tree for the checkout; false when HEAD is unborn.
    /// </summary>
    internal static bool TryLookupHeadTree(GitRepository repository, [NotNullWhen(true)] out GitTree? tree)
    {
        var head = repository.GetHead();

        if (head == null)
        {
            tree = null;
            return false;
        }

        tree = (GitTree)head.Peel(GitObjectType.Tree);
        return true;
    }

    /// <summary>
    /// Sets up the pathspecs: with <see cref="GitCheckoutStrategy.DisablePathspecMatch"/>, the iterators only walk the
    /// given paths.
    /// </summary>
    internal static void SetupPathspecs(ref GitIteratorOptions iteratorOptions, GitCheckoutOptions? checkoutOptions)
    {
        if (checkoutOptions != null && (checkoutOptions.Strategy & GitCheckoutStrategy.DisablePathspecMatch) != 0)
        {
            iteratorOptions.PathList = checkoutOptions.Paths;
        }
    }

    /// <summary>
    /// Makes the working directory (and <paramref name="index"/>, the one the working directory iterator uses) look like
    /// <paramref name="target"/>.
    /// </summary>
    /// <returns>False when <see cref="GitCheckoutOptions.Notify"/> canceled the checkout.</returns>
    internal static bool Run(GitIterator target, GitIndex index, GitCheckoutOptions? options)
    {
        using var activity = GitTrace.StartOperation(GitTrace.ActivityNames.Checkout);

        try
        {
            var data = new GitCheckout(target, options);
            activity?.SetTag(GitTrace.TagNames.Strategy, data.strategy.ToString());

            if (!data.Run(index))
            {
                activity?.SetTag(GitTrace.TagNames.Canceled, true);
                return false;
            }

            if (activity != null && data.counts is { } counts)
            {
                activity.SetTag(GitTrace.TagNames.Removed, counts[(int)CheckoutAction.Remove] + counts[(int)CheckoutAction.RemoveConflict]);
                activity.SetTag(GitTrace.TagNames.Updated, counts[(int)CheckoutAction.UpdateBlob]);
                activity.SetTag(GitTrace.TagNames.Submodules, counts[(int)CheckoutAction.UpdateSubmodule]);
                activity.SetTag(GitTrace.TagNames.Conflicts, counts[(int)CheckoutAction.UpdateConflict]);
            }

            if ((data.strategy & IndexDontWriteMask) == 0)
            {
                data.index.Write();
            }

            return true;
        }
        catch (Exception e)
        {
            GitTrace.Failed(activity, e);
            throw;
        }
    }

    /// <summary>
    /// The body of the checkout, up to (not including) writing the index; false when canceled.
    /// </summary>
    private bool Run(GitIndex workDirIndex)
    {
        var diffOptions = new GitDiffOptions
        {
            Flags = GitDiffOptionFlags.IncludeUnmodified
                    | GitDiffOptionFlags.IncludeUnreadable
                    | GitDiffOptionFlags.IncludeUntracked
                    | GitDiffOptionFlags.RecurseUntrackedDirectories // needed to match the baseline
                    | GitDiffOptionFlags.IncludeIgnored
                    | GitDiffOptionFlags.IncludeTypeChange
                    | GitDiffOptionFlags.IncludeTypeChangeTrees
                    | GitDiffOptionFlags.SkipBinaryCheck
                    | GitDiffOptionFlags.IncludeCaseChange
        };

        if ((this.options.Strategy & GitCheckoutStrategy.DisablePathspecMatch) != 0)
        {
            diffOptions.Flags |= GitDiffOptionFlags.DisablePathSpecMatch;
        }

        if (this.options.Paths is { Count: > 0 } paths)
        {
            diffOptions.Pathspec = paths;
        }

        // Set up the iterators
        var caseFlag = this.target.IgnoreCase ? GitIteratorFlags.IgnoreCase : GitIteratorFlags.DontIgnoreCase;

        var workDirOptions = new GitIteratorOptions
        {
            Flags = caseFlag | GitIteratorFlags.DontAutoExpand,
            Start = this.prefix,
            End = this.prefix
        };

        SetupPathspecs(ref workDirOptions, this.options);

        this.target.ResetRange(this.prefix, this.prefix);

        var workDir = GitIterator.ForWorkDir(this.repository, workDirIndex, null, in workDirOptions, this.targetDirectory);

        var baselineOptions = new GitIteratorOptions
        {
            Flags = caseFlag,
            Start = this.prefix,
            End = this.prefix
        };

        SetupPathspecs(ref baselineOptions, this.options);

        var baseline = this.options.Baseline?.Value switch
        {
            GitIndex baselineIndex => GitIterator.ForIndex(baselineIndex.Owner, baselineIndex, in baselineOptions),
            GitTree baselineTree => GitIterator.ForTree(baselineTree, in baselineOptions),
            _ => GitIterator.ForTree(null, in baselineOptions)
        };

        // There should be no case-insensitivity mismatch
        Debug.Assert(workDir.IgnoreCase == baseline.IgnoreCase);

        // Generate the baseline-to-target diff, which has an entry for every update that might be needed
        this.diff = GitDiff.FromIterators(this.repository, baseline, this.target, diffOptions);

        // Walk the diff (and the working directory) to build the list of actions, find conflicts and send
        // notifications
        CheckoutAction[] actions;
        int[] counts;

        try
        {
            this.GetActions(workDir, out actions, out counts);
            this.counts = counts;
        }
        catch (CanceledException)
        {
            return false;
        }

        if ((this.strategy & GitCheckoutStrategy.DryRun) != 0)
        {
            return true;
        }

        this.totalSteps = counts[(int)CheckoutAction.Remove]
                          + counts[(int)CheckoutAction.RemoveConflict]
                          + counts[(int)CheckoutAction.UpdateBlob]
                          + counts[(int)CheckoutAction.UpdateSubmodule]
                          + counts[(int)CheckoutAction.UpdateConflict];

        this.ReportProgress(null); // establish the 0 baseline

        // To deal with some order dependencies, check out in passes: removes, then blobs, then submodules
        if (counts[(int)CheckoutAction.Remove] > 0)
        {
            this.RemoveTheOld(actions);
        }

        if (counts[(int)CheckoutAction.RemoveConflict] > 0)
        {
            this.RemoveConflicts();
        }

        if (counts[(int)CheckoutAction.UpdateBlob] > 0)
        {
            this.CreateTheNew(actions);
        }

        if (counts[(int)CheckoutAction.UpdateSubmodule] > 0)
        {
            this.CreateSubmodules(actions);
        }

        if (counts[(int)CheckoutAction.UpdateConflict] > 0)
        {
            this.CreateConflicts();
        }

        if (this.index != this.target.Index)
        {
            this.ExtensionsUpdateIndex();
        }

        Debug.Assert(this.completedSteps == this.totalSteps);

        return true;
    }

    /// <summary>
    /// Reports the progress of a checkout.
    /// </summary>
    private void ReportProgress(string? path)
    {
        this.options.Progress?.Invoke(path, this.completedSteps, this.totalSteps);
    }
}
