using System.Reflection;
using System.Reflection.Emit;

namespace SharpGit2.Managed.Tests;

public abstract class SharpGit2BasicTests
{
    protected static readonly string FixturePath = Path.GetFullPath("../../../../TestingResources", Environment.CurrentDirectory);

    public static string Fixture(string fixtureName)
    {
        return Fixture(FixturePath, fixtureName);
    }

    public static string Fixture(string basePath, string fixtureName)
    {
        return Path.Combine(basePath, fixtureName);
    }

    protected static readonly Func<ITestOutputHelper, string?> GetTestName;

    static SharpGit2BasicTests()
    {
        var method = new DynamicMethod("SharpGit2_GetTestName", typeof(string), [typeof(ITestOutputHelper)]);

        var gen = method.GetILGenerator();

        var actualType = typeof(Xunit.v3.TestOutputHelper);

        var field = actualType.GetField("state", BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new MissingFieldException(actualType.FullName, "state");

        var field2 = field.FieldType.GetField("testMethodUniqueID", BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new MissingFieldException(field.FieldType.FullName, "testMethodUniqueID");

        var local = gen.DeclareLocal(actualType);
        var branchTarget = gen.DefineLabel();

        gen.Emit(OpCodes.Ldarg_0);
        gen.Emit(OpCodes.Isinst, actualType);
        gen.Emit(OpCodes.Stloc, local);

        gen.Emit(OpCodes.Ldloc, local);
        gen.Emit(OpCodes.Brfalse, branchTarget);

        gen.Emit(OpCodes.Ldloc, local);
        gen.Emit(OpCodes.Ldfld, field);
        gen.Emit(OpCodes.Ldfld, field2);
        gen.Emit(OpCodes.Ret);

        gen.MarkLabel(branchTarget);
        gen.Emit(OpCodes.Ldnull);
        gen.Emit(OpCodes.Ret);

        GetTestName = method.CreateDelegate<Func<ITestOutputHelper, string?>>();
    }
}