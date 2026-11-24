using System.Buffers;
using System.Collections;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

using JetBrains.Annotations;

using SharpGit2.Managed.Internal;
using SharpGit2.Managed.Transaction;

namespace SharpGit2.Managed.Config;

/// <summary>
/// A git configuration: a stack of backends (usually files), one per <see cref="GitConfigLevel"/>.
/// </summary>
/// <remarks>
/// Reads look through the backends from the highest level to the lowest, so the most specific value wins. Writes go
/// to the highest writable backend, or as set with <see cref="SetWriteOrder"/>. Variable names are
/// <c>section.name</c> or <c>section.subsection.name</c>; the section and name are case-insensitive.
/// </remarks>
[PublicAPI]
public sealed partial class GitConfig : IEnumerable<GitConfigEntry>, IDisposable
{
    internal const string FileNameProgramData = "config";
    internal const string FileNameSystem = "gitconfig";
    internal const string FileNameGlobal = ".gitconfig";
    internal const string FileNameXDG = "config";
    internal const string FileNameInRepo = "config";

    internal const UnixFileMode FileMode = UnixFileMode.UserRead
        | UnixFileMode.UserWrite
        | UnixFileMode.GroupRead
        | UnixFileMode.GroupWrite
        | UnixFileMode.OtherRead
        | UnixFileMode.OtherWrite;

    /// <summary>
    /// Where the global config file goes when none exists yet: <see cref="FileNameGlobal"/> in the first global
    /// search directory. Null when there are no global directories.
    /// </summary>
    internal static string? GlobalLocation
    {
        get
        {
            string? directory = SystemDirectory.GetDirectories(SystemDirectory.Type.Global).FirstOrDefault();

            return string.IsNullOrEmpty(directory) ? null : Path.Combine(directory, FileNameGlobal);
        }
    }

    /// <summary>Finds the global configuration file, "~/.gitconfig".</summary>
    /// <returns>The path of the file, or <see langword="null"/> if it doesn't exist.</returns>
    public static string? FindGlobal()
    {
        return SystemDirectory.FindGlobalFile(FileNameGlobal, false);
    }

    /// <summary>Finds the XDG configuration file, "$XDG_CONFIG_HOME/git/config" or "~/.config/git/config".</summary>
    /// <returns>The path of the file, or <see langword="null"/> if it doesn't exist.</returns>
    public static string? FindXDG()
    {
        return SystemDirectory.FindXDGFile(FileNameXDG, false);
    }

    /// <summary>Finds the system configuration file, such as "/etc/gitconfig".</summary>
    /// <returns>The path of the file, or <see langword="null"/> if it doesn't exist.</returns>
    public static string? FindSystem()
    {
        return SystemDirectory.FindSystemFile(FileNameSystem, false);
    }

    /// <summary>Finds the Windows ProgramData configuration file, "%PROGRAMDATA%\Git\config".</summary>
    /// <returns>The path of the file, or <see langword="null"/> if it doesn't exist.</returns>
    /// <exception cref="GitConfigException">The file is not owned by the current user or an administrator.</exception>
    public static string? FindProgramData()
    {
        string? path = SystemDirectory.FindProgramDataFile(FileNameProgramData, false);

        if (path != null
            && !GitPath.OwnerIs(path, GitPath.PathOwnerType.CurrentUser | GitPath.PathOwnerType.Administrator))
        {
            throw new GitConfigException("programdata path has invalid ownership!");
        }

        return path;
    }

    /// <summary>Opens a single configuration file, at the <see cref="GitConfigLevel.Local"/> level.</summary>
    /// <param name="configPath">The path of the file; it is created on the first write if it doesn't exist.</param>
    /// <returns>The configuration.</returns>
    public static GitConfig OpenOnDisk(string configPath)
    {
        var config = new GitConfig();

        config.AddFileOnDisk(configPath, GitConfigLevel.Local, null, false);

        return config;
    }

    private ref struct RenameNewSectionData(ReadOnlySpan<char> section, string newSection)
    {
        public ReadOnlySpan<char> Section = section;
        public string NewSection = newSection;
    }

    internal static void RenameSection(GitRepository repo, string oldSectionName, string? newSectionName)
    {
        ArgumentNullException.ThrowIfNull(repo);
        ArgumentException.ThrowIfNullOrWhiteSpace(oldSectionName);

        var regex = new Regex($"^{Regex.Escape(oldSectionName)}\\..+");

        var config = repo.Config;

        // Only the section part (before the first '.') is validated and lowercased; the subsection (e.g. a remote
        // name) keeps its case and may hold any character.
        string? replacement = null;
        if (newSectionName != null)
        {
            int dot = newSectionName.IndexOf('.');
            var section = dot < 0 ? newSectionName.AsSpan() : newSectionName.AsSpan(0, dot);

            if (section.IsEmpty || section.ContainsAnyExcept(_allowedCharacters) || section.StartsWith('-'))
            {
                throw new ArgumentException($"Invalid config section '{newSectionName}'");
            }

            replacement = string.Create(
                newSectionName.Length + 1,
                new RenameNewSectionData(section, newSectionName),
                (output, input) =>
                {
                    input.Section.ToLowerInvariant(output);

                    input.NewSection.AsSpan(input.Section.Length).CopyTo(output[input.Section.Length..]);

                    output[^1] = '.';
                });
            //replacement = string.Concat(section.ToString().ToLowerInvariant(), newSectionName.AsSpan(section.Length), ".");
        }

        foreach (var entry in config)
        {
            if (!regex.IsMatch(entry.Name))
            {
                continue;
            }

            if (replacement != null)
            {
                config.SetMultiVar(
                    string.Concat(replacement, entry.Name.AsSpan(oldSectionName.Length + 1)),
                    "^$",
                    entry.Value!);
            }

            config.DeleteMultiVar(entry.Name, $"^{Regex.Escape(entry.Value ?? "")}$");
        }
    }

    // ReSharper disable once StringLiteralTypo
    private static readonly SearchValues<char> _allowedCharacters = SearchValues.Create("0123456789abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ-");

    internal static string NormalizeName(ReadOnlySpan<char> name)
    {
        Debug.Assert(!name.IsWhiteSpace());

        int fdot = name.IndexOf('.');
        int ldot = name.LastIndexOf('.');

        Debug.Assert(fdot <= ldot);

        if (fdot <= 0 || ldot == name.Length - 1 || (fdot != ldot && name[(fdot + 1)..ldot].Contains('\n')))
        {
            goto InvalidName;
        }

        char[] buffer = ArrayPool<char>.Shared.Rent(name.Length);

        try
        {
            for (int i = 0; i < name.Length; ++i)
            {
                if (i < fdot || i > ldot)
                {
                    char c = name[i];

                    if (char.IsAsciiLetterOrDigit(c))
                    {
                        c = char.ToLowerInvariant(c);
                    }
                    else if (c != '-' || i == 0 || i == ldot + 1)
                    {
                        goto InvalidName;
                    }

                    buffer[i] = c;
                }
                else
                {
                    buffer[i] = name[i];
                }
            }

            return new string(buffer, 0, name.Length);
        }
        finally
        {
            ArrayPool<char>.Shared.Return(buffer);
        }

    InvalidName:
        throw new ArgumentException($"Invalid config item name '{name}'!");
    }

    internal static GitConfig OpenDefault()
    {
        var config = new GitConfig();

        if ((FindGlobal() ?? GlobalLocation) is { } global)
        {
            config.AddFileOnDisk(global, GitConfigLevel.Global, null, false);
        }

        if (FindXDG() is { } xdgFile)
        {
            config.AddFileOnDisk(xdgFile, GitConfigLevel.XDG, null, false);
        }

        if (FindSystem() is { } systemFile)
        {
            config.AddFileOnDisk(systemFile, GitConfigLevel.System, null, false);
        }

        if (FindProgramData() is { } programDataFile)
        {
            config.AddFileOnDisk(programDataFile, GitConfigLevel.ProgramData, null, false);
        }

        return config;
    }

    /// <summary>
    /// Parses a boolean config value: <c>true</c>/<c>yes</c>/<c>on</c> or
    /// <c>false</c>/<c>no</c>/<c>off</c> in any case, otherwise an integer (with an optional k/m/g suffix) where
    /// non-zero is true. A missing value (a variable without '=') is true and an empty value is false.
    /// </summary>
    public static bool TryParseBoolean(string? value, out bool result)
    {
        if (TryParseBooleanKeyword(value, out result))
        {
            return true;
        }

        if (TryParseInt32(value, out int numericValue))
        {
            result = numericValue != 0;
            return true;
        }

        result = default;
        return false;
    }

    /// <summary>
    /// Parses the boolean keywords, a missing value and an empty value.
    /// </summary>
    internal static bool TryParseBooleanKeyword(string? value, out bool result)
    {
        // A missing value means true
        if (value == null)
        {
            result = true;
            return true;
        }

        if (value.Length == 0)
        {
            result = false;
            return true;
        }

        if (value.Length > 5)
        {
            result = default;
            return false;
        }

        Span<char> lowerValue = stackalloc char[5];
        value.ToLowerInvariant(lowerValue);

        switch (lowerValue[..value.Length])
        {
            case "true" or "yes" or "on":
                result = true;
                return true;
            case "false" or "no" or "off":
                result = false;
                return true;
            default:
                result = default;
                return false;
        }
    }

    /// <summary>
    /// Parses a configuration value as a 32-bit integer, the way git does: an optional <c>k</c>, <c>m</c> or <c>g</c>
    /// suffix multiplies it by 1024, 1024² or 1024³.
    /// </summary>
    /// <param name="value">The value to parse.</param>
    /// <param name="result">The parsed integer.</param>
    /// <returns><see langword="false"/> if the value is not an integer or doesn't fit.</returns>
    public static bool TryParseInt32(string? value, out int result)
    {
        if (TryParseInt64(value, out long result64))
        {
            var tres = unchecked((int)result64);

            if (tres == result64)
            {
                result = tres;
                return true;
            }
        }

        result = default;
        return false;
    }

    /// <summary>
    /// Parses a configuration value as a 64-bit integer, the way git does: an optional <c>k</c>, <c>m</c> or <c>g</c>
    /// suffix multiplies it by 1024, 1024² or 1024³.
    /// </summary>
    /// <param name="value">The value to parse.</param>
    /// <param name="result">The parsed integer.</param>
    /// <returns><see langword="false"/> if the value is not an integer or doesn't fit.</returns>
    public static bool TryParseInt64(string? value, out long result)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            goto FailParse;
        }

        if (Utilities.TryParseInt64(value, out result, out int consumed))
        {
            if ((uint)consumed < (uint)value.Length)
            {
                int shift = value[consumed] switch
                {
                    'g' or 'G' => 30,
                    'm' or 'M' => 20,
                    'k' or 'K' => 10,
                    _ => -1,
                };

                // The suffix must be the last character
                if (shift < 0 || consumed + 1 != value.Length)
                {
                    goto FailParse;
                }

                if (result > (long.MaxValue >> shift) || result < (long.MinValue >> shift))
                {
                    goto FailParse;
                }

                result <<= shift;
            }

            return true;
        }

    FailParse:
        result = default;
        return false;
    }

    /// <summary>
    /// Parses a configuration value as a path, expanding a leading <c>~/</c> to the home directory.
    /// </summary>
    /// <param name="value">The value to parse.</param>
    /// <param name="result">The path.</param>
    /// <returns>
    /// <see langword="false"/> if the value is empty, or names another user's home directory (<c>~user/</c>), which isn't supported.
    /// </returns>
    public static bool TryParsePath(string? value, [NotNullWhen(true)] out string? result)
    {
        ReadOnlySpan<char> valueSpan = value;
        if (valueSpan.StartsWith('~'))
        {
            if (valueSpan.Length > 1 && valueSpan[1] != '/')
            {
                // Retrieving a homedir by name is not supported
                result = null;
                return false;
            }

            return (result = SystemDirectory.ExpandHomeDirectoryFile(
                valueSpan.SequenceEqual("~") ? default : valueSpan[2..])) != null;
        }

        result = value;
        return !string.IsNullOrWhiteSpace(value);
    }

    /// <summary>The repository this configuration belongs to, or <see langword="null"/> for a standalone configuration.</summary>
    public GitRepository? ParentRepository { get; internal set; }
    private readonly BackendEntry[] _backendArray = new BackendEntry[8];

    // These are indexes into the `_backingArray` of entries
    private readonly List<int> _readers = new(8);
    private readonly List<int> _writers = new(8);

    private readonly Comparison<int> _readerCompare;
    private readonly Comparison<int> _writerCompare;
    private bool _disposed = false;

    /// <summary>Creates an empty configuration, without any backend; add some with <see cref="AddFileOnDisk"/> or <see cref="AddBackend"/>.</summary>
    public GitConfig()
    {
        this._readerCompare = (left, right) =>
        {
            ref var leftEntry = ref this._backendArray[left];
            ref var rightEntry = ref this._backendArray[right];

            Debug.Assert(leftEntry.EntryInUse && rightEntry.EntryInUse);

            return rightEntry.Level.CompareTo(leftEntry.Level);
        };
        this._writerCompare = (left, right) =>
        {
            ref var leftEntry = ref this._backendArray[left];
            ref var rightEntry = ref this._backendArray[right];

            Debug.Assert(leftEntry.EntryInUse && rightEntry.EntryInUse);

            return rightEntry.WriteOrder.CompareTo(leftEntry.WriteOrder);
        };
    }

    /// <summary>
    /// Releases the backends of the configuration. A backend shared with another configuration (see <see cref="OpenLevel"/>)
    /// is disposed once no configuration uses it.
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref this._disposed, true))
        {
            return;
        }

        foreach (ref var entry in this._backendArray.AsSpan())
        {
            if (entry.EntryInUse)
            {
                Debug.Assert(entry.Instance != null);

                var instance = entry.Instance;
                entry = default;

                // Only disposes the backend once no other config (e.g. one from OpenLevel) uses it
                instance.Release();
            }
        }

        this._readers.Clear();
        this._writers.Clear();
    }

    /// <summary>Adds a configuration file as the backend of a level.</summary>
    /// <param name="path">The path of the file; it is created on the first write if it doesn't exist.</param>
    /// <param name="level">The level of the file.</param>
    /// <param name="repo">
    /// The repository, for conditional includes (<c>includeIf</c>) that depend on it; <see langword="null"/> for none.
    /// </param>
    /// <param name="force">Whether to replace the backend of <paramref name="level"/> if there is one.</param>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="level"/> already has a backend and <paramref name="force"/> is <see langword="false"/>.
    /// </exception>
    public void AddFileOnDisk(string path, GitConfigLevel level, GitRepository? repo, bool force)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);
        ArgumentException.ThrowIfNullOrEmpty(path);

        var file = GetBackendFromFile(path);

        try
        {
            this.AddBackend(file, level, repo, force);
        }
        catch
        {
            // The config doesn't own the backend yet
            file.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Gets a variable as a boolean. <c>true</c>, <c>yes</c>, <c>on</c>, a non-zero integer and a variable without a
    /// value are true; <c>false</c>, <c>no</c>, <c>off</c>, <c>0</c> and an empty value are false.
    /// </summary>
    /// <param name="name">The name of the variable.</param>
    /// <returns>The value, or <see langword="null"/> if the variable is not set.</returns>
    /// <exception cref="GitConfigException">The value is not a boolean.</exception>
    public bool? GetBoolean(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var entry = this.GetEntry(name, true, false);

        if (entry == null)
        {
            return null;
        }

        if (TryParseBoolean(entry.Value, out bool value))
        {
            return value;
        }

        throw new GitConfigException($"Failed to parse '{name}' as a boolean value!");
    }

    /// <summary>Sets a variable to <c>true</c> or <c>false</c>.</summary>
    /// <param name="name">The name of the variable.</param>
    /// <param name="value">The value.</param>
    /// <exception cref="InvalidOperationException">The configuration is read-only.</exception>
    public void Set(string name, bool value)
    {
        this.Set(name, value ? "true" : "false");
    }

    /// <summary>Gets a variable as a 32-bit integer (see <see cref="TryParseInt32"/>).</summary>
    /// <param name="name">The name of the variable.</param>
    /// <returns>The value, or <see langword="null"/> if the variable is not set.</returns>
    /// <exception cref="GitConfigException">The value is not an integer or doesn't fit.</exception>
    public int? GetInt32(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var entry = this.GetEntry(name, true, false);

        if (entry == null)
        {
            return null;
        }

        // A variable without a value is not an integer
        if (TryParseInt32(entry.Value, out int result))
        {
            return result;
        }

        throw new GitConfigException($"Failed to parse '{name}' as an Int32 value!");
    }

    /// <summary>Sets a variable to an integer.</summary>
    /// <param name="name">The name of the variable.</param>
    /// <param name="value">The value.</param>
    /// <exception cref="InvalidOperationException">The configuration is read-only.</exception>
    public void Set(string name, int value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        this.Set(name, (long)value);
    }

    /// <summary>Gets a variable as a 64-bit integer (see <see cref="TryParseInt64"/>).</summary>
    /// <param name="name">The name of the variable.</param>
    /// <returns>The value, or <see langword="null"/> if the variable is not set.</returns>
    /// <exception cref="GitConfigException">The value is not an integer or doesn't fit.</exception>
    public long? GetInt64(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var entry = this.GetEntry(name, true, false);

        if (entry == null)
        {
            return null;
        }

        // A variable without a value is not an integer
        if (TryParseInt64(entry.Value, out long result))
        {
            return result;
        }

        throw new GitConfigException($"Failed to parse '{name}' as an Int64 value!");
    }

    internal void Set(string name, long value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        this.Set(name, value.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>Gets a variable as a string.</summary>
    /// <param name="name">The name of the variable.</param>
    /// <returns>
    /// The value (an empty string for a variable without a value), or <see langword="null"/> if the variable is not set.
    /// </returns>
    public string? GetString(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var entry = this.GetEntry(name, true, false);

        // A variable without a value reads as an empty string
        return entry == null ? null : entry.Value ?? "";
    }

    /// <summary>Sets a variable, replacing its value if it has a single one.</summary>
    /// <param name="name">The name of the variable.</param>
    /// <param name="value">The value.</param>
    /// <exception cref="InvalidOperationException">The configuration is read-only.</exception>
    public void Set(string name, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(value);

        var backend = this.GetWriter() ?? throw new InvalidOperationException($"Cannot set '{name}'; The configuration is read-only!");

        backend.Set(name, value);

        if (this.ParentRepository is { } repo)
        {
            repo.ConfigMapLookupCacheClear();
        }
    }

    /// <summary>Gets a variable as a path (see <see cref="TryParsePath"/>).</summary>
    /// <param name="name">The name of the variable.</param>
    /// <returns>The path, or <see langword="null"/> if the variable is not set or is not a usable path.</returns>
    public string? GetPath(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        string? value = this.GetEntry(name, true, false)?.Value;

        if (value != null && TryParsePath(value, out string? path))
        {
            return path;
        }

        return null;
    }

    /// <summary>Gets the entry of a variable, from the highest level that sets it.</summary>
    /// <param name="name">The name of the variable.</param>
    /// <returns>The entry.</returns>
    /// <exception cref="KeyNotFoundException">The variable is not set.</exception>
    public GitConfigEntry GetEntry(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        return this.GetEntry(name, true, true)!;
    }

    /// <summary>Gets the entry of a variable, from the highest level that sets it.</summary>
    /// <param name="name">The name of the variable.</param>
    /// <param name="entry">The entry.</param>
    /// <returns><see langword="false"/> if the variable is not set.</returns>
    public bool TryGetEntry(string name, [NotNullWhen(true)] out GitConfigEntry? entry)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            entry = null;
            return false;
        }

        return (entry = this.GetEntry(name, true, false)) != null;
    }

    private GitConfigEntry? GetEntry(string name, bool normalizeName, bool throwIfMissing)
    {
        Debug.Assert(!string.IsNullOrWhiteSpace(name));

        if (normalizeName)
        {
            name = NormalizeName(name);
        }

        foreach (int readerIdx in this._readers)
        {
            ref var entry = ref this._backendArray[readerIdx];
            Debug.Assert(entry.EntryInUse);

            var backend = entry.Backend;

            var backendEntry = backend.Get(name);

            if (backendEntry != null)
            {
                return backendEntry;
            }
        }

        if (throwIfMissing)
        {
            throw new KeyNotFoundException();
        }

        return null;
    }

    internal GitConfigEntry? LookupEntry(string key, bool no_errors)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);

        try
        {
            return this.GetEntry(key, false, false);
        }
        catch
        {
            if (no_errors)
            {
                return null;
            }

            throw;
        }
    }

    internal void UpdateEntry(string key, string? value, bool overwrite_existing, bool only_if_existing)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        var entry = this.LookupEntry(key, false);

        if (entry == null && only_if_existing)
        {
            return;
        }

        if (entry != null && !overwrite_existing)
        {
            return;
        }

        if (value == entry?.Value)
        {
            return;
        }

        if (value == null)
        {
            this.DeleteEntry(key);
        }
        else
        {
            this.Set(key, value);
        }
    }

    [return: NotNullIfNotNull(nameof(fallbackValue))]
    internal string? GetStringForce(string key, string? fallbackValue)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        return this.GetEntry(key, false, false)?.Value ?? fallbackValue;
    }

    internal bool GetBoolForce(string key, bool fallbackValue)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);

        var entry = this.GetEntry(key, false, false);

        // A variable without a value is true
        if (entry != null && TryParseBoolean(entry.Value, out bool result))
        {
            return result;
        }

        return fallbackValue;
    }

    internal int GetInt32Force(string key, int fallbackValue)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);

        string? value = this.GetEntry(key, false, false)?.Value;

        if (TryParseInt32(value, out int result))
        {
            return result;
        }

        return fallbackValue;
    }

    internal int ConfigMapLookup(GitConfigMapItem item)
    {
        switch (item)
        {
            case GitConfigMapItem.AutoCRLF:
            {
                // The raw value is used: a variable without a value is "true" here, not an empty string
                if (!this.TryGetEntry("core.autocrlf", out var entry))
                {
                    return GitConfigMapValues.AutoCrlfDefault;
                }

                string? value = entry.Value;

                if (TryParseBoolean(value, out bool x))
                {
                    return x ? GitConfigMapValues.AutoCrlfTrue : GitConfigMapValues.AutoCrlfFalse;
                }
                else if (string.Equals(value, "input", StringComparison.OrdinalIgnoreCase))
                {
                    return GitConfigMapValues.AutoCrlfInput;
                }
                else
                {
                    throw new GitConfigException($"Failed to map `core.autocrlf` value! Found Value: '{value}'");
                }
            }

            case GitConfigMapItem.EOL:
            {
                if (!this.TryGetEntry("core.eol", out var entry))
                {
                    return GitConfigMapValues.Eol_Unset;
                }

                string? value = entry.Value;

                // "false" (or an empty value) also means unset
                if (TryParseBoolean(value, out bool x) && !x)
                {
                    return GitConfigMapValues.Eol_Unset;
                }

                return value?.ToLowerInvariant() switch
                {
                    "crlf" => GitConfigMapValues.Eol_CRLF,
                    "lf" => GitConfigMapValues.Eol_LF,
                    "native" => OperatingSystem.IsWindows() ? GitConfigMapValues.Eol_CRLF : GitConfigMapValues.Eol_LF,
                    _ => throw new GitConfigException($"Failed to map `core.eol` value! Found value: '{value}'")
                };
            }

            case GitConfigMapItem.Symlinks:
            {
                return this.GetBoolean("core.symlinks") ?? true ? 1 : 0;
            }

            case GitConfigMapItem.FileMode:
            {
                // Whether the executable bit is trusted, not a permission mask (true by default)
                return this.GetBoolean("core.filemode") ?? true ? 1 : 0;
            }

            case GitConfigMapItem.IgnoreCase:
            {
                return this.GetBoolean("core.ignorecase") ?? false ? 1 : 0;
            }

            case GitConfigMapItem.IgnoreStat:
            {
                return this.GetBoolean("core.ignorestat") ?? false ? 1 : 0;
            }

            case GitConfigMapItem.TrustCTime:
            {
                return this.GetBoolean("core.trustctime") ?? true ? 1 : 0;
            }

            case GitConfigMapItem.Abbrev:
            {
                if (!this.TryGetEntry("core.abbrev", out var entry))
                {
                    return Constants.GitAbbrevDefault;
                }

                string? value = entry.Value;

                if (TryParseInt32(value, out int result))
                {
                    return result;
                }

                if (TryParseBoolean(value, out bool x) && !x)
                {
                    return GitObjectID.MaxHexSize;
                }

                if (string.Equals(value, "auto", StringComparison.OrdinalIgnoreCase))
                {
                    return Constants.GitAbbrevDefault;
                }

                throw new GitConfigException($"Failed to map `core.abbrev` value! Found value: '{value}'");
            }

            case GitConfigMapItem.Precompose:
            {
                return this.GetBoolean("core.precomposeunicode") ?? false ? 1 : 0;
            }

            case GitConfigMapItem.SafeCRLF:
            {
                if (!this.TryGetEntry("core.safecrlf", out var entry))
                {
                    return 0;
                }

                string? value = entry.Value;

                if (TryParseBoolean(value, out bool x))
                {
                    return x ? 1 : 0;
                }

                if (string.Equals(value, "warn", StringComparison.OrdinalIgnoreCase))
                {
                    return 2;
                }

                throw new GitConfigException($"Failed to map `core.safecrlf` value! Found value: '{value}'");
            }

            case GitConfigMapItem.LogalLRefUpdates:
            {
                if (!this.TryGetEntry("core.logallrefupdates", out var entry))
                {
                    return GitConfigMapValues.LogalLRefUpdatesUnset; // unset
                }

                string? value = entry.Value;

                if (TryParseBoolean(value, out bool x))
                {
                    return x ? GitConfigMapValues.LogalLRefUpdatesTrue : GitConfigMapValues.LogalLRefUpdatesFalse;
                }

                if (string.Equals(value, "always", StringComparison.OrdinalIgnoreCase))
                {
                    return GitConfigMapValues.LogalLRefUpdatesAlways;
                }

                throw new GitConfigException($"Failed to map `core.logallrefupdates` value! Found value: '{value}'");
            }

            case GitConfigMapItem.ProtectHFS:
            {
                return this.GetBoolean("core.protecthfs") ?? false ? 1 : 0;
            }

            case GitConfigMapItem.ProtectNTFS:
            {
                return this.GetBoolean("core.protectntfs") ?? true ? 1 : 0;
            }

            case GitConfigMapItem.FSyncObjectFiles:
            {
                return this.GetBoolean("core.fsyncobjectfiles") ?? false ? 1 : 0;
            }

            case GitConfigMapItem.LongPaths:
            {
                return this.GetBoolean("core.longpaths") ?? false ? 1 : 0;
            }

            default:
                throw new ArgumentOutOfRangeException(nameof(item), item, "Invalid value for item!");
        }
    }

    /// <summary>Enumerates the entries of a multivar, a variable that can have several values.</summary>
    /// <param name="name">The name of the variable.</param>
    /// <param name="regex">A regular expression the values must match, or <see langword="null"/> for all of them.</param>
    /// <returns>The entries, from the lowest level to the highest.</returns>
    public IEnumerable<GitConfigEntry> EnumerateMultiVar(string name, [StringSyntax("regex")] string? regex)
    {
        return this.EnumerateMultiVar(name, regex == null ? null : Utilities.GetCachedRegex(regex));
    }

    /// <summary>Enumerates the entries of a multivar, a variable that can have several values.</summary>
    /// <param name="name">The name of the variable.</param>
    /// <param name="regex">A regular expression the values must match, or <see langword="null"/> for all of them.</param>
    /// <returns>The entries, from the lowest level to the highest.</returns>
    public IEnumerable<GitConfigEntry> EnumerateMultiVar(string name, Regex? regex = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        return Enumerate(this, NormalizeName(name), regex);

        static IEnumerable<GitConfigEntry> Enumerate(GitConfig config, string name, Regex? regex)
        {
            foreach (var entry in config)
            {
                if (entry.Name != name)
                {
                    continue;
                }

                if (regex == null || regex.IsMatch(entry.Value ?? ""))
                {
                    yield return entry;
                }
            }
        }
    }

    /// <summary>
    /// Replaces the values of a multivar that match <paramref name="regex"/> with <paramref name="value"/>, or adds it
    /// when none match.
    /// </summary>
    /// <param name="name">The name of the variable.</param>
    /// <param name="regex">A regular expression selecting the values to replace.</param>
    /// <param name="value">The new value.</param>
    /// <exception cref="GitConfigException">The configuration is read-only.</exception>
    public void SetMultiVar(string name, [StringSyntax("regex")] string regex, string value)
    {
        this.SetMultiVar(name, Utilities.GetCachedRegex(regex), value);
    }

    /// <summary>
    /// Replaces the values of a multivar that match <paramref name="regex"/> with <paramref name="value"/>, or adds it
    /// when none match.
    /// </summary>
    /// <param name="name">The name of the variable.</param>
    /// <param name="regex">A regular expression selecting the values to replace.</param>
    /// <param name="value">The new value.</param>
    /// <exception cref="GitConfigException">The configuration is read-only.</exception>
    public void SetMultiVar(string name, Regex regex, string value)
    {
        var backend = this.GetWriter() ?? throw new GitConfigException($"Cannot set '{name}': The configuration is read-only!");
        
        backend.SetMultiVar(name, regex, value);
    }

    /// <summary>
    /// Chooses the levels that writes go to. By default, writes go to the highest writable level.
    /// </summary>
    /// <remarks>
    /// Writes go to the first writable backend among <paramref name="levels"/>, trying the levels from the last one listed
    /// to the first; the levels not listed are never written. An empty list makes the configuration read-only.
    /// </remarks>
    /// <param name="levels">The levels that may be written.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// A level is not valid, or is <see cref="GitConfigLevel.HighestLevel"/>.
    /// </exception>
    public void SetWriteOrder(ReadOnlySpan<GitConfigLevel> levels)
    {
        if (levels.IsEmpty)
        {
            var readerSpan = CollectionsMarshal.AsSpan(this._readers);
            for (int i = 0; i < readerSpan.Length; ++i)
            {
                ref var entry = ref this._backendArray[readerSpan[i]];
                Debug.Assert(entry.EntryInUse);
                entry.WriteOrder = -1;
            }
        }
        else
        {
            foreach (var level in levels)
            {
                ValidateConfigLevel(level, true);
            }

            Span<GitConfigLevel> orderLevels = levels.ToArray();

            var orderValues = new int[orderLevels.Length];
            orderValues.InitToIndexes(); // extension method

            orderLevels.Sort(orderValues);

            var readerSpan = CollectionsMarshal.AsSpan(this._readers);
            for (int i = 0; i < readerSpan.Length; ++i)
            {
                ref var entry = ref this._backendArray[readerSpan[i]];
                Debug.Assert(entry.EntryInUse);

                int levelIndex =
                    orderLevels.BinarySearch(
                        new ConfigLevelComparable(
                            entry
                                .Level)); // performant workaround for enums not implementing IComparable<T>

                entry.WriteOrder = levelIndex >= 0 ? orderValues[levelIndex] : -1;
            }

            this._writers.Sort(this._writerCompare);
        }
    }

    /// <summary>
    /// Creates a read-only snapshot of the configuration, unaffected by later changes.
    /// </summary>
    /// <returns>The snapshot, to be disposed by the caller.</returns>
    public GitConfig CreateSnapshot()
    {
        var config = new GitConfig();

        foreach (int readerIdx in this._readers)
        {
            ref var entry = ref this._backendArray[readerIdx];
            Debug.Assert(entry.EntryInUse);

            var snap = entry.Backend.Snapshot();

            config.AddBackend(snap, entry.Level, null, false);
        }

        config.SetWriteOrder(default);

        return config;
    }

    /// <summary>
    /// Opens the global configuration on its own: the XDG file if the configuration has one, else the "~/.gitconfig" file.
    /// </summary>
    /// <returns>A configuration sharing the backend with this one, to be disposed by the caller.</returns>
    /// <exception cref="GitConfigException">There is no XDG nor global backend.</exception>
    public GitConfig OpenGlobal()
    {
        if (this.TryOpenLevel(GitConfigLevel.XDG, out var config))
        {
            return config;
        }

        return this.OpenLevel(GitConfigLevel.Global);
    }

    /// <summary>
    /// Opens the global configuration on its own: the XDG file if the configuration has one, else the "~/.gitconfig" file.
    /// </summary>
    /// <param name="config">A configuration sharing the backend with this one, to be disposed by the caller.</param>
    /// <returns><see langword="false"/> if there is no XDG nor global backend.</returns>
    public bool TryOpenGlobal([NotNullWhen(true)] out GitConfig? config)
    {
        if (this.TryOpenLevel(GitConfigLevel.XDG, out config))
        {
            return true;
        }

        return this.TryOpenLevel(GitConfigLevel.Global, out config);
    }

    /// <summary>
    /// Opens a config containing only the backend at <paramref name="level"/>. The backend is shared with this config,
    /// and stays alive until both configs are disposed.
    /// </summary>
    /// <remarks>
    /// A config opened with <see cref="GitConfigLevel.HighestLevel"/> is read-only.
    /// </remarks>
    public GitConfig OpenLevel(GitConfigLevel level)
    {
        ValidateConfigLevel(level, false);

        var instance = this.FindBackendByLevel(level, true, out var foundLevel)!;

        return OpenInstance(instance, level, foundLevel);
    }

    /// <inheritdoc cref="OpenLevel"/>
    public bool TryOpenLevel(GitConfigLevel level, [NotNullWhen(true)] out GitConfig? result)
    {
        ValidateConfigLevel(level, false);

        var instance = this.FindBackendByLevel(level, false, out var foundLevel);

        if (instance == null)
        {
            result = null;
            return false;
        }

        result = OpenInstance(instance, level, foundLevel);
        return true;
    }

    private static GitConfig OpenInstance(BackendInstance instance, GitConfigLevel requestedLevel, GitConfigLevel foundLevel)
    {
        var config = new GitConfig();

        // The HighestLevel entry gets a write order of -1, and writers with a negative write order are skipped,
        // which makes the view read-only.
        int writeOrder = requestedLevel == GitConfigLevel.HighestLevel ? -1 : (int)foundLevel;

        config.AddInstance(instance, foundLevel, writeOrder, true);

        return config;
    }

    /// <summary>Deletes a variable from the backend that writes go to.</summary>
    /// <param name="name">The name of the variable.</param>
    /// <param name="throwIfReadOnly">
    /// Whether to throw when the configuration is read-only, rather than return <see langword="false"/>.
    /// </param>
    /// <returns><see langword="true"/> if the variable was deleted.</returns>
    /// <exception cref="InvalidOperationException">
    /// The configuration is read-only and <paramref name="throwIfReadOnly"/> is <see langword="true"/>.
    /// </exception>
    public bool DeleteEntry(string name, bool throwIfReadOnly = true)
    {
        var backend = this.GetWriter();

        if (backend == null)
        {
            if (throwIfReadOnly)
            {
                throw new InvalidOperationException("Git Config is readonly!");
            }

            return false;
        }

        return backend.Delete(name);
    }

    /// <summary>Deletes the values of a multivar that match <paramref name="regex"/>, from the backend that writes go to.</summary>
    /// <param name="name">The name of the variable.</param>
    /// <param name="regex">A regular expression selecting the values to delete.</param>
    /// <param name="throwIfReadOnly">
    /// Whether to throw when the configuration is read-only, rather than return <see langword="false"/>.
    /// </param>
    /// <returns><see langword="true"/> if any value was deleted.</returns>
    /// <exception cref="InvalidOperationException">
    /// The configuration is read-only and <paramref name="throwIfReadOnly"/> is <see langword="true"/>.
    /// </exception>
    public bool DeleteMultiVar(string name, string regex, bool throwIfReadOnly = true)
    {
        var backend = this.GetWriter();

        if (backend == null)
        {
            if (throwIfReadOnly)
            {
                throw new InvalidOperationException("Git Config is readonly!");
            }

            return false;
        }

        return backend.DeleteMultiVar(name, Utilities.GetCachedRegex(regex));
    }

    /// <summary>Deletes the values of a multivar that match <paramref name="regex"/>, from the backend that writes go to.</summary>
    /// <param name="name">The name of the variable.</param>
    /// <param name="regex">A regular expression selecting the values to delete.</param>
    /// <param name="throwIfReadOnly">
    /// Whether to throw when the configuration is read-only, rather than return <see langword="false"/>.
    /// </param>
    /// <returns><see langword="true"/> if any value was deleted.</returns>
    /// <exception cref="InvalidOperationException">
    /// The configuration is read-only and <paramref name="throwIfReadOnly"/> is <see langword="true"/>.
    /// </exception>
    public bool DeleteMultiVar(string name, Regex regex, bool throwIfReadOnly = true)
    {
        var backend = this.GetWriter();

        if (backend == null)
        {
            if (throwIfReadOnly)
            {
                throw new InvalidOperationException("Git Config is readonly!");
            }

            return false;
        }

        return backend.DeleteMultiVar(name, regex);
    }

    /// <summary>
    /// Locks the backend that writes go to: changes made until the transaction is committed are written at once, and
    /// discarded if it is disposed without committing.
    /// </summary>
    /// <returns>The transaction.</returns>
    /// <exception cref="GitConfigException">The configuration is read-only.</exception>
    public GitTransaction Lock()
    {
        var instance = this.GetWriterInstance() ?? throw new GitConfigException("Cannot lock: the configuration is read-only!");

        instance.Backend.Lock();

        // The transaction holds a reference, so the backend outlives this config until it's unlocked
        instance.AddRef();

        return new GitTransaction(this, instance);
    }

    internal void Unlock(object data, bool commit)
    {
        ArgumentNullException.ThrowIfNull(data);

        var instance = (BackendInstance)data;

        try
        {
            instance.Backend.Unlock(commit);
        }
        finally
        {
            instance.Release();
        }
    }

    /// <summary>Enumerates the entries whose name matches a regular expression.</summary>
    /// <param name="regex">The regular expression, matched against the normalized names (lowercase section and name).</param>
    /// <returns>The matching entries, from the lowest level to the highest.</returns>
    public IEnumerable<GitConfigEntry> EnumerateRegex(Regex regex)
    {
        return this.Where(x => regex.IsMatch(x.Name));
    }

    /// <summary>Enumerates the entries whose name matches a regular expression.</summary>
    /// <param name="regularExpression">The regular expression, matched against the normalized names (lowercase section and name).</param>
    /// <returns>The matching entries, from the lowest level to the highest.</returns>
    public IEnumerable<GitConfigEntry> EnumerateRegex(string regularExpression)
    {
        return this.EnumerateRegex(Utilities.GetCachedRegex(regularExpression));
    }

    /// <summary>Enumerates all the entries, from the lowest level to the highest.</summary>
    /// <returns>An enumerator over the entries.</returns>
    public IEnumerator<GitConfigEntry> GetEnumerator()
    {
        return new AllEnumerator(this);
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return this.GetEnumerator();
    }

    private static void ValidateConfigLevel(GitConfigLevel level, bool disallowHighestLevel)
    {
        if (!Enum.IsDefined(level) || (disallowHighestLevel && level == GitConfigLevel.HighestLevel))
        {
            Throw(level);
        }

        static void Throw(GitConfigLevel level)
        {
            throw new ArgumentOutOfRangeException(nameof(level), level, "Invalid config level value!");
        }
    }

    private static int GetConfigLevelIndex(GitConfigLevel level)
    {
#if DEBUG
        ValidateConfigLevel(level, true);
#endif
        // 0 is an unused value of config level
        return (int)level - 1;
    }

    private struct ConfigLevelComparable(GitConfigLevel level) : IComparable<GitConfigLevel>
    {
        public readonly int CompareTo(GitConfigLevel other)
        {
            return ((int)level).CompareTo((int)other);
        }
    }

    /// <summary>
    /// Yields every entry, starting with the lowest level backend so that entries from higher levels come later (and
    /// win, for callers where the last value wins).
    /// </summary>
    private sealed class AllEnumerator : IEnumerator<GitConfigEntry>
    {
        private readonly GitConfig _parent;

        // Readers are sorted from the highest level to the lowest, so walk them backwards
        private int _readerIndex;
        private IEnumerator<GitConfigEntry>? _entryEnumerator;
        private bool _disposed = false;

        public GitConfigEntry Current { get; private set; } = null!;

        public AllEnumerator(GitConfig parent)
        {
            this._parent = parent;
            this._readerIndex = parent._readers.Count;
        }

        public bool MoveNext()
        {
            ObjectDisposedException.ThrowIf(this._disposed, this);

            if (this._entryEnumerator is not null && this._entryEnumerator.MoveNext())
            {
                this.Current = this._entryEnumerator.Current;
                return true;
            }

            while (true)
            {
                if (this._readerIndex == 0)
                {
                    this.Current = null!;
                    return false;
                }

                this._readerIndex -= 1;

                this._entryEnumerator?.Dispose();

                int entryIndex = this._parent._readers[this._readerIndex];
                this._entryEnumerator = this._parent._backendArray[entryIndex].Backend.GetEnumerator();

                if (this._entryEnumerator.MoveNext())
                {
                    this.Current = this._entryEnumerator.Current;
                    return true;
                }
            }
        }

        object IEnumerator.Current => this.Current;

        public void Dispose()
        {
            var tmp = this._entryEnumerator;
            if (tmp != null)
            {
                tmp.Dispose();
                this._entryEnumerator = null;
            }

            this.Current = null!;
            this._disposed = true;
        }

        public void Reset()
        {
            throw new NotSupportedException();
        }
    }
}