#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

using SharpGit2.Benchmarks.LibGit2.Marshalling;
using SharpGit2.Benchmarks.LibGit2.Native;

public static unsafe partial class GitNativeApi
{    /// <summary>
    /// Sets the current head to the specified commit oid and optionally resets the index and working tree to match.
    /// </summary>
    /// <param name="repository">Repository where to perform the reset operation.</param>
    /// <param name="target">
    /// Committish to which the Head should be moved to. This object must belong to the given <paramref name="repository"/>
    /// and can either be a <see cref="GitCommit"/> or a <see cref="GitTag"/>. When a <see cref="GitTag"/> is being passed,
    /// it should be dereferenceable to a <see cref="GitCommit"/> whose oid will be used as the target of the branch.
    /// </param>
    /// <param name="reset_type">Kind of reset operation to perform.</param>
    /// <param name="options">
    /// Optional checkout options to be used for a HARD reset.
    /// The checkout_strategy field will be overridden (based on <paramref name="reset_type"/>).
    /// This parameter can be used to propagate notify and progress callbacks.
    /// </param>
    /// <returns>0 on success, or an error code</returns>
    /// <remarks>
    /// SOFT reset means the Head will be moved to the commit.
    /// <br/><br/>
    /// MIXED reset will trigger a SOFT reset, plus the index will be replaced with the content of the commit tree.
    /// <br/><br/>
    /// HARD reset will trigger a MIXED reset and the working directory will be replaced with the content of the index.
    /// (Untracked and ignored files will be left alone, however.)
    /// </remarks>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_reset(
        Git2.Repository* repository,
        Git2.Object* target,
        GitResetType reset_type,
        GitCheckoutOptions* options);

    /// <summary>
    /// Updates some entries in the index from the target commit tree.
    /// </summary>
    /// <param name="repository">Repository where to perform the reset operation.</param>
    /// <param name="target">The committish which content will be used to reset the content of the index.</param>
    /// <param name="pathspecs">List of pathspecs to operate on.</param>
    /// <returns>0 on success, or an error code</returns>
    /// <remarks>
    /// The scope of the updated entries is determined by the paths being passed in the <paramref name="pathspecs"/> parameters.
    /// <br/><br/>
    /// Passing a <see langword="null"/> <paramref name="target"/> will result in removing entries in the index matching the provided pathspecs.
    /// </remarks>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_reset_default(
        Git2.Repository* repository,
        Git2.Object* target,
        [MarshalUsing(typeof(StringArrayMarshaller))] ReadOnlySpan<string> pathspecs);

    /// <summary>
    /// Sets the current head to the specified commit oid and optionally resets the index and working tree to match.
    /// </summary>
    /// <param name="repository">Repository where to perform the reset operation.</param>
    /// <param name="commit">Committish to which the Head should be moved to.</param>
    /// <param name="reset_type">Kind of reset operation to perform.</param>
    /// <param name="options">
    /// Optional checkout options to be used for a HARD reset.
    /// The checkout_strategy field will be overridden (based on <paramref name="reset_type"/>).
    /// This parameter can be used to propagate notify and progress callbacks.
    /// </param>
    /// <returns>0 on success, or an error code</returns>
    /// <remarks>
    /// Behaves like <see cref="git_reset(Git2.Repository*, Git2.Object*, GitResetType, Native.GitCheckoutOptions*)"/>,
    /// but takes an annotated commit, which lets you specify which extended sha syntax string was specified by a user,
    /// allowing for more exact reflog messages.
    /// </remarks>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_reset_from_annotated(
        Git2.Repository* repository,
        Git2.AnnotatedCommit* commit,
        GitResetType reset_type,
        GitCheckoutOptions* options);
}
