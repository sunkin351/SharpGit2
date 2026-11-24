using System.Buffers;
using System.IO.Compression;

using CommunityToolkit.HighPerformance.Buffers;

using SharpGit2.Managed.Checkout;
using SharpGit2.Managed.Diff;
using SharpGit2.Managed.Index;
using SharpGit2.Managed.Internal;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.Apply;

/// <summary>
/// Applies patches to file contents.
/// </summary>
internal static class GitApply
{
    // The state shared by the hunks of one file
    private struct HunksContext
    {
        public GitApplyHunkCallback? HunkCallback;
        public long SkippedNewLines;
        public long SkippedOldLines;
    }

    /// <summary>
    /// Applies <paramref name="patch"/> to <paramref name="source"/>.
    /// </summary>
    /// <param name="output">Receives the patched contents.</param>
    /// <param name="filename">The path of the patched file, or <see langword="null"/> when the patch deletes it.</param>
    /// <param name="mode">The mode of the patched file, or 0 when the patch deletes it.</param>
    /// <returns><see langword="false"/> when the hunk callback stopped applying.</returns>
    /// <exception cref="GitApplyFailedException">The patch doesn't apply to <paramref name="source"/>.</exception>
    /// <exception cref="GitPatchException">The binary data of the patch is corrupt.</exception>
    /// <param name="source">The contents of the file before the patch.</param>
    /// <param name="patch">The patch of the file.</param>
    /// <param name="options">The apply options, or <see langword="null"/> for the defaults.</param>
    internal static bool ApplyPatch(
        ArrayPoolBufferWriter<byte> output,
        out string? filename,
        out GitFileMode mode,
        ReadOnlyMemory<byte> source,
        GitPatch patch,
        GitApplyOptions? options)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(patch);

        var context = new HunksContext { HunkCallback = options?.HunkCallback };
        var delta = patch.Delta;

        filename = null;
        mode = 0;

        if ((delta.Flags & GitDiffFlags.Binary) != 0)
        {
            ApplyBinary(output, source.Span, patch);
        }
        else if (patch.Hunks.Count > 0)
        {
            if (!ApplyHunks(output, source, patch, ref context))
            {
                return false;
            }
        }
        else
        {
            output.Write(source.Span);
        }

        if (delta.Status == GitDeltaType.Deleted && output.WrittenCount > 0)
        {
            throw new GitApplyFailedException("removal patch leaves file contents");
        }

        if (delta.Status != GitDeltaType.Deleted)
        {
            filename = delta.NewFile.Path;
            mode = delta.NewFile.Mode != 0 ? delta.NewFile.Mode : GitFileMode.Blob;
        }

        return true;
    }

    // The lines of the contents, each with its newline
    private static List<ReadOnlyMemory<byte>> SplitLines(ReadOnlyMemory<byte> contents)
    {
        var lines = new List<ReadOnlyMemory<byte>>();
        var span = contents.Span;
        int start = 0;

        while (start < span.Length)
        {
            int newline = span.Slice(start).IndexOf((byte)'\n');
            int end = newline < 0 ? span.Length : start + newline + 1;

            lines.Add(contents[start..end]);
            start = end;
        }

        return lines;
    }

    // Whether a hunk matches the image at a line
    private static bool MatchHunk(List<ReadOnlyMemory<byte>> image, List<ReadOnlyMemory<byte>> preimage, int lineNumber)
    {
        // The hunk must lie within the image boundaries
        if (preimage.Count + (long)lineNumber > image.Count)
        {
            return false;
        }

        for (int i = 0; i < preimage.Count; i++)
        {
            if (!preimage[i].Span.SequenceEqual(image[lineNumber + i].Span))
            {
                return false;
            }
        }

        return true;
    }

    // Applies one hunk to the image
    private static bool ApplyHunk(List<ReadOnlyMemory<byte>> image, GitDiffHunk hunk, ref HunksContext context)
    {
        if (context.HunkCallback is { } callback)
        {
            switch (callback(hunk))
            {
                case GitApplyCallbackResult.Apply:
                    break;
                case GitApplyCallbackResult.Skip:
                    context.SkippedNewLines += hunk.NewLines;
                    context.SkippedOldLines += hunk.OldLines;
                    return true;
                default:
                    return false;
            }
        }

        var preimage = new List<ReadOnlyMemory<byte>>();
        var postimage = new List<ReadOnlyMemory<byte>>();
        var lines = hunk.Lines;

        for (int i = 0; i < lines.Count; i++)
        {
            var line = lines[i];

            switch (line.Origin)
            {
                case GitDiffLineType.ContextEOFNL:
                case GitDiffLineType.DeleteEOFNL:
                case GitDiffLineType.AddEOFNL:
                    // The line before has no newline in its file. The copies in the images are shortened, and the patch's own line
                    // is left as it was parsed
                    if (i > 0 && lines[i - 1] is { Content: { IsEmpty: false } content } previous
                        && content.Span[^1] == (byte)'\n')
                    {
                        var trimmed = content[..^1];

                        switch (previous.Origin)
                        {
                            case GitDiffLineType.Context:
                                preimage[^1] = trimmed;
                                postimage[^1] = trimmed;
                                break;
                            case GitDiffLineType.Deletion:
                                preimage[^1] = trimmed;
                                break;
                            case GitDiffLineType.Addition:
                                postimage[^1] = trimmed;
                                break;
                        }
                    }

                    break;
                case GitDiffLineType.Context:
                    preimage.Add(line.Content);
                    postimage.Add(line.Content);
                    break;
                case GitDiffLineType.Deletion:
                    preimage.Add(line.Content);
                    break;
                case GitDiffLineType.Addition:
                    postimage.Add(line.Content);
                    break;
            }
        }

        // A negative line number is clamped to the end of the image
        long lineNumber = hunk.NewStart != 0
            ? hunk.NewStart - context.SkippedNewLines + context.SkippedOldLines - 1
            : 0;

        // Find the line the hunk applies at; a line outside the image counts as its end
        if (lineNumber < 0 || lineNumber > image.Count)
        {
            lineNumber = image.Count;
        }

        if (!MatchHunk(image, preimage, (int)lineNumber))
        {
            throw new GitApplyFailedException($"hunk at line {hunk.NewStart} did not apply");
        }

        // Replace the preimage lines of the hunk with its postimage
        image.RemoveRange((int)lineNumber, preimage.Count);
        image.InsertRange((int)lineNumber, postimage);

        return true;
    }

    // Applies the hunks of one file to its image
    private static bool ApplyHunks(ArrayPoolBufferWriter<byte> output, ReadOnlyMemory<byte> source, GitPatch patch, ref HunksContext context)
    {
        var image = SplitLines(source);

        foreach (var hunk in patch.Hunks)
        {
            if (!ApplyHunk(image, hunk, ref context))
            {
                return false;
            }
        }

        foreach (var line in image)
        {
            output.Write(line.Span);
        }

        return true;
    }

    // Applies a binary delta to the source
    private static void ApplyBinaryDelta(ArrayPoolBufferWriter<byte> output, ReadOnlySpan<byte> source, in GitDiffBinaryFile binaryFile)
    {
        // No data means identical contents
        if (binaryFile.Data.IsEmpty)
        {
            output.Write(source);
            return;
        }

        byte[] inflated = Inflate(binaryFile.Data.Span, binaryFile.InflatedLength);

        switch (binaryFile.Type)
        {
            case GitDiffBinaryType.Delta:
                try
                {
                    GitDelta.Apply(source, inflated, output);
                }
                catch (Exception e) when (e is ArgumentException or InvalidDataException or GitObjectDatabaseException)
                {
                    throw new GitApplyFailedException($"binary delta did not apply: {e.Message}", e);
                }

                break;
            case GitDiffBinaryType.Literal:
                output.Write(inflated);
                break;
            default:
                throw new GitApplyFailedException("unknown binary delta type");
        }
    }

    /// <summary>
    /// Inflates a zlib-compressed buffer, and checks the length of a binary patch's delta.
    /// </summary>
    private static byte[] Inflate(ReadOnlySpan<byte> data, long expectedLength)
    {
        if ((ulong)expectedLength >= (ulong)Array.MaxLength)
        {
            throw new GitApplyFailedException("inflated delta does not match expected length");
        }

        // One spare byte: ZLibDecoder reads nothing (not even the checksum) without room to write, and the spare byte
        // catches data that inflates beyond the expected length
        byte[] buffer = new byte[expectedLength + 1];

        using var decoder = new ZLibDecoder();
        var status = decoder.Decompress(data, buffer, out int consumed, out int written);

        switch (status)
        {
            case OperationStatus.Done when consumed < data.Length:
                throw new GitPatchException("zlib input had trailing garbage");
            case OperationStatus.Done:
                break;
            case OperationStatus.DestinationTooSmall:
                throw new GitApplyFailedException("inflated delta does not match expected length");
            case OperationStatus.NeedMoreData:
                throw new GitPatchException("premature end of zlib stream");
            default:
                throw new GitPatchException("invalid zlib data in binary patch");
        }

        if (written != expectedLength)
        {
            throw new GitApplyFailedException("inflated delta does not match expected length");
        }

        Array.Resize(ref buffer, written);
        return buffer;
    }

    // Applies one delta to its file
    private static bool ApplyOne(
        GitRepository repository,
        GitReader preimageReader,
        GitIndex? preimage,
        GitReader postimageReader,
        GitIndex postimage,
        GitDiff diff,
        HashSet<string> removedPaths,
        int index,
        GitApplyOptions options)
    {
        // A delta left out by the diff options has no patch, so there's nothing to apply for it, like git
        if (diff.GetPatch(index) is not { } patch)
        {
            return true;
        }

        var delta = patch.Delta;

        if (options.DeltaCallback is { } deltaCallback)
        {
            switch (deltaCallback(delta))
            {
                case GitApplyCallbackResult.Apply:
                    break;
                case GitApplyCallbackResult.Skip:
                    return true;
                default:
                    return false;
            }
        }

        // A modification delta needs the file to exist under its old name
        if (delta.Status != GitDeltaType.Renamed && delta.Status != GitDeltaType.Added
            && removedPaths.Contains(delta.OldFile.Path))
        {
            throw new GitApplyFailedException($"path '{delta.OldFile.Path}' has been renamed or deleted");
        }

        ReadOnlyMemory<byte> preContents = default;
        GitObjectID preId = default;
        GitFileMode preFileMode = default;
        bool skipPreimage = false;

        // A second delta to a file that an earlier one already changed starts from that result (the postimage), not from
        // the index or working directory. Renames are excluded: they come before other deltas on the file, which are
        // applied to the target name.
        if (delta.Status != GitDeltaType.Renamed
            && postimageReader.Read(delta.OldFile.Path, out preContents, out preId, out preFileMode) == GitReaderResult.Found)
        {
            skipPreimage = true;
        }

        if (!skipPreimage && delta.Status != GitDeltaType.Added)
        {
            switch (preimageReader.Read(delta.OldFile.Path, out preContents, out preId, out preFileMode))
            {
                case GitReaderResult.Found:
                    break;
                case GitReaderResult.NotFound:
                    // The error names the path that's missing
                    throw new GitApplyFailedException($"{delta.OldFile.Path}: does not exist in the preimage");
                default:
                    // Applying to both, the index doesn't match the working directory
                    throw new GitApplyFailedException($"{delta.OldFile.Path}: does not match index");
            }

            // The preimage of what's checked out: the contents the patch applied to, so that the checkout writes the
            // postimage over a file that was modified from HEAD (and only touches the patched paths). The mode from
            // the delta is used when there's one (an exact rename has none).
            preimage?.Add(new GitIndexEntry
            {
                Path = delta.OldFile.Path,
                Mode = (uint)(delta.OldFile.Mode != 0 ? delta.OldFile.Mode : preFileMode),
                Id = preId
            });
        }

        if (delta.Status != GitDeltaType.Deleted)
        {
            using var postContents = new ArrayPoolBufferWriter<byte>();

            if (!ApplyPatch(postContents, out string? filename, out var mode, preContents, patch, options))
            {
                return false;
            }

            var postId = repository.CreateBlob(postContents.WrittenSpan);

            postimage.Add(new GitIndexEntry { Path = filename!, Mode = (uint)mode, Id = postId });
        }

        if (delta.Status is GitDeltaType.Renamed or GitDeltaType.Deleted)
        {
            removedPaths.Add(delta.OldFile.Path);
        }

        if (delta.Status is GitDeltaType.Renamed or GitDeltaType.Added)
        {
            removedPaths.Remove(delta.NewFile.Path);
        }

        return true;
    }

    // Applies the deltas of a diff
    private static bool ApplyDeltas(
        GitRepository repository,
        GitReader preimageReader,
        GitIndex? preimage,
        GitReader postimageReader,
        GitIndex postimage,
        GitDiff diff,
        GitApplyOptions options)
    {
        var removedPaths = new HashSet<string>(StringComparer.Ordinal);

        for (int i = 0; i < diff.Count; i++)
        {
            if (!ApplyOne(repository, preimageReader, preimage, postimageReader, postimage, diff, removedPaths, i, options))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Applies a diff to a tree.
    /// </summary>
    internal static GitIndex? ApplyToTree(GitRepository repository, GitTree preimage, GitDiff diff, GitApplyOptions? options)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(preimage);
        ArgumentNullException.ThrowIfNull(diff);

        options ??= new GitApplyOptions();

        var preimageReader = GitReader.ForTree(preimage);

        // Start the postimage from the current tree; the diff replaces the entries it changes
        var postimage = new GitIndex(repository.ObjectIdType);
        postimage.ReadTree(preimage);

        var postimageReader = GitReader.ForIndex(repository, postimage);

        // Remove the old paths from the index before applying the diffs. This takes a full pass, so renames are handled
        // before the deltas are added.
        foreach (var delta in diff)
        {
            if (delta.Status is GitDeltaType.Deleted or GitDeltaType.Renamed && !postimage.Remove(delta.OldFile.Path, 0))
            {
                // The path must be in the index at stage 0
                throw new GitApplyFailedException($"index does not contain {delta.OldFile.Path} at stage 0");
            }
        }

        return ApplyDeltas(repository, preimageReader, null, postimageReader, postimage, diff, options) ? postimage : null;
    }

    // Applies the diff to the working directory
    private static void ApplyToWorkdir(GitRepository repository, GitDiff diff, GitIndex preimage, GitIndex postimage, GitApplyLocation location)
    {
        // Check out only the paths the diff affects, so other working directory changes are left alone
        var paths = new List<string>(diff.Count);

        foreach (var delta in diff)
        {
            paths.Add(delta.OldFile.Path);

            if (!string.Equals(delta.OldFile.Path, delta.NewFile.Path, StringComparison.Ordinal))
            {
                paths.Add(delta.NewFile.Path);
            }
        }

        var strategy = GitCheckoutStrategy.DisablePathspecMatch | GitCheckoutStrategy.DontWriteIndex;

        if (location == GitApplyLocation.WorkDir)
        {
            strategy |= GitCheckoutStrategy.DontUpdateIndex;
        }

        repository.CheckoutIndex(postimage, new GitCheckoutOptions
        {
            Strategy = strategy,
            Paths = paths,
            Baseline = preimage
        });
    }

    // Applies the diff to the index
    private static void ApplyToIndex(GitRepository repository, GitDiff diff, GitIndex postimage)
    {
        var index = repository.Index;

        // Remove the deleted and renamed paths from the index
        foreach (var delta in diff)
        {
            if (delta.Status is GitDeltaType.Deleted or GitDeltaType.Renamed && !index.Remove(delta.OldFile.Path, 0))
            {
                // The path must be in the index at stage 0
                throw new GitApplyFailedException($"index does not contain {delta.OldFile.Path} at stage 0");
            }
        }

        // Then add the changed files back to the index
        foreach (var entry in postimage)
        {
            index.Add(in entry);
        }
    }

    /// <summary>
    /// Applies a diff to the working directory, the index, or both.
    /// </summary>
    internal static bool Apply(GitRepository repository, GitDiff diff, GitApplyLocation location, GitApplyOptions? options)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(diff);

        options ??= new GitApplyOptions();

        // By default a patch is applied to the working directory; with `--cached` or `--index` it is applied to the contents
        // already in the index
        var preimageReader = location switch
        {
            GitApplyLocation.Both => GitReader.ForWorkdir(repository, validateIndex: true),
            GitApplyLocation.Index => GitReader.ForIndex(repository, null),
            GitApplyLocation.WorkDir => GitReader.ForWorkdir(repository, validateIndex: false),
            _ => throw new ArgumentOutOfRangeException(nameof(location), location, "unknown apply location")
        };

        // Build the preimage and postimage. They hold only the files the patch affects, so the full index isn't loaded:
        // the checkout writes only those files.
        var preimage = new GitIndex(repository.ObjectIdType);
        var postimage = new GitIndex(repository.ObjectIdType);
        var postimageReader = GitReader.ForIndex(repository, postimage);

        bool check = (options.Flags & GitApplyFlags.Check) != 0;

        using var indexWriter = check ? null : new GitIndexWriter(repository.Index);

        if (!ApplyDeltas(repository, preimageReader, preimage, postimageReader, postimage, diff, options))
        {
            return false;
        }

        if (check)
        {
            return true;
        }

        switch (location)
        {
            case GitApplyLocation.Both:
            case GitApplyLocation.WorkDir:
                ApplyToWorkdir(repository, diff, preimage, postimage, location);
                break;
            case GitApplyLocation.Index:
                ApplyToIndex(repository, diff, postimage);
                break;
        }

        indexWriter!.Commit();
        return true;
    }

    // Applies a binary patch
    private static void ApplyBinary(ArrayPoolBufferWriter<byte> output, ReadOnlySpan<byte> source, GitPatch patch)
    {
        var binary = patch.Binary;

        if (!binary.ContainsData)
        {
            throw new GitApplyFailedException("patch does not contain binary data");
        }

        // Without data on either side the contents are identical (see ApplyBinaryDelta), so the deltas below give the
        // source back

        // First, apply the new file's delta to the source
        ApplyBinaryDelta(output, source, binary.NewFile);

        // Second, apply the old file's delta to sanity check the result: the reverse patch has to give the source
        using var reverse = new ArrayPoolBufferWriter<byte>();

        ApplyBinaryDelta(reverse, output.WrittenSpan, binary.OldFile);

        if (!source.SequenceEqual(reverse.WrittenSpan))
        {
            throw new GitApplyFailedException("binary patch did not apply cleanly");
        }
    }
}
