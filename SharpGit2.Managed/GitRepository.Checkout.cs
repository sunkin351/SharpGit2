using SharpGit2.Managed.Checkout;
using SharpGit2.Managed.Index;
using SharpGit2.Managed.Internal;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed;

public sealed partial class GitRepository
{
    /// <summary>
    /// Updates the index and the working directory to match the tree of the commit HEAD points to.
    /// </summary>
    /// <remarks>
    /// This is not how to switch branches: changing HEAD and then calling this makes the working directory look dirty
    /// and leads to conflicts. Check out the branch's tree with <see cref="CheckoutTree"/> instead, then point HEAD at
    /// it with <see cref="SetHead"/>.
    /// </remarks>
    /// <param name="options">How to check out; <see langword="null"/> for the defaults (a safe checkout).</param>
    /// <returns><see langword="false"/> when <see cref="GitCheckoutOptions.Notify"/> canceled the checkout.</returns>
    /// <exception cref="GitUnbornBranchException">HEAD points to a branch without commits.</exception>
    /// <exception cref="GitCheckoutConflictException">Conflicts stopped the checkout.</exception>
    /// <exception cref="GitBareRepositoryException">
    /// The repository is bare and <see cref="GitCheckoutOptions.TargetDirectory"/> isn't set.
    /// </exception>
    public bool CheckoutHead(GitCheckoutOptions? options = null)
    {
        return this.CheckoutTree(null, options);
    }

    /// <summary>
    /// Updates the working directory to match the content of an index.
    /// </summary>
    /// <param name="index">The index to check out; <see langword="null"/> for the repository's index.</param>
    /// <param name="options">How to check out; <see langword="null"/> for the defaults (a safe checkout).</param>
    /// <returns><see langword="false"/> when <see cref="GitCheckoutOptions.Notify"/> canceled the checkout.</returns>
    /// <exception cref="GitException"><paramref name="index"/> belongs to another repository.</exception>
    /// <exception cref="GitCheckoutConflictException">Conflicts stopped the checkout.</exception>
    /// <exception cref="GitBareRepositoryException">
    /// The repository is bare and <see cref="GitCheckoutOptions.TargetDirectory"/> isn't set.
    /// </exception>
    public bool CheckoutIndex(GitIndex? index = null, GitCheckoutOptions? options = null)
    {
        bool owned = false;

        if (index?.Owner != null && index.Owner != this)
        {
            throw new GitException("index to checkout does not match repository");
        }
        else if (index != null && index.Owner == null)
        {
            // An index without a repository is owned by this one during the checkout
            index.Owner = this;
            owned = true;
        }

        index ??= this.Index;

        try
        {
            var iteratorOptions = new GitIteratorOptions();

            GitCheckout.SetupPathspecs(ref iteratorOptions, options);

            var indexIterator = GitIterator.ForIndex(this, index, in iteratorOptions);

            return GitCheckout.Run(indexIterator, index, options);
        }
        finally
        {
            if (owned)
            {
                index.Owner = null;
            }
        }
    }

    /// <summary>
    /// Updates the index and the working directory to match the tree that <paramref name="treeish"/> (a commit, tag
    /// or tree) peels to.
    /// </summary>
    /// <param name="treeish">What to check out; <see langword="null"/> for HEAD.</param>
    /// <param name="options">How to check out; <see langword="null"/> for the defaults (a safe checkout).</param>
    /// <returns><see langword="false"/> when <see cref="GitCheckoutOptions.Notify"/> canceled the checkout.</returns>
    /// <exception cref="GitException">
    /// <paramref name="treeish"/> belongs to another repository or doesn't peel to a tree.
    /// </exception>
    /// <exception cref="GitUnbornBranchException">
    /// <paramref name="treeish"/> is <see langword="null"/> and HEAD points to a branch without commits.
    /// </exception>
    /// <exception cref="GitCheckoutConflictException">Conflicts stopped the checkout.</exception>
    /// <exception cref="GitBareRepositoryException">
    /// The repository is bare and <see cref="GitCheckoutOptions.TargetDirectory"/> isn't set.
    /// </exception>
    public bool CheckoutTree(GitObject? treeish, GitCheckoutOptions? options = null)
    {
        GitTree? tree;

        if (treeish != null)
        {
            if (treeish.Repository != this)
            {
                throw new GitException("object to checkout does not match repository");
            }

            if (!treeish.TryPeel(GitObjectType.Tree, out var peeled))
            {
                throw new GitException("provided object cannot be peeled to a tree");
            }

            tree = (GitTree)peeled;
        }
        else
        {
            try
            {
                if (!GitCheckout.TryLookupHeadTree(this, out tree))
                {
                    var head = this.References.Lookup(Constants.GitHeadFile);

                    throw new GitUnbornBranchException($"reference '{head.SymbolicTarget}' not found");
                }
            }
            catch (GitException e) when (e is not GitUnbornBranchException)
            {
                throw new GitException("HEAD could not be peeled to a tree and no treeish given", e);
            }
        }

        var iteratorOptions = new GitIteratorOptions();

        GitCheckout.SetupPathspecs(ref iteratorOptions, options);

        var treeIterator = GitIterator.ForTree(tree, in iteratorOptions);

        return GitCheckout.Run(treeIterator, this.Index, options);
    }
}
