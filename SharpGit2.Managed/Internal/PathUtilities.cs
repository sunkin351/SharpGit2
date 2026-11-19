using System.Buffers;
using System.Diagnostics;
using System.Runtime.InteropServices;

using CommunityToolkit.HighPerformance.Buffers;

namespace SharpGit2.Managed.Internal;

internal static class PathUtilities
{
    /// <summary>
    /// Whether the path is a root: "/", or on Windows a drive root like "C:/" or "C:\".
    /// </summary>
    public static bool IsRootPath(ReadOnlySpan<char> path)
    {
        if (OperatingSystem.IsWindows()
            && path.Length == 3
            && char.IsAsciiLetter(path[0])
            && path[1] == ':'
            && path[2] is '/' or '\\')
        {
            return true;
        }

        return path is "/";
    }

    public static readonly StringPool PathStringPool = new();
    public static readonly SearchValues<char> InvalidPathCharacters = SearchValues.Create(Path.GetInvalidPathChars());

    private static readonly SearchValues<char> Win32PathSeparators = SearchValues.Create('/', '\\');

    public static ReadOnlySpan<char> GetDirectoryName(ReadOnlySpan<char> path)
    {
        return Path.GetDirectoryName(path);
    }

    public static ReadOnlySpan<char> GetBaseName(ReadOnlySpan<char> path)
    {
        return Path.GetFileName(path);
    }

    public static int GetBaseNameOffset(ReadOnlySpan<char> path)
    {
        Debug.Assert(path.TrimEnd().Length == path.Length);

        return path.Length - GetBaseName(path).Length; // basename is always at the end of the path
    }

    public static int GetRootLength(ReadOnlySpan<char> path)
    {
        return Path.GetPathRoot(path).Length;
    }

    public static bool IsPathRoot(ReadOnlySpan<char> path)
    {
        if (OperatingSystem.IsWindows())
        {
            return path.Length == 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '/' or '\\';
        }

        return path.SequenceEqual("/");
    }

    public static bool IsPathDotOrDotDot(ReadOnlySpan<char> name)
    {
        return name is "." or "..";
    }

    public static bool IsPathAbsolute(ReadOnlySpan<char> path)
    {
        if (OperatingSystem.IsWindows())
        {
            return path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '/' or '\\';
        }

        return path.StartsWith('/');
    }

    public static void MakePosix(Span<char> buffer)
    {
        buffer.Replace('\\', '/');
    }

    public static void MakePosix(ReadOnlySpan<char> input, Span<char> output)
    {
        Debug.Assert(output.Length >= input.Length);

        input.Replace(output, '\\', '/');
    }

    public static bool IsPathRelative(ReadOnlySpan<char> path)
    {
        return path.StartsWith("./") || path.StartsWith("../");
    }

    public static string PathFromUrl(string url)
    {
        throw new NotImplementedException();
    }

    public static bool EndsInDirectorySeparator(ReadOnlySpan<char> path)
    {
        if (GetRootLength(path) < path.Length)
        {
            return path[^1] == '/' || (OperatingSystem.IsWindows() && path[^1] == '\\');
        }

        return false;
    }

    /// <summary>
    /// Joins <paramref name="path"/> under <paramref name="base"/> unless it has a root (<see cref="GitPath.RootOffset"/>:
    /// '/', a drive letter, or on Windows a '\' or network root). <paramref name="root_at"/> is the length of the base (or
    /// of the base prefix of a rooted path, else its root offset).
    /// </summary>
    public static string JoinUnrooted(string path, string? @base, out int root_at)
    {
        ArgumentNullException.ThrowIfNull(path);

        int root = GitPath.RootOffset(path);

        string result;
        if (@base is not null && root < 0)
        {
            result = GitPath.PosixJoin(@base, path);

            root = @base.Length;
        }
        else
        {
            result = path;

            if (root < 0)
            {
                root = 0;
            }
            else if (@base is not null && PathEqualOrPrefix(@base, path, out int prefixLength) != EqualOrPrefixResult.NotEqual)
            {
                root = prefixLength;
            }
        }

        root_at = root;
        return result;
    }

    public enum EqualOrPrefixResult
    {
        NotEqual,
        Equal,
        Prefix
    }

    public static EqualOrPrefixResult PathEqualOrPrefix(string parent, string child, out int prefixLen)
    {
        int p = 0, c = 0;
        bool lastSlash = false;

        while (p < parent.Length && c < child.Length)
        {
            lastSlash = parent[p] == '/';

            if (parent[p++] != child[c++])
            {
                goto not_equal;
            }
        }

        if (p >= parent.Length)
        {
            if (c >= child.Length)
            {
                prefixLen = p;
                return EqualOrPrefixResult.Equal;
            }

            if (child[c] == '/' || lastSlash)
            {
                prefixLen = p - (lastSlash ? 1 : 0);
                return EqualOrPrefixResult.Prefix;
            }
        }

    not_equal:
        prefixLen = 0;
        return EqualOrPrefixResult.NotEqual;
    }

    public static string NormalizePath(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            if (path.Contains('\\'))
            {
                var span = Path.TrimEndingDirectorySeparator(path.AsSpan());

                return string.Create(span.Length, span, (output, input) =>
                {
                    input.Replace(output, '\\', '/'); // normalize all paths to use /'s
                });
            }
        }

        if (Path.EndsInDirectorySeparator(path))
        {
            return Path.TrimEndingDirectorySeparator(path);
        }

        return path;
    }

    public static string? FindDirectory(string directory)
    {
        directory = Path.GetFullPath(directory);

        return Path.GetDirectoryName(directory);
    }

    private ref struct ValueStringBuilder
    {
        private char[]? _array;
        private Span<char> _span;
        private int _pos;

        public ValueStringBuilder(Span<char> initialBuffer)
        {
            this._span = initialBuffer;
        }

        public ValueStringBuilder(int initialCapacity)
        {
            this._array = ArrayPool<char>.Shared.Rent(initialCapacity);
            this._span = this._array;
        }

        public void Append(char value)
        {
            this.EnsureCapacity(this._pos + 1);

            this._span[this._pos++] = value;
        }

        public void Append(ReadOnlySpan<char> span)
        {
            int pos = this._pos;

            this.EnsureCapacity(pos + span.Length);

            span.CopyTo(this._span.Slice(pos));

            this._pos = pos + span.Length;
        }

        public void AppendWithReplace(ReadOnlySpan<char> span, char oldChar, char newChar)
        {
            int pos = this._pos;

            this.EnsureCapacity(pos + span.Length);

            span.Replace(this._span.Slice(pos), oldChar, newChar);

            this._pos = pos + span.Length;
        }

        public void NormalizePath(ReadOnlySpan<char> path)
        {
            char[]? pooledArray = null;
            if (!IsPathAbsolute(path))
            {
                string cwd = Environment.CurrentDirectory;

                Debug.Assert(!string.IsNullOrEmpty(cwd));

                pooledArray = ArrayPool<char>.Shared.Rent(cwd.Length + 1 + path.Length);

                bool success = Path.TryJoin(cwd, path, pooledArray, out int written);
                Debug.Assert(success);

                path = pooledArray.AsSpan(0, written);
            }

            try
            {
                int rootLength = GetRootLength(path);

                if (OperatingSystem.IsWindows())
                {
                }
                else
                {
                }
            }
            finally
            {
                if (pooledArray is not null)
                {
                    ArrayPool<char>.Shared.Return(pooledArray);
                }
            }
        }

        public ref char GetPinnableReference()
        {
            // Make into null-terminated string and return reference to the beginning
            this.EnsureCapacity(this._pos + 1);

            this._span[this._pos] = '\0';

            return ref MemoryMarshal.GetReference(this._span);
        }

        public readonly ReadOnlySpan<char> WrittenSpan => this._span.Slice(0, this._pos);

        private void EnsureCapacity(int capacity)
        {
            Debug.Assert(capacity > 0);

            if (this._span.Length < capacity)
            {
                this.Grow(capacity);
            }
        }

        private void Grow(int newCap)
        {
            char[] array = ArrayPool<char>.Shared.Rent(newCap);

            this._span[..this._pos].CopyTo(array);

            this._span = array;

            char[]? array2 = this._array;
            if (array2 is not null)
            {
                ArrayPool<char>.Shared.Return(array2);
            }

            this._array = array;
        }

        public void Dispose()
        {
            if (this._array is not null)
            {
                ArrayPool<char>.Shared.Return(this._array);
            }

            this._array = null;
            this._span = default;
            this._pos = 0;
        }
    }
}