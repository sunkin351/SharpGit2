namespace SharpGit2.Managed.Tests;

/// <summary>
/// The umask is process wide state, and the only way to read it is to set it and restore it. While it is changed,
/// files created by other tests get the wrong permissions, and other tests reading it see the wrong value. Every test
/// class that reads or changes the umask has to be part of this collection. Parallelization is disabled so the
/// collection runs on its own, after every parallel test.
/// </summary>
public static class UmaskCollection
{
    public const string Name = "SharpGit2 umask";
}

[CollectionDefinition(UmaskCollection.Name, DisableParallelization = true)]
public sealed class UmaskCollectionDefinition;
