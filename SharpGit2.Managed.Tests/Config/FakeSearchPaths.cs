namespace SharpGit2.Managed.Tests.Config;

/// <summary>
/// The home/global/XDG/system search paths are process wide state. Every test class that modifies them has to be part
/// of this collection, so those classes never run concurrently with each other.
/// </summary>
public static class SearchPathCollection
{
    public const string Name = "SharpGit2 config search paths";
}

[CollectionDefinition(SearchPathCollection.Name)]
public sealed class SearchPathCollectionDefinition;

/// <summary>
/// Redirects the home, global, XDG and system search paths for the lifetime of the object.
/// </summary>
internal sealed class FakeSearchPaths : IDisposable
{
    public FakeSearchPaths(string home, string? xdg = null, string? system = null)
    {
        SystemDirectory.SetDirectories(SystemDirectory.Type.Home, [home]);
        SystemDirectory.SetDirectories(SystemDirectory.Type.Global, [home]);
        SystemDirectory.SetDirectories(SystemDirectory.Type.XDG, xdg == null ? [] : [xdg]);
        SystemDirectory.SetDirectories(SystemDirectory.Type.System, system == null ? [] : [system]);
        SystemDirectory.SetDirectories(SystemDirectory.Type.ProgramData, []);
    }

    public void Dispose()
    {
        SystemDirectory.Reset();
    }
}
