using System.Runtime.CompilerServices;

using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed.CommitGraph;

public class GitCommitGraph : IDisposable
{
    internal const int MissingParentValue = 0x70000000;
    internal const int GenerationNumberMax = 0x3fffffff;
    internal const int GenerationNumberInfinity = unchecked((int)0xffffffff);

    private string fileName;
    private GitCommitGraphFile? file;
    private GitObjectIDType oidType;
    private bool @checked;
    private bool disposed;

    internal GitCommitGraph(string objectsDir, bool openFile, GitObjectIDType oidType)
    {
        this.oidType = oidType;

        this.fileName = GitPath.PosixJoin(objectsDir, "info/commit-graph");

        if (openFile)
        {
            this.file = GitCommitGraphFile.Open(this.fileName, this.oidType);
            this.@checked = true;
        }
    }

    public void Dispose()
    {
        if (this.disposed)
            return;

        this.disposed = true;
        this.file?.Dispose();
    }

    internal void Validate()
    {
        throw new NotImplementedException();
    }

    internal GitCommitGraphFile? GetFile()
    {
        if (!this.@checked)
        {
            // Checked once, whatever the result
            this.@checked = true;

            // A repository without a commit-graph simply has none
            if (File.Exists(this.fileName))
            {
                this.file = GitCommitGraphFile.Open(this.fileName, this.oidType);
            }
        }

        return this.file;
    }

    internal void Refresh()
    {
        if (!this.@checked)
            return;

        if (this.file == null || this.file.NeedsRefresh(this.fileName))
        {
            this.@checked = false;

            this.file?.Dispose();
            this.file = null;
        }
    }

    internal bool FileNeedsRefresh(string path)
    {
        throw new NotImplementedException();
    }

    public static GitCommitGraph Open(string objectsDir, GitObjectIDType oidType)
    {
        var graph = new GitCommitGraph(objectsDir, true, oidType);

        graph.Validate();

        return graph;
    }

    internal class Entry
    {
        /// <summary>
        /// The generation number of the commit, as stored in the graph.
        /// </summary>
        public int Generation;

        /// <summary>
        /// Time in seconds from UNIX epoch
        /// </summary>
        public long CommitTime;

        /// <summary>
        /// The number of parents of the commit
        /// </summary>
        public int ParentCount;

        /// <summary>
        /// The indices of the parent commits in the Commit Data table. The value of
        /// <see cref="GitCommitGraph.MissingParentValue"/> marks a position that has no parent.
        /// </summary>
        public ParentList ParentIndices;

        /// <summary>
        /// The position, in the Extra Edge List, of a parent after the first two.
        /// </summary>
        public uint ExtraParentsIndex;

        public GitObjectID TreeOid;

        public GitObjectID CommitOid;

        [InlineArray(2)]
        public struct ParentList
        {
            public int element;
        }
    }

}