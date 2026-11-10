using JetBrains.Annotations;

namespace SharpGit2.Managed.Diff;

/// <summary>
/// Options for <see cref="GitDiff.FindSimilar"/>.
/// </summary>
/// <remarks>
/// A threshold of 0 (or above 100) means the default: 50 for renames and copies, 60 for breaking rewrites.
/// </remarks>
[PublicAPI]
public sealed class GitDiffFindOptions
{
    /// <summary>
    /// What to look for. With none of the <see cref="GitDiffFindFlags.FindAll"/> flags (<see
    /// cref="GitDiffFindFlags.FindByConfig"/>), renames are looked for as the <c>diff.renames</c> configuration says
    /// (by default, renames; with <c>copies</c>, renames and copies).
    /// </summary>
    public GitDiffFindFlags Flags { get; set; }

    /// <summary>The similarity for a file to be a rename (like <c>git diff -M</c>).</summary>
    public ushort RenameThreshold { get; set; }

    /// <summary>The similarity below which a modified file is a rename source (like the 1st number of <c>-B</c>).</summary>
    public ushort RenameFromRewriteThreshold { get; set; }

    /// <summary>The similarity for a file to be a copy (like <c>git diff -C</c>).</summary>
    public ushort CopyThreshold { get; set; }

    /// <summary>The similarity below which a modified file is split (like the 2nd number of <c>-B</c>).</summary>
    public ushort BreakRewriteThreshold { get; set; }

    /// <summary>
    /// The most sources each target is compared with; 0 for the <c>diff.renameLimit</c> configuration, by default
    /// 1000.
    /// </summary>
    public int RenameLimit { get; set; }

    /// <summary>
    /// How to measure the similarity of files; <see langword="null"/> for the default (a <see cref="GitHashSignature"/>,
    /// with the whitespace setting of <see cref="Flags"/>).
    /// </summary>
    public GitDiffSimilarityMetric? Metric { get; set; }
}

/// <summary>
/// A way to measure how similar files are, for rename detection.
/// </summary>
/// <remarks>
/// The signature of each file is made once, and then compared with the signatures of other files. A signature that
/// is <see cref="IDisposable"/> is disposed when the detection is done.
/// </remarks>
[PublicAPI]
public abstract class GitDiffSimilarityMetric
{
    /// <summary>
    /// The signature of a file in the working directory, or <see langword="null"/> to leave the file out.
    /// </summary>
    /// <param name="file">The file.</param>
    /// <param name="fullPath">The path of the file on disk.</param>
    public abstract object? FileSignature(in GitDiffFile file, string fullPath);

    /// <summary>
    /// The signature of the contents of a blob, or <see langword="null"/> to leave the file out.
    /// </summary>
    /// <param name="file">The file.</param>
    /// <param name="buffer">Its contents.</param>
    public abstract object? BufferSignature(in GitDiffFile file, ReadOnlySpan<byte> buffer);

    /// <summary>
    /// How similar two signatures are: 100 or more when they're the same, 0 when they're completely different, and
    /// negative when they can't be compared.
    /// </summary>
    public abstract int Similarity(object signatureA, object signatureB);
}

/// <summary>
/// The default metric: <see cref="GitHashSignature"/>.
/// </summary>
internal sealed class GitHashSignatureMetric(GitHashSignatureOptions options) : GitDiffSimilarityMetric
{
    public override object FileSignature(in GitDiffFile file, string fullPath) => GitHashSignature.CreateFromFile(fullPath, options);

    public override object BufferSignature(in GitDiffFile file, ReadOnlySpan<byte> buffer) => GitHashSignature.Create(buffer, options);

    public override int Similarity(object signatureA, object signatureB)
        => GitHashSignature.Compare((GitHashSignature)signatureA, (GitHashSignature)signatureB);
}
