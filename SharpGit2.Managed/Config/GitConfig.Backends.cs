using System.Diagnostics;

using SharpGit2.Managed.Config.Backend;

namespace SharpGit2.Managed.Config;

public partial class GitConfig
{
    internal static IGitConfigBackend GetBackendFromFile(string path)
    {
        return new GitConfigFileBackend(path);
    }

    /// <summary>Creates a read-only backend from configuration text, in the format of a git configuration file.</summary>
    /// <param name="config">The configuration text.</param>
    /// <param name="backendType">The <see cref="GitConfigEntry.BackendType"/> of its entries.</param>
    /// <param name="originPath">The <see cref="GitConfigEntry.OriginPath"/> of its entries.</param>
    /// <returns>The backend, to add with <see cref="AddBackend"/>.</returns>
    public static IGitConfigBackend GetBackendFromString(string config, string? backendType, string? originPath)
    {
        return new GitConfigMemoryBackend(config, backendType, originPath);
    }

    /// <summary>Creates a read-only backend from name and value pairs.</summary>
    /// <param name="values">The variables, as full names (<c>section.name</c>) and values.</param>
    /// <param name="backendType">The <see cref="GitConfigEntry.BackendType"/> of its entries.</param>
    /// <param name="originPath">The <see cref="GitConfigEntry.OriginPath"/> of its entries.</param>
    /// <returns>The backend, to add with <see cref="AddBackend"/>.</returns>
    public static IGitConfigBackend GetBackendFromValues(
        IEnumerable<KeyValuePair<string, string>> values,
        string? backendType,
        string? originPath)
    {
        return new GitConfigMemoryBackend(values, backendType, originPath);
    }

    /// <summary>
    /// Adds a backend at a level. The configuration owns the backend once added, and disposes it.
    /// </summary>
    /// <param name="file">The backend.</param>
    /// <param name="level">The level of the backend.</param>
    /// <param name="repo">
    /// The repository, for conditional includes (<c>includeIf</c>) that depend on it; <see langword="null"/> for none.
    /// </param>
    /// <param name="force">Whether to replace the backend of <paramref name="level"/> if there is one.</param>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="level"/> already has a backend and <paramref name="force"/> is <see langword="false"/>. The caller
    /// still owns <paramref name="file"/>.
    /// </exception>
    public void AddBackend(IGitConfigBackend file, GitConfigLevel level, GitRepository? repo, bool force)
    {
        ArgumentNullException.ThrowIfNull(file);
        ValidateConfigLevel(level, true);

        file.Open(level, repo);
        file.Config = this;

        // If this throws, the caller still owns the backend
        this.AddInstance(new BackendInstance(file), level, (int)level, force);
    }

    /// <remarks>
    /// <see cref="GitConfigLevel.HighestLevel"/> finds the backend with the highest level; <paramref name="foundLevel"/>
    /// is the level it is actually stored at.
    /// </remarks>
    private BackendInstance? FindBackendByLevel(GitConfigLevel level, bool throwIfNotFound, out GitConfigLevel foundLevel)
    {
        BackendInstance? found = null;
        foundLevel = default;

        var readers = this._readers;
        if (level == GitConfigLevel.HighestLevel)
        {
            // readers are sorted from the highest level to the lowest
            if (readers.Count > 0)
            {
                ref var entry = ref this._backendArray[readers[0]];
                found = entry.Instance;
                foundLevel = entry.Level;
            }
        }
        else
        {
            ref var entry = ref this._backendArray[GetConfigLevelIndex(level)];

            if (entry.EntryInUse)
            {
                Debug.Assert(entry.Instance != null);
                found = entry.Instance;
                foundLevel = level;
            }
        }

        if (throwIfNotFound && found == null)
        {
            throw new GitConfigException($"No configuration exists for the given level '{level}'");
        }

        return found;
    }

    private void TryRemoveExistingBackend(GitConfigLevel level)
    {
#if DEBUG
        ValidateConfigLevel(level, true);
#endif

        var backends = this._backendArray;
        int entryIndex = GetConfigLevelIndex(level);

        ref var entry = ref backends[entryIndex];

        if (entry.EntryInUse)
        {
            Debug.Assert(entry.Instance != null);
            Debug.Assert(entry.Level == level);

            this._readers.Remove(entryIndex);
            this._writers.Remove(entryIndex);

            // in case the dispose implementation decides to access the parent config for whatever reason,
            // ensure the entry is removed before the backend can be disposed.
            var instance = entry.Instance;
            entry = default;

            instance.Release();
        }

        Debug.Assert(entry.Instance == null);
        Debug.Assert(entry.EntryInUse == false);
        Debug.Assert(!backends.Any(x => x.EntryInUse && x.Level == level));
    }

    private void AddInstance(BackendInstance instance, GitConfigLevel level, int writeOrder, bool force)
    {
        if (force)
        {
            this.TryRemoveExistingBackend(level);
        }

        int backendEntryIndex = GetConfigLevelIndex(level);
        ref var entry = ref this._backendArray[backendEntryIndex];

        if (entry.EntryInUse)
        {
            throw new InvalidOperationException($"Configuration at level '{level}' already exists!");
        }

        entry = new BackendEntry(instance, level, writeOrder); // automatically sets the `EntryInUse` field to true
        Debug.Assert(entry.EntryInUse == true);

        var readers = this._readers;
        var writers = this._writers;

        int idx = readers.BinarySearch(backendEntryIndex, this._readerCompare);
        Debug.Assert(idx < 0);

        readers.Insert(~idx, backendEntryIndex);

        idx = writers.BinarySearch(backendEntryIndex, this._writerCompare);

        if (idx >= 0)
        {
            for (int i = idx + 1; i < writers.Count; ++i)
            {
                if (this._backendArray[writers[i]].WriteOrder != entry.WriteOrder)
                {
                    break;
                }
            }

            writers.Insert(idx, backendEntryIndex);
        }
        else
        {
            writers.Insert(~idx, backendEntryIndex);
        }

        instance.AddRef();
    }

    private IGitConfigBackend? GetWriter()
    {
        return this.GetWriterInstance()?.Backend;
    }

    private BackendInstance? GetWriterInstance()
    {
        foreach (int index in this._writers)
        {
            ref var entry = ref this._backendArray[index];

            Debug.Assert(entry.EntryInUse);

            if (entry.Backend.IsReadOnly || entry.WriteOrder < 0)
            {
                continue;
            }

            return entry.Instance;
        }

        return null;
    }

    /// <summary>
    /// A backend shared between configs (e.g. a parent and the views returned by <see cref="OpenLevel"/>). It's
    /// disposed when the last config (or transaction) holding it releases it.
    /// </summary>
    private sealed class BackendInstance(IGitConfigBackend backend)
    {
        public readonly IGitConfigBackend Backend = backend;
        private int _refCount;

        public void AddRef()
        {
            Interlocked.Increment(ref this._refCount);
        }

        public void Release()
        {
            int count = Interlocked.Decrement(ref this._refCount);
            Debug.Assert(count >= 0);

            if (count == 0)
            {
                this.Backend.Dispose();
            }
        }
    }

    private struct BackendEntry(BackendInstance instance, GitConfigLevel level, int writeOrder)
    {
        public BackendInstance Instance = instance;
        public GitConfigLevel Level = level;
        public int WriteOrder = writeOrder;
        public bool EntryInUse = true;

        public readonly IGitConfigBackend Backend => this.Instance.Backend;
    }
}
