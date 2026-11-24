namespace SharpGit2.Benchmarks.LibGit2.Marshalling;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Text;

using SharpGit2.Benchmarks.LibGit2.Native;

[CustomMarshaller(typeof(string[]), MarshalMode.ManagedToUnmanagedIn, typeof(ManagedToUnmanagedIn))]
[CustomMarshaller(typeof(ReadOnlySpan<string>), MarshalMode.ManagedToUnmanagedIn, typeof(ManagedToUnmanagedIn))]
public unsafe static class StringArrayMarshaller
{
    public static GitStringArray ConvertToUnmanaged(string[]? array)
    {
        return ConvertToUnmanaged(new ReadOnlySpan<string>(array));
    }

    public static GitStringArray ConvertToUnmanaged(ReadOnlySpan<string> array)
    {
        if (array.IsEmpty)
            return default;

        byte* strMemTmp = null;
        int countInitialized = 0;

        var arrayMemory = (byte**)NativeMemory.Alloc((nuint)array.Length * (nuint)sizeof(void*));

        try
        {
            for (int i = 0; i < array.Length; ++i, ++countInitialized)
            {
                string value = array[i];

                if (string.IsNullOrEmpty(value))
                {
                    arrayMemory[i] = null;
                    continue;
                }

                int exactCount = Encoding.UTF8.GetByteCount(value);

                byte* strMem = strMemTmp = (byte*)NativeMemory.Alloc((nuint)exactCount + 1);

                int written = Encoding.UTF8.GetBytes(value, new Span<byte>(strMem, exactCount));
                strMem[written] = 0;
                arrayMemory[i] = strMem;

                strMemTmp = null;
            }

            return new GitStringArray(arrayMemory, (nuint)array.Length);
        }
        catch
        {
            if (strMemTmp is not null)
            {
                NativeMemory.Free(strMemTmp);
            }

            for (int j = 0; j < countInitialized; ++j)
            {
                NativeMemory.Free(arrayMemory[j]);
            }

            NativeMemory.Free(arrayMemory);
            throw;
        }
    }

    public static void Free(GitStringArray array)
    {
        if (array.Strings is null)
            return;

        for (nuint i = 0; i < array.Count; ++i)
        {
            NativeMemory.Free(array.Strings[i]);
        }

        NativeMemory.Free(array.Strings);
    }

    public ref struct ManagedToUnmanagedIn
    {
        private GitStringArray _array;

        public void FromManaged(string[] array)
        {
            _array = ConvertToUnmanaged(array);
        }

        public void FromManaged(ReadOnlySpan<string> array)
        {
            _array = ConvertToUnmanaged(array);
        }

        public GitStringArray* ToUnmanaged()
        {
            return (GitStringArray*)Unsafe.AsPointer(ref _array);
        }

        public void Free()
        {
            StringArrayMarshaller.Free(_array);
            _array = default;
        }
    }
}
