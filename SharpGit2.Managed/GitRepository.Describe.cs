using SharpGit2.Managed.Describe;

namespace SharpGit2.Managed;

public partial class GitRepository
{
    /// <summary>
    /// Describes HEAD like <see cref="GitObject.Describe"/>, and marks the result dirty when the working directory has
    /// changes (see <see cref="GitDescribeFormatOptions.DirtySuffix"/>).
    /// </summary>
    public GitDescribeResult DescribeWorkDir(GitDescribeOptions? options = null) => GitDescribe.DescribeWorkDir(this, options);
}
