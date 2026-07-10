using Xunit;

[assembly: AssemblyFixture(typeof(SharpGit2.Managed.Tests.SharpGit2AssemblyFixture))]

namespace SharpGit2.Managed.Tests;

public sealed class SharpGit2AssemblyFixture : IDisposable
{
    public void Dispose()
    {
        try
        {
            Directory.Delete(SharpGit2RepositoryTestBase.TemporaryDirectory, true);
        }
        catch (DirectoryNotFoundException)
        {
        }
    }
}