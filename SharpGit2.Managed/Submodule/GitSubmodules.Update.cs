using SharpGit2.Managed.Checkout;
using SharpGit2.Managed.Internal;
using SharpGit2.Managed.Remote;

namespace SharpGit2.Managed.Submodule;

// Cloning and updating submodules
internal static partial class GitSubmodules
{
    /// <summary>
    /// Clones into the repository made by <see cref="AddSetup"/>, with its "origin" remote.
    /// </summary>
    /// <remarks>
    /// A failed clone doesn't remove the contents of the submodule's working directory: they were there before (the
    /// gitlink made by <see cref="AddSetup"/>, the user's files, or a previous clone).
    /// </remarks>
    internal static Task<GitRepository> CloneAsync(
        GitSubmodule submodule,
        GitSubmoduleUpdateOptions? options,
        CancellationToken cancellationToken)
    {
        options ??= new GitSubmoduleUpdateOptions();

        var cloneOptions = new GitCloneOptions
        {
            CheckoutOptions = options.CheckoutOptions,
            FetchOptions = options.FetchOptions,
            RepositoryCreate = (_, _) => Open(submodule, bare: false),
            RemoteCreate = static (repository, name, _) => repository.Remotes.Lookup(name)
        };

        string path = submodule.Repository.GetWorkingDirectoryPath(submodule.path);

        return GitRepository.CloneRepositoryAsync(
            submodule.url ?? throw new GitSubmoduleException($"no URL configured for submodule '{submodule.name}'"),
            path,
            cloneOptions,
            useExisting: true,
            cancellationToken,
            cleanupOnFailure: false);
    }

    /// <summary>
    /// Makes the repository of a submodule being cloned by <see cref="UpdateAsync"/>, in <c>.git/modules/&lt;path&gt;</c>
    /// with a relative gitlink.
    /// </summary>
    private static GitRepository RepositoryCreate(GitRepository parent, string path)
    {
        // Workdir: path to sub-repo working directory
        var options = new GitRepositoryInitOptions
        {
            Flags = GitRepositoryInitFlags.MakePath | GitRepositoryInitFlags.NoReinit | GitRepositoryInitFlags.RelativeGitlink,
            WorkingDirectoryPath = parent.GetWorkingDirectoryPath(path)
        };

        // The repository lives at <repo-dir>/modules/<name>/. The submodule's working directory
        // holds a gitlink file that points back to it.
        string repoDir = GitPath.PosixJoin(parent.GetItemPath(GitRepositoryItemType.Modules), path);

        return GitRepository.InitRepository(repoDir, in options);
    }

    // Without an index id, the submodule can't be checked out
    private static GitObjectID IndexIdOrThrow(GitSubmodule submodule)
    {
        return submodule.IndexId ?? throw new GitSubmoduleException("could not get ID of submodule in index");
    }

    /// <summary>
    /// Updates the submodule to the commit recorded in the superproject's index: clones an uninitialized submodule
    /// (initializing it first when <paramref name="init"/> is set), or checks out that commit in an initialized one
    /// (fetching it if it's missing and fetching is allowed).
    /// </summary>
    internal static async Task UpdateAsync(
        GitSubmodule submodule,
        bool init,
        GitSubmoduleUpdateOptions? options,
        CancellationToken cancellationToken)
    {
        options ??= new GitSubmoduleUpdateOptions();

        var repository = submodule.Repository;

        // Check the submodule's status to see whether it's initialized
        var status = Status(repository, submodule.name, GitSubmoduleIgnoreType.Unspecified);

        // A submodule that is configured but hasn't been added is skipped
        if (status == GitSubmoduleStatus.InConfig)
        {
            return;
        }

        // If the working directory isn't initialized, decide whether to initialize it, clone it, or fail
        if ((status & GitSubmoduleStatus.WorkDirUninitialized) != 0)
        {
            // The working directory isn't initialized: check whether the submodule's URL is in .git/config
            string key = $"submodule.{submodule.name}.url";
            string? url = repository.Config.CreateSnapshot().GetString(key);

            if (url == null)
            {
                if (!init)
                {
                    throw new GitSubmoduleException("submodule is not initialized");
                }

                // The submodule isn't initialized yet: initialize it now
                Init(submodule, false);

                url = repository.Config.CreateSnapshot().GetString(key)
                    ?? throw new GitConfigNotFoundException($"config value '{key}' was not found");
            }

            // The submodule is initialized, so clone it. The repository is created here and the clone doesn't check out; the
            // commit is checked out below.
            var cloneOptions = new GitCloneOptions
            {
                FetchOptions = options.FetchOptions,
                RepositoryCreate = (_, _) => RepositoryCreate(repository, submodule.path),
                CheckoutOptions = new GitCheckoutOptions { Strategy = GitCheckoutStrategy.None }
            };

            // The full path is used: relative to the superproject, it would resolve against the process' current directory
            string path = repository.GetWorkingDirectoryPath(submodule.path);

            using var subRepository = await GitRepository.CloneRepositoryAsync(url, path, cloneOptions, true, cancellationToken)
                .ConfigureAwait(false);

            subRepository.SetHeadDetached(IndexIdOrThrow(submodule));

            if (!subRepository.CheckoutHead(options.CheckoutOptions))
            {
                throw new OperationCanceledException("the checkout was canceled by the notify callback");
            }
        }
        else
        {
            // The working directory is initialized: look up the commit in the superproject's index, update the working directory
            // of the submodule's repository, and set its HEAD to the commit.
            using var subRepository = Open(submodule, bare: false);

            var id = IndexIdOrThrow(submodule);

            // Find the target commit in the submodule's repository
            if (!subRepository.Objects.TryLookup(in id, out var targetCommit, GitObjectType.Commit))
            {
                // If it isn't found, fetch from the default remote and look again
                if (!options.AllowFetch)
                {
                    // Without fetching allowed, this lookup throws the error for the missing commit
                    _ = subRepository.Objects.Lookup(in id, GitObjectType.Commit);
                }

                using (var remote = subRepository.SubmoduleDefaultRemote()
                    ?? throw new GitRemoteNotFoundException(
                        "cannot get default remote for submodule - no local tracking branch for HEAD and origin does not exist"))
                {
                    await remote.FetchAsync(null, options.FetchOptions, null, cancellationToken).ConfigureAwait(false);
                }

                targetCommit = subRepository.Objects.Lookup(in id, GitObjectType.Commit);
            }

            if (!subRepository.CheckoutTree(targetCommit, options.CheckoutOptions))
            {
                throw new OperationCanceledException("the checkout was canceled by the notify callback");
            }

            subRepository.SetHeadDetached(in id);

            // Invalidate the working directory flags, as the working directory has been updated
            submodule.flags &= ~((uint)GitSubmoduleStatus.InWorkDir | GitSubmodule.WorkDirIdValid | GitSubmodule.WorkDirScanned);
        }
    }
}
