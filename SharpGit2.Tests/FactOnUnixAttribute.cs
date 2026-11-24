namespace SharpGit2.Tests;

public sealed class FactOnUnixAttribute : FactAttribute
{
    public FactOnUnixAttribute()
    {
        if (OperatingSystem.IsWindows())
        {
            this.Skip = "Test cannot run on Windows";
        }
    }
}

public sealed class FactOnWin32Attribute : FactAttribute
{
    public FactOnWin32Attribute()
    {
        if (!OperatingSystem.IsWindows())
        {
            this.Skip = "Test must run on Windows";
        }
    }
}