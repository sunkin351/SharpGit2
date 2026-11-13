using System.Diagnostics;

using SharpGit2.Managed.Config;
using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed.Diff;

/// <summary>
/// Rename and copy detection.
/// </summary>
public sealed partial class GitDiff
{
    private const ushort DefaultThreshold = 50;
    private const ushort DefaultBreakRewriteThreshold = 60;
    private const int DefaultRenameLimit = 1000;

    // The internal delta flags of rename detection, cleared by GitDiffDelta.Duplicate
    private const GitDiffFlags FlagToDelete = (GitDiffFlags)(1u << 16);
    private const GitDiffFlags FlagToSplit = (GitDiffFlags)(1u << 17);
    private const GitDiffFlags FlagIsRenameTarget = (GitDiffFlags)(1u << 18);
    private const GitDiffFlags FlagIsRenameSource = (GitDiffFlags)(1u << 19);
    private const GitDiffFlags FlagHasSelfSimilarity = (GitDiffFlags)(1u << 20);
    private const GitDiffFlags InternalFlags = (GitDiffFlags)0xFFFF0000u;

    /// <summary>
    /// Finds renames and copies, and splits rewritten files, changing the deltas.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Renamed deltas replace the added and deleted deltas they were found from, and copied deltas replace added
    /// ones. Copies from unmodified files (<see cref="GitDiffFindFlags.FindCopiesFromUnmodified"/>) can only be found
    /// when the diff includes them (<see cref="GitDiffOptionFlags.IncludeUnmodified"/>).
    /// </para>
    /// <para>
    /// The working directory files are compared without their filters.
    /// </para>
    /// </remarks>
    /// <param name="options">What to look for; <see langword="null"/> to follow the configuration.</param>
    public void FindSimilar(GitDiffFindOptions? options = null)
    {
        var opts = this.NormalizeFindOptions(options);

        int deltaCount = this.deltas.Count;
        int rewriteCount = 0, updateCount = 0, toDeleteCount = 0;

        if (deltaCount == 0)
        {
            return;
        }

        // No flags set; nothing to do
        if ((opts.Flags & GitDiffFindFlags.FindAll) == 0)
        {
            return;
        }

        // The cache of the similarity signatures of the files (two per delta)
        var cache = new object?[deltaCount * 2];

        try
        {
            // Label the rename sources and targets. This also sets the self-similarity of modified files, and marks
            // them to be split when rewrites are broken.
            int sourceCount = 0, targetCount = 0;

            for (int t = 0; t < deltaCount; t++)
            {
                var target = this.deltas[t];

                this.HandleNonBlob(opts, t);

                if (this.IsRenameSource(opts, t, cache))
                {
                    ++sourceCount;
                }

                if (this.IsRenameTarget(opts, t, cache))
                {
                    ++targetCount;
                }

                if ((target.Flags & FlagToSplit) != 0)
                {
                    rewriteCount++;
                }

                if ((target.Flags & FlagToDelete) != 0)
                {
                    toDeleteCount++;
                }
            }

            // Without candidate sources or targets, there are no matches to find
            if (sourceCount != 0 && targetCount != 0)
            {
                this.FindAndApplyMatches(opts, cache, sourceCount, targetCount, ref rewriteCount, ref updateCount);
            }

            // Split and delete the entries as needed. A rewrite count that wraps below zero still counts as needing this.
            if (rewriteCount != 0 || updateCount != 0 || toDeleteCount != 0)
            {
                this.ApplySplitsAndDeletes(
                    (opts.Flags & GitDiffFindFlags.BreakRewrites) != 0
                    && (opts.Flags & GitDiffFindFlags.BreakRewritesForRenamesOnly) == 0);
            }
        }
        finally
        {
            foreach (var signature in cache)
            {
                (signature as IDisposable)?.Dispose();
            }
        }
    }

    // A blob mode: a file, executable or not
    private static bool IsBlobMode(GitFileMode mode) => ((uint)mode & 0xF000) == 0x8000;

    private static bool IsSplit(GitDiffDelta delta)
        => delta.Status == GitDeltaType.TypeChange || (delta.Flags & FlagToSplit) != 0;

    private static bool IsNewOnly(GitDiffDelta delta)
        => delta.Status is GitDeltaType.Added or GitDeltaType.Untracked or GitDeltaType.Unreadable or GitDeltaType.Ignored;

    private static void MakeRename(GitDiffDelta to, GitDiffDelta from, ushort similarity)
    {
        to.Status = GitDeltaType.Renamed;
        to.Similarity = similarity;
        to.FileCount = 2;
        to.oldFile = from.oldFile;
        to.Flags &= ~FlagToSplit;
    }

    /// <summary>
    /// The options with their defaults, the configuration, and the flags that other flags imply.
    /// </summary>
    private FindOptions NormalizeFindOptions(GitDiffFindOptions? given)
    {
        var config = this.Repository?.Config;

        var opts = new FindOptions
        {
            Flags = given?.Flags ?? GitDiffFindFlags.FindByConfig,
            RenameThreshold = given?.RenameThreshold ?? 0,
            RenameFromRewriteThreshold = given?.RenameFromRewriteThreshold ?? 0,
            CopyThreshold = given?.CopyThreshold ?? 0,
            BreakRewriteThreshold = given?.BreakRewriteThreshold ?? 0,
        };

        if ((opts.Flags & GitDiffFindFlags.FindAll) == GitDiffFindFlags.FindByConfig)
        {
            if (config != null)
            {
                // A variable without a value is the fallback too.
                string rule = config.TryGetEntry("diff.renames", out var entry) && entry.Value != null ? entry.Value : "true";

                if (GitConfig.TryParseBooleanKeyword(rule, out bool value) && !value)
                {
                    // Don't find renames when the value is false
                }
                else if (rule.Equals("copies", StringComparison.OrdinalIgnoreCase) || rule.Equals("copy", StringComparison.OrdinalIgnoreCase))
                {
                    opts.Flags |= GitDiffFindFlags.FindRenames | GitDiffFindFlags.FindCopies;
                }
                else
                {
                    opts.Flags |= GitDiffFindFlags.FindRenames;
                }
            }
            else
            {
                opts.Flags |= GitDiffFindFlags.FindRenames;
            }
        }

        // Some flags imply others
        if ((opts.Flags & GitDiffFindFlags.ExactMatchOnly) != 0)
        {
            // Only looking for exact matches, modified files aren't turned into added and deleted pairs (which is too
            // picky), and self-rewrites aren't looked for to be split either
            opts.Flags &= ~(GitDiffFindFlags.FindRewrites | GitDiffFindFlags.BreakRewrites | GitDiffFindFlags.FindRenamesFromRewrites);
        }

        if ((opts.Flags & GitDiffFindFlags.FindRenamesFromRewrites) != 0)
        {
            opts.Flags |= GitDiffFindFlags.FindRenames;
        }

        if ((opts.Flags & GitDiffFindFlags.FindCopiesFromUnmodified) != 0)
        {
            opts.Flags |= GitDiffFindFlags.FindCopies;
        }

        if ((opts.Flags & GitDiffFindFlags.BreakRewrites) != 0)
        {
            opts.Flags |= GitDiffFindFlags.FindRewrites;
        }

        opts.RenameThreshold = UseDefault(opts.RenameThreshold, DefaultThreshold);
        opts.RenameFromRewriteThreshold = UseDefault(opts.RenameFromRewriteThreshold, DefaultThreshold);
        opts.CopyThreshold = UseDefault(opts.CopyThreshold, DefaultThreshold);
        opts.BreakRewriteThreshold = UseDefault(opts.BreakRewriteThreshold, DefaultBreakRewriteThreshold);

        // A negative configured limit means (almost) no limit.
        long renameLimit = given?.RenameLimit ?? 0;

        if (renameLimit == 0)
        {
            if (config != null)
            {
                // A value that isn't an int is the fallback too
                renameLimit = config.TryGetEntry("diff.renamelimit", out var entry) && GitConfig.TryParseInt32(entry.Value, out int limit)
                    ? limit
                    : DefaultRenameLimit;
            }

            if (renameLimit == 0)
            {
                renameLimit = DefaultRenameLimit;
            }
        }

        opts.RenameLimit = unchecked((ulong)renameLimit);

        // The internal metric, with the whitespace setting
        if (given?.Metric is { } metric)
        {
            opts.Metric = metric;
        }
        else
        {
            GitHashSignatureOptions signatureOptions;

            if ((opts.Flags & GitDiffFindFlags.IgnoreWhitespace) != 0)
            {
                signatureOptions = GitHashSignatureOptions.IgnoreWhitespace;
            }
            else if ((opts.Flags & GitDiffFindFlags.DontIgnoreWhitespace) != 0)
            {
                signatureOptions = GitHashSignatureOptions.Normal;
            }
            else
            {
                signatureOptions = GitHashSignatureOptions.SmartWhitespace;
            }

            opts.Metric = new GitHashSignatureMetric(signatureOptions | GitHashSignatureOptions.AllowSmallFiles);
        }

        return opts;

        static ushort UseDefault(ushort value, ushort defaultValue) => value is 0 or > 100 ? defaultValue : value;
    }

    /// <summary>
    /// Adds a new deleted delta for the old side of <paramref name="delta"/>.
    /// </summary>
    private GitDiffDelta DeleteSideOfSplit(GitDiffDelta delta)
    {
        var deleted = delta.Duplicate();

        deleted.Status = GitDeltaType.Deleted;
        deleted.FileCount = 1;
        deleted.newFile = new GitDiffFile
        {
            Path = deleted.oldFile.Path,
            Flags = GitDiffFlags.ValidID,
            Id = new GitObjectID(this.options.ObjectIdType)
        };

        return deleted;
    }

    /// <summary>
    /// Returns a new delta list without the deltas to delete, and with the deltas to split split (when
    /// <paramref name="actuallySplit"/>).
    /// </summary>
    private void ApplySplitsAndDeletes(bool actuallySplit)
    {
        var onto = new List<GitDiffDelta>(this.deltas.Count);

        foreach (var delta in this.deltas)
        {
            if ((delta.Flags & FlagToDelete) != 0)
            {
                continue;
            }

            if ((delta.Flags & FlagToSplit) != 0 && actuallySplit)
            {
                delta.Similarity = 0;

                onto.Add(this.DeleteSideOfSplit(delta));

                delta.Status = this.NewSource == GitIteratorType.WorkDir ? GitDeltaType.Untracked : GitDeltaType.Added;
                delta.FileCount = 1;
                delta.oldFile = new GitDiffFile
                {
                    Path = delta.newFile.Path,
                    Flags = GitDiffFlags.ValidID,
                    Id = new GitObjectID(this.options.ObjectIdType)
                };
            }

            // Clean up the delta before inserting it into the new list
            delta.Flags &= ~InternalFlags;

            if (delta.Status != GitDeltaType.Copied
                && delta.Status != GitDeltaType.Renamed
                && (delta.Status != GitDeltaType.Modified || actuallySplit))
            {
                delta.Similarity = 0;
            }

            onto.Add(delta);
        }

        this.deltas = onto;
        this.SortDeltas(this.IsSortedIgnoreCase ? GitDiffDelta.Comparer.CaseInsensitive : GitDiffDelta.Comparer.CaseSensitive);
    }

    // The old (even) or new (odd) file of a delta
    private ref GitDiffFile SimilarityFile(int index)
    {
        var delta = this.deltas[index / 2];
        return ref (index & 1) != 0 ? ref delta.newFile : ref delta.oldFile;
    }

    /// <summary>
    /// Resolves the size of a file that isn't known yet (outside the working directory).
    /// </summary>
    private void SimilarityInit(int index)
    {
        var source = (index & 1) != 0 ? this.NewSource : this.OldSource;
        ref var file = ref this.SimilarityFile(index);

        if ((file.Flags & GitDiffFlags.ValidSize) != 0 || source == GitIteratorType.WorkDir)
        {
            return;
        }

        // Resolving a zero size fails without a repository, as for a parsed diff.
        if (this.Repository is not { } repo)
        {
            throw new GitException("the contents of the files can't be compared without a repository");
        }

        if (!repo.ObjectDatabase.TryReadHeader(in file.Id, out long size, out _))
        {
            throw new GitObjectNotFoundException($"object not found - no match for id ({file.Id})");
        }

        file.Size = size;
        file.Flags |= GitDiffFlags.ValidSize;
    }

    /// <summary>
    /// The signature of a file, from the working directory or the object database.
    /// </summary>
    private void SimilaritySignature(in FindOptions opts, int index, object?[] cache)
    {
        var source = (index & 1) != 0 ? this.NewSource : this.OldSource;
        ref var file = ref this.SimilarityFile(index);

        if (source == GitIteratorType.WorkDir)
        {
            string path = this.Repository!.GetWorkingDirectoryPath(file.Path);

            // Skip paths that aren't regular files
            if (!FileSystemHelpers.p_stat(path, out var stat) || !stat.st_mode.IsRegularFile)
            {
                return;
            }

            // TODO: apply the workdir-to-odb filters to the file data if necessary
            cache[index] = opts.Metric.FileSignature(in file, path);
        }
        else
        {
            // If the lookup fails, just skip this file in the similarity calculation
            if (this.Repository is not { } repo || !repo.Objects.TryLookup(in file.Id, out var obj, GitObjectType.Blob))
            {
                return;
            }

            var blob = (GitBlob)obj;

            // The index size may not be the actual blob size, if it was filtered
            if (file.Size != blob.RawSize)
            {
                file.Size = blob.RawSize;
            }

            cache[index] = opts.Metric.BufferSignature(in file, blob.GetRawContent().Span);
        }
    }

    /// <summary>
    /// Below 0 when the files can't be compared, 100 or more when they're an exact match, and 0 when they're
    /// completely different.
    /// </summary>
    private int SimilarityMeasure(in FindOptions opts, object?[] cache, int aIndex, int bIndex)
    {
        ref var aFile = ref this.SimilarityFile(aIndex);
        ref var bFile = ref this.SimilarityFile(bIndex);
        bool exactMatch = (opts.Flags & GitDiffFindFlags.ExactMatchOnly) != 0;

        // Only regular files are compared
        if (!IsBlobMode(aFile.Mode) || !IsBlobMode(bFile.Mode))
        {
            return -1;
        }

        // When an exact match is asked for, the missing ids are calculated now
        if (exactMatch)
        {
            if (aFile.Id.IsZero && this.OldSource == GitIteratorType.WorkDir && this.TryOidForFile(in aFile, out var aId))
            {
                aFile.Id = aId;
                aFile.Flags |= GitDiffFlags.ValidID;
            }

            if (bFile.Id.IsZero && this.NewSource == GitIteratorType.WorkDir && this.TryOidForFile(in bFile, out var bId))
            {
                bFile.Id = bId;
                bFile.Flags |= GitDiffFlags.ValidID;
            }
        }

        // The same id as a quick test
        if (aFile.Id == bFile.Id)
        {
            return 100;
        }

        // No signatures for an exact match
        if (exactMatch)
        {
            return 0;
        }

        // Set up the similarity data (the missing file sizes)
        if (cache[aIndex] == null)
        {
            this.SimilarityInit(aIndex);
        }

        if (cache[bIndex] == null)
        {
            this.SimilarityInit(bIndex);
        }

        // Files with sizes nowhere near each other aren't compared
        if (aFile.Size > 127 && bFile.Size > 127 && (aFile.Size > (bFile.Size << 3) || bFile.Size > (aFile.Size << 3)))
        {
            return -1;
        }

        // Update the signature cache as needed
        if (cache[aIndex] == null)
        {
            this.SimilaritySignature(opts, aIndex, cache);
        }

        if (cache[bIndex] == null)
        {
            this.SimilaritySignature(opts, bIndex, cache);
        }

        // The metric may leave files out (like ones that are too large)
        if (cache[aIndex] is { } aSignature && cache[bIndex] is { } bSignature)
        {
            return opts.Metric.Similarity(aSignature, bSignature);
        }

        return -1;
    }

    // A failed id computation leaves the id missing.
    internal bool TryOidForFile(in GitDiffFile file, out GitObjectID id)
    {
        try
        {
            id = this.OidForFile(file.Path, (uint)file.Mode, file.Size);
            return true;
        }
        catch (Exception ex) when (ex is GitException or IOException or UnauthorizedAccessException)
        {
            id = default;
            return false;
        }
    }

    /// <summary>
    /// The similarity of the two sides of a delta.
    /// </summary>
    /// <returns><see langword="false"/> when it failed.</returns>
    private bool CalcSelfSimilarity(in FindOptions opts, int deltaIndex, object?[] cache)
    {
        var delta = this.deltas[deltaIndex];

        if ((delta.Flags & FlagHasSelfSimilarity) != 0)
        {
            return true;
        }

        int similarity;

        try
        {
            similarity = this.SimilarityMeasure(opts, cache, 2 * deltaIndex, (2 * deltaIndex) + 1);
        }
        catch (Exception ex) when (ex is GitException or IOException or UnauthorizedAccessException)
        {
            return false;
        }

        if (similarity >= 0)
        {
            delta.Similarity = (ushort)similarity;
            delta.Flags |= FlagHasSelfSimilarity;
        }

        return true;
    }

    // The "remove unmodified" flag for things that aren't blobs (like submodules)
    private void HandleNonBlob(in FindOptions opts, int deltaIndex)
    {
        var delta = this.deltas[deltaIndex];

        if (IsBlobMode(delta.oldFile.Mode))
        {
            return;
        }

        if (delta.Status == GitDeltaType.Unmodified && (opts.Flags & GitDiffFindFlags.RemoveUnmodified) != 0)
        {
            delta.Flags |= FlagToDelete;
        }
    }

    /// <summary>
    /// Whether a delta can be a rename target: added, renamed, copied and split modified files (and untracked ones
    /// when asked for).
    /// </summary>
    private bool IsRenameTarget(in FindOptions opts, int deltaIndex, object?[] cache)
    {
        var delta = this.deltas[deltaIndex];

        // Skip things that aren't plain blobs
        if (!IsBlobMode(delta.newFile.Mode))
        {
            return false;
        }

        switch (delta.Status)
        {
            case GitDeltaType.Unmodified:
            case GitDeltaType.Deleted:
            case GitDeltaType.Ignored:
            case GitDeltaType.Conflicted:
                return false;

            case GitDeltaType.Modified:
                if ((opts.Flags & (GitDiffFindFlags.FindRewrites | GitDiffFindFlags.FindRenamesFromRewrites)) == 0)
                {
                    return false;
                }

                if (!this.CalcSelfSimilarity(opts, deltaIndex, cache))
                {
                    return false;
                }

                if ((opts.Flags & GitDiffFindFlags.BreakRewrites) != 0 && delta.Similarity < opts.BreakRewriteThreshold)
                {
                    delta.Flags |= FlagToSplit;
                    break;
                }

                if ((opts.Flags & GitDiffFindFlags.FindRenamesFromRewrites) != 0 && delta.Similarity < opts.RenameFromRewriteThreshold)
                {
                    delta.Flags |= FlagToSplit;
                    break;
                }

                return false;

            case GitDeltaType.Untracked:
                if ((opts.Flags & GitDiffFindFlags.FindForUntracked) == 0)
                {
                    return false;
                }

                break;

            default:
                // All the other statuses are checked
                break;
        }

        delta.Flags |= FlagIsRenameTarget;
        return true;
    }

    /// <summary>
    /// Whether a delta can be a rename source: deleted and type-changed files, unmodified ones for copies from them,
    /// and modified ones for copies or when they can be split.
    /// </summary>
    private bool IsRenameSource(in FindOptions opts, int deltaIndex, object?[] cache)
    {
        var delta = this.deltas[deltaIndex];

        // Skip things that aren't blobs
        if (!IsBlobMode(delta.oldFile.Mode))
        {
            return false;
        }

        switch (delta.Status)
        {
            case GitDeltaType.Added:
            case GitDeltaType.Untracked:
            case GitDeltaType.Unreadable:
            case GitDeltaType.Ignored:
            case GitDeltaType.Conflicted:
                return false;

            case GitDeltaType.Deleted:
            case GitDeltaType.TypeChange:
                break;

            case GitDeltaType.Unmodified:
                if ((opts.Flags & GitDiffFindFlags.FindCopiesFromUnmodified) == 0)
                {
                    return false;
                }

                if ((opts.Flags & GitDiffFindFlags.RemoveUnmodified) != 0)
                {
                    delta.Flags |= FlagToDelete;
                }

                break;

            default:
                // Modified, renamed or copied: when finding copies, this could be a source
                if ((opts.Flags & GitDiffFindFlags.FindCopies) != 0)
                {
                    break;
                }

                // Otherwise, this is only a source when it can be split
                if ((opts.Flags & (GitDiffFindFlags.FindRewrites | GitDiffFindFlags.FindRenamesFromRewrites)) == 0)
                {
                    return false;
                }

                if (!this.CalcSelfSimilarity(opts, deltaIndex, cache))
                {
                    return false;
                }

                if ((opts.Flags & GitDiffFindFlags.BreakRewrites) != 0 && delta.Similarity < opts.BreakRewriteThreshold)
                {
                    delta.Flags |= FlagToSplit;
                    break;
                }

                if ((opts.Flags & GitDiffFindFlags.FindRenamesFromRewrites) != 0 && delta.Similarity < opts.RenameFromRewriteThreshold)
                {
                    break;
                }

                return false;
        }

        delta.Flags |= FlagIsRenameSource;
        return true;
    }

    /// <summary>
    /// Finds the best matches of the sources and targets, then rewrites the deltas with the renames and copies.
    /// </summary>
    private void FindAndApplyMatches(
        in FindOptions opts,
        object?[] cache,
        int sourceCount,
        int targetCount,
        ref int rewriteCount,
        ref int updateCount)
    {
        int deltaCount = this.deltas.Count;
        bool findCopies = (opts.Flags & GitDiffFindFlags.FindCopies) != 0;

        var src2tgt = new Match[deltaCount];
        var tgt2src = new Match[deltaCount];
        var tgt2srcCopy = findCopies ? new Match[deltaCount] : null;

        // Find the best-fit matches for the rename and copy candidates, again whenever a mapping was bumped
        int bumped;

        do
        {
            int triedTargets = 0;
            bumped = 0;

            for (int t = 0; t < deltaCount; t++)
            {
                // Skip things that are not rename targets
                if ((this.deltas[t].Flags & FlagIsRenameTarget) == 0)
                {
                    continue;
                }

                ulong triedSources = 0;

                for (int s = 0; s < deltaCount; s++)
                {
                    // Skip things that are not rename sources
                    if ((this.deltas[s].Flags & FlagIsRenameSource) == 0)
                    {
                        continue;
                    }

                    // The similarity of this pair (not the self-similarity, which isn't measured here)
                    int result = s == t ? -1 : this.SimilarityMeasure(opts, cache, 2 * s, (2 * t) + 1);

                    if (result < 0)
                    {
                        continue;
                    }

                    ushort similarity = (ushort)result;

                    // Is this a better rename?
                    if (tgt2src[t].Similarity < similarity && src2tgt[s].Similarity < similarity)
                    {
                        // Eject the old mappings
                        if (src2tgt[s].Similarity > 0)
                        {
                            tgt2src[src2tgt[s].Index].Similarity = 0;
                            bumped++;
                        }

                        if (tgt2src[t].Similarity > 0)
                        {
                            src2tgt[tgt2src[t].Index].Similarity = 0;
                            bumped++;
                        }

                        // Write the new mapping
                        tgt2src[t] = new Match(s, similarity);
                        src2tgt[s] = new Match(t, similarity);
                    }

                    // Keep the best absolute match for copies
                    if (tgt2srcCopy != null && tgt2srcCopy[t].Similarity < similarity)
                    {
                        tgt2srcCopy[t] = new Match(s, similarity);
                    }

                    if (++triedSources >= (ulong)sourceCount)
                    {
                        break;
                    }

                    // A cap on the most sources examined for each target
                    if (triedSources > opts.RenameLimit)
                    {
                        break;
                    }
                }

                if (++triedTargets >= targetCount)
                {
                    break;
                }
            }
        }
        while (bumped > 0);

        // Rewrite the deltas with the renames and copies. Deltas added here (the deleted sides of splits) aren't targets,
        // even though this loop reaches them.
        for (int t = 0; t < this.deltas.Count; t++)
        {
            var target = this.deltas[t];

            // Skip things that are not rename targets
            if ((target.Flags & FlagIsRenameTarget) == 0)
            {
                continue;
            }

            // Was this delta the target of a similarity?
            Match best;

            if (tgt2src[t].Similarity != 0)
            {
                best = tgt2src[t];
            }
            else if (tgt2srcCopy != null && tgt2srcCopy[t].Similarity != 0)
            {
                best = tgt2srcCopy[t];
            }
            else
            {
                continue;
            }

            int s = best.Index;
            var source = this.deltas[s];

            // How a match rewrites the deltas, by the type of source and target:
            // 1. A deleted source and an added, untracked or ignored target: a rename
            // 2. A deleted source and a split or type-changed target: a rename and a delete
            // 3. A split or type-changed source and an added, untracked or ignored target: an add and a rename
            // 4. A split or type-changed source and target: a rename and a split
            // 5. Any other source and an added, untracked or ignored target: the source and a copy
            if (source.Status == GitDeltaType.Deleted)
            {
                if (IsNewOnly(target))
                {
                    if (best.Similarity < opts.RenameThreshold)
                    {
                        continue;
                    }

                    MakeRename(target, source, best.Similarity);

                    source.Flags |= FlagToDelete;
                    rewriteCount++;
                }
                else
                {
                    Assert(IsSplit(target));

                    if (best.Similarity < opts.RenameFromRewriteThreshold)
                    {
                        continue;
                    }

                    var swap = target.oldFile;

                    MakeRename(target, source, best.Similarity);
                    rewriteCount--;

                    Assert(source.Status == GitDeltaType.Deleted);
                    source.oldFile = swap;
                    source.newFile = new GitDiffFile
                    {
                        Path = source.oldFile.Path,
                        Flags = GitDiffFlags.ValidID,
                        Id = new GitObjectID(this.options.ObjectIdType)
                    };

                    updateCount++;

                    if (src2tgt[t].Similarity > 0 && src2tgt[t].Index > t)
                    {
                        // What used to be at source t is now at source s
                        tgt2src[src2tgt[t].Index].Index = s;
                    }
                }
            }
            else if (IsSplit(source))
            {
                if (IsNewOnly(target))
                {
                    if (best.Similarity < opts.RenameThreshold)
                    {
                        continue;
                    }

                    MakeRename(target, source, best.Similarity);

                    source.Status = this.NewSource == GitIteratorType.WorkDir ? GitDeltaType.Untracked : GitDeltaType.Added;
                    source.FileCount = 1;
                    source.oldFile = new GitDiffFile
                    {
                        Path = source.newFile.Path,
                        Flags = GitDiffFlags.ValidID,
                        Id = new GitObjectID(this.options.ObjectIdType)
                    };

                    source.Flags &= ~FlagToSplit;
                    rewriteCount--;

                    updateCount++;
                }
                else
                {
                    Assert(IsSplit(source));

                    if (best.Similarity < opts.RenameFromRewriteThreshold)
                    {
                        continue;
                    }

                    var swap = target.oldFile;

                    MakeRename(target, source, best.Similarity);
                    rewriteCount--;
                    updateCount++;

                    source.oldFile = swap;

                    // Once a new element is swapped into place, its split and rename-target flags are cleared.
                    if (tgt2src[s].Index == t && tgt2src[s].Similarity > opts.RenameFromRewriteThreshold)
                    {
                        source.Status = GitDeltaType.Renamed;
                        source.Similarity = tgt2src[s].Similarity;
                        tgt2src[s].Similarity = 0;
                        source.Flags &= ~(FlagToSplit | FlagIsRenameTarget);
                        rewriteCount--;
                    }
                    else if (src2tgt[t].Similarity > 0 && src2tgt[t].Index > t)
                    {
                        // Otherwise, if a source was just overwritten, update the mapping: what used to be at
                        // source t is now at source s
                        tgt2src[src2tgt[t].Index].Index = s;
                    }

                    updateCount++;
                }
            }
            else if (findCopies)
            {
                if (tgt2srcCopy![t].Similarity < opts.CopyThreshold)
                {
                    continue;
                }

                // Always use the best possible source for a copy
                best = tgt2srcCopy[t];
                source = this.deltas[best.Index];

                if (IsSplit(target))
                {
                    this.deltas.Add(this.DeleteSideOfSplit(target));
                    rewriteCount--;
                }

                if (!IsSplit(target) && !IsNewOnly(target))
                {
                    continue;
                }

                target.Status = GitDeltaType.Copied;
                target.Similarity = best.Similarity;
                target.FileCount = 2;
                target.oldFile = source.oldFile;
                target.Flags &= ~FlagToSplit;

                updateCount++;
            }
        }

        static void Assert(bool condition)
        {
            Debug.Assert(condition);

            if (!condition)
            {
                throw new GitInternalException("unexpected delta state in rename detection");
            }
        }
    }

    private record struct Match(int Index, ushort Similarity);

    /// <summary>The normalized <see cref="GitDiffFindOptions"/>.</summary>
    private struct FindOptions
    {
        public GitDiffFindFlags Flags;
        public ushort RenameThreshold;
        public ushort RenameFromRewriteThreshold;
        public ushort CopyThreshold;
        public ushort BreakRewriteThreshold;
        public ulong RenameLimit;
        public GitDiffSimilarityMetric Metric;
    }
}
