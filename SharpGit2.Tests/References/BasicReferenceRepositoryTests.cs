using System.Diagnostics.CodeAnalysis;
using System.Text;

using SharpGit2.Managed.Internal;

using TerraFX.Interop.Windows;

namespace SharpGit2.Managed.Tests.References;

/// <summary>
/// Basic reference operations on a repository.
/// </summary>
public class BasicReferenceRepositoryTests : SharpGit2RepositoryTestBase
{
    private string LooseTagRefName = "refs/tags/e90810b";

    public BasicReferenceRepositoryTests(ITestOutputHelper output)
    {
        this.InitSandbox(nameof(BasicReferenceRepositoryTests), GetTestName(output), "testrepo");

        this.Repository.SetIdentity("me", "foo@example.com");

        foreach (var name in this.Repository.Worktrees.EnumerateNames())
        {
            this.Repository.Worktrees.Lookup(name)?.Prune(default);
        }
    }

    [Fact(DisplayName = "Reference reallocation")]
    public void ReferenceRealloc()
    {
        const string newName = "refs/tags/awful/name-which-is/clearly/really-that-much/longer-than/the-old-one";

        var reference = this.Repository!.References.Lookup(this.LooseTagRefName);
        Assert.NotNull(reference);
        Assert.Equal(this.LooseTagRefName, reference.ReferenceName);

        var newReference = reference.WithReferenceName(newName);
        Assert.NotNull(newReference);
        Assert.Equal(newName, newReference.ReferenceName);
        Assert.Equal(this.LooseTagRefName, reference.ReferenceName); // ensure the original object did not change.
        Assert.Equal(reference.ReferenceType, newReference.ReferenceType);
        Assert.Equal(reference.SymbolicTarget, newReference.SymbolicTarget);
        Assert.True(GitObjectID.Equals(in reference.DirectTarget, in newReference.DirectTarget));

        newReference = reference.Rename(newName, true, "log message");
        Assert.NotNull(newReference);
        Assert.Equal(newName, newReference.ReferenceName);
        Assert.Equal(this.LooseTagRefName, reference.ReferenceName); // ensure the original object did not change.
        Assert.Equal(reference.ReferenceType, newReference.ReferenceType);
        Assert.Equal(reference.SymbolicTarget, newReference.SymbolicTarget);
        Assert.True(GitObjectID.Equals(in reference.DirectTarget, in newReference.DirectTarget));
    }

    [FactOnWin32(DisplayName = "Win32 Long paths")]
    [SuppressMessage("Interoperability", "CA1416:Validate platform compatibility")]
    public void LongPaths()
    {
        var id = GitObjectID.Parse("099fabac3a9ea935598528c27f866e34089c2eff", GitObjectIDType.SHA1);

        string @base = this.Repository!.RepositoryPath!;

        int baseLength = GitPath.GetUnicodeCharacterLength(@base);

        int extraLength = "logs/refs/heads/".Length + ".lock".Length;

        int remainingLength = MAX.MAX_PATH - (baseLength + extraLength);

        Assert.True(remainingLength > 0);

        var refName = new StringBuilder("refs/heads/", extraLength + remainingLength).Append('a', remainingLength).ToString();

        var one = this.Repository.References.Create(refName, in id, false, null);

        Assert.NotNull(one);

        Assert.ThrowsAny<Exception>(() => this.Repository.References.Create(refName + "z", in id, false, null));
    }
}