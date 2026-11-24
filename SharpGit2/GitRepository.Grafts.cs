using System.Collections.Immutable;
using System.Diagnostics;

using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed;

public partial class GitRepository
{
    /// <summary>
    /// Grafts from <c>info/grafts</c>. <see langword="null"/> until loaded (and for repositories that were not
    /// opened from disk, e.g. <see cref="WrapObjectDatabase"/>).
    /// </summary>
    internal GitGrafts? _grafts;

    /// <summary>
    /// Shallow boundaries from the <c>shallow</c> file: commits whose parents are treated as absent.
    /// </summary>
    internal GitGrafts? shallowGrafts;

    /// <summary>
    /// Determines whether this repository is a shallow clone: its <c>shallow</c> file exists and is not empty.
    /// </summary>
    /// <remarks>
    /// This checks the common directory, so a worktree of a shallow repository is shallow too.
    /// </remarks>
    public bool IsShallow()
    {
        string? directory = this.CommonDirectory ?? this.GitDirectory;

        if (string.IsNullOrEmpty(directory))
        {
            return false;
        }

        return FileSystemHelpers.p_lstat(GitPath.PosixJoin(directory, "shallow"), out var status)
            && status.st_size > 0;
    }

    /// <summary>
    /// Gets the replacement parents for a commit, if it is grafted or is a shallow boundary.
    /// </summary>
    /// <remarks>
    /// Explicit grafts take precedence over shallow boundaries.
    /// </remarks>
    internal bool TryGetGraftedParents(in GitObjectID commitId, out ImmutableArray<GitObjectID> parents)
    {
        if (this._grafts?.TryGetParents(in commitId, out parents) == true)
        {
            return true;
        }

        if (this.shallowGrafts?.TryGetParents(in commitId, out parents) == true)
        {
            return true;
        }

        parents = default;
        return false;
    }

    private void LoadGrafts()
    {
        bool changed;

        if (this._grafts != null && this.shallowGrafts != null)
        {
            changed = this._grafts.Refresh() | this.shallowGrafts.Refresh();
        }
        else if (!this.TryGetItemPath(GitRepositoryItemType.Info, out string? path))
        {
            // In-memory grafts for repositories without an on-disk layout.
            this._grafts ??= new GitGrafts(this.ObjectIdType, null);
            this.shallowGrafts ??= new GitGrafts(this.ObjectIdType, null);
            return;
        }
        else
        {
            changed = LoadOrRefresh(ref this._grafts, GitPath.PosixJoin(path, "grafts"), this.ObjectIdType)
                | LoadOrRefresh(ref this.shallowGrafts, GitPath.PosixJoin(this.GitDirectory, "shallow"), this.ObjectIdType);
        }

        if (changed)
        {
            this.InvalidateGraftedObjects();
        }

        static bool LoadOrRefresh(ref GitGrafts? grafts, string path, GitObjectIDType oidType)
        {
            if (grafts != null)
            {
                return grafts.Refresh();
            }

            grafts = GitGrafts.Open(path, oidType);
            return grafts.Count != 0;
        }
    }

    /// <summary>
    /// Cached commits carry the parents that applied when they were parsed, so they are stale once the grafts change.
    /// </summary>
    private void InvalidateGraftedObjects()
    {
        this.objectCache?.Clear();
    }

    internal GitObjectID[] GetShallowRoots()
    {
        if (this.shallowGrafts == null)
        {
            this.LoadGrafts();

            Debug.Assert(this.shallowGrafts != null);
        }
        else if (this.shallowGrafts.Refresh())
        {
            this.InvalidateGraftedObjects();
        }

        return this.shallowGrafts.ObjectIDs;
    }

    /// <summary>
    /// Replaces the repository's shallow boundaries with <paramref name="roots"/>, writing (or, when empty,
    /// deleting) the <c>shallow</c> file and reloading the grafts.
    /// </summary>
    internal void WriteShallowRoots(ReadOnlySpan<GitObjectID> roots)
    {
        if (string.IsNullOrEmpty(this.GitDirectory))
        {
            throw new GitException("Cannot write shallow roots for a repository without a git directory!");
        }

        string path = GitPath.PosixJoin(this.GitDirectory, "shallow");

        if (roots.IsEmpty)
        {
            File.Delete(path); // Does not throw if the file does not exist.
        }
        else
        {
            using var file = new GitFileBuffer(path, default, Constants.DefaultFileMode);

            Span<byte> line = stackalloc byte[GitObjectID.MaxHexSize + 1];

            foreach (ref readonly var root in roots)
            {
                Debug.Assert(root.IdType == this.ObjectIdType);

                bool success = root.TryFormat(line, out int written);
                Debug.Assert(success);

                line[written] = (byte)'\n';
                file.Write(line.Slice(0, written + 1));
            }

            file.Commit();
        }

        this.LoadGrafts();
    }
}
