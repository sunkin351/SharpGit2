namespace SharpGit2.Benchmarks;

using System.Text;

/// <summary>
/// Inputs for the diff benchmarks. Each scenario targets different behaviour in the
/// diff algorithms. All generated inputs use a fixed seed, so runs are comparable.
/// </summary>
public enum DiffScenario
{
    /// <summary>A real 44-line .csproj with a handful of version bumps.</summary>
    ProjectFileEdit,

    /// <summary>400 lines of code with 3 small edits: a typical commit.</summary>
    SmallEdit,

    /// <summary>5,000 lines with 60 small edits spread through the file.</summary>
    ScatteredEdits,

    /// <summary>5,000 lines where a 400-line block moved, plus a few small edits.</summary>
    BlockMove,

    /// <summary>5,000 lines with roughly a third rewritten. Stresses the Myers cost limit.</summary>
    HeavyRewrite,

    /// <summary>
    /// 5,000 lines drawn from only 40 distinct lines. Almost no line is unique, so
    /// patience falls back to Myers and histogram builds long chains.
    /// </summary>
    Repetitive,

    /// <summary>100,000 lines with 300 small edits spread through the file.</summary>
    LargeFile,
}

internal static class DiffBenchmarkInputs
{
    /// <summary>Returns the old and new file for a scenario, as UTF-8.</summary>
    public static (byte[] Old, byte[] New) Create(DiffScenario scenario)
    {
        if (scenario == DiffScenario.ProjectFileEdit)
        {
            return (Encoding.UTF8.GetBytes(ProjectFileBefore), Encoding.UTF8.GetBytes(ProjectFileAfter));
        }

        var random = new Random(20261109 + (int)scenario);
        List<string> oldLines, newLines;

        switch (scenario)
        {
            case DiffScenario.SmallEdit:
                oldLines = CodeLines(random, 400);
                newLines = WithEdits(random, oldLines, edits: 3, maxRun: 3, r => CodeLine(r, 2));
                break;

            case DiffScenario.ScatteredEdits:
                oldLines = CodeLines(random, 5_000);
                newLines = WithEdits(random, oldLines, edits: 60, maxRun: 5, r => CodeLine(r, 2));
                break;

            case DiffScenario.BlockMove:
                oldLines = CodeLines(random, 5_000);
                newLines = new List<string>(oldLines);
                List<string> block = newLines.GetRange(1_000, 400);
                newLines.RemoveRange(1_000, 400);
                newLines.InsertRange(3_100, block);
                newLines = WithEdits(random, newLines, edits: 10, maxRun: 3, r => CodeLine(r, 2));
                break;

            case DiffScenario.HeavyRewrite:
                oldLines = CodeLines(random, 5_000);
                newLines = WithEdits(random, oldLines, edits: 250, maxRun: 16, r => CodeLine(r, 2));
                break;

            case DiffScenario.Repetitive:
                List<string> vocabulary = CodeLines(random, 40);
                oldLines = new List<string>(5_000);
                for (int i = 0; i < 5_000; i++)
                {
                    oldLines.Add(vocabulary[random.Next(vocabulary.Count)]);
                }

                newLines = WithEdits(random, oldLines, edits: 60, maxRun: 5, r => vocabulary[r.Next(vocabulary.Count)]);
                break;

            case DiffScenario.LargeFile:
                oldLines = CodeLines(random, 100_000);
                newLines = WithEdits(random, oldLines, edits: 300, maxRun: 5, r => CodeLine(r, 2));
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(scenario), scenario, null);
        }

        return (Encode(oldLines), Encode(newLines));
    }

    internal static byte[] Encode(List<string> lines)
    {
        var builder = new StringBuilder();

        foreach (string line in lines)
        {
            builder.Append(line).Append('\n');
        }

        return Encoding.UTF8.GetBytes(builder.ToString());
    }

    /// <summary>
    /// Generates code-like text: braces, blank lines and common statements repeat
    /// often, the rest is mostly unique. This mix matters, because the algorithms
    /// treat unique and repeated lines very differently.
    /// </summary>
    internal static List<string> CodeLines(Random random, int count)
    {
        var lines = new List<string>(count);
        int indent = 1;

        for (int i = 0; i < count; i++)
        {
            double kind = random.NextDouble();

            if (kind < 0.10)
            {
                lines.Add("");
            }
            else if (kind < 0.17)
            {
                lines.Add(Indent(indent) + "{");
                indent = Math.Min(indent + 1, 5);
            }
            else if (kind < 0.24)
            {
                indent = Math.Max(indent - 1, 0);
                lines.Add(Indent(indent) + "}");
            }
            else
            {
                lines.Add(CodeLine(random, indent));
            }
        }

        return lines;
    }

    internal static string CodeLine(Random random, int indent)
    {
        if (random.NextDouble() < 0.08)
        {
            return Indent(indent) + CommonStatements[random.Next(CommonStatements.Length)];
        }

        string a = Identifier(random), b = Identifier(random), c = Identifier(random);

        string statement = random.Next(4) switch
        {
            0 => $"var {a} = {b}.{c}({random.Next(1_000)});",
            1 => $"if ({a} > {b}.{c}) {a} = {random.Next(100)};",
            2 => $"{a}.{b}({c}, \"{Identifier(random)}\");",
            _ => $"return {a} + {b} * {random.Next(10_000)};",
        };

        return Indent(indent) + statement;
    }

    private static string Identifier(Random random)
    {
        return Words[random.Next(Words.Length)] + Words[random.Next(Words.Length)];
    }

    private static string Indent(int level) => new(' ', level * 4);

    /// <summary>
    /// Applies <paramref name="edits"/> random insertions, deletions and replacements,
    /// each covering 1 to <paramref name="maxRun"/> lines.
    /// </summary>
    internal static List<string> WithEdits(Random random, List<string> lines, int edits, int maxRun, Func<Random, string> newLine)
    {
        var result = new List<string>(lines);

        // Apply from the end, so earlier positions stay valid
        var positions = new SortedSet<int>();
        while (positions.Count < Math.Min(edits, lines.Count))
        {
            positions.Add(random.Next(lines.Count));
        }

        foreach (int position in positions.Reverse())
        {
            int run = random.Next(1, maxRun + 1);

            switch (random.Next(3))
            {
                case 0: // insert
                    for (int i = 0; i < run; i++)
                    {
                        result.Insert(position, newLine(random));
                    }

                    break;

                case 1: // delete
                    result.RemoveRange(position, Math.Min(run, result.Count - position));
                    break;

                default: // replace
                    for (int i = 0; i < run && position + i < result.Count; i++)
                    {
                        result[position + i] = newLine(random);
                    }

                    break;
            }
        }

        return result;
    }

    private static readonly string[] CommonStatements =
    [
        "return;",
        "break;",
        "continue;",
        "return true;",
        "return false;",
        "return null;",
        "throw new InvalidOperationException();",
        "else",
        "try",
        "finally",
    ];

    private static readonly string[] Words =
    [
        "alpha", "buffer", "count", "delta", "entry", "file", "graph", "hash", "index", "join",
        "key", "length", "merge", "node", "offset", "path", "query", "record", "stream", "tree",
        "update", "value", "writer", "xref", "yield", "zone", "blob", "commit", "diff", "hunk",
        "line", "object", "pack", "ref", "tag", "author", "branch", "config", "remote", "status",
    ];

    internal const string ProjectFileBefore = """
                                  <Project Sdk="Microsoft.NET.Sdk">

                                      <PropertyGroup>
                                          <OutputType>Exe</OutputType>
                                          <TargetFramework>net8.0</TargetFramework>
                                          <RootNamespace>Server</RootNamespace>
                                          <AssemblyName>Server</AssemblyName>

                                      </PropertyGroup>

                                      <PropertyGroup Condition="'$(Configuration)|$(Platform)'=='Debug|AnyCPU'">
                                          <DefineConstants>DEBUG;TRACE</DefineConstants>
                                          <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
                                      </PropertyGroup>

                                      <PropertyGroup Condition="'$(Configuration)|$(Platform)'=='Release|AnyCPU'">
                                          <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
                                      </PropertyGroup>

                                      <ItemGroup>
                                          <PackageReference Include="CommunityToolkit.HighPerformance" Version="8.2.2" />
                                          <PackageReference Include="Dapper" Version="2.1.35" />
                                          <PackageReference Include="EmailValidation" Version="1.2.0" />
                                          <PackageReference Include="FluentMigrator" Version="5.2.0" />
                                          <PackageReference Include="FluentMigrator.Runner.MySql" Version="5.2.0" />
                                          <PackageReference Include="log4net" Version="2.0.17" />
                                          <PackageReference Include="MailKit" Version="4.7.1" />
                                          <PackageReference Include="Microsoft.CodeAnalysis.CSharp" Version="4.9.2" />
                                          <PackageReference Include="Microsoft.IO.RecyclableMemoryStream" Version="3.0.1" />
                                          <PackageReference Include="MimeKit" Version="4.7.1" />
                                          <PackageReference Include="MySqlConnector" Version="2.3.7" />
                                          <PackageReference Include="System.IO.Pipelines" Version="8.0.0" />
                                          <PackageReference Include="System.Reactive" Version="6.0.1" />
                                          <PackageReference Include="System.Threading.Tasks.Extensions" Version="4.5.4" />
                                      </ItemGroup>

                                      <ItemGroup>
                                          <ProjectReference Include="..\Framework\Core\Core\PMU.Core.csproj" />
                                          <ProjectReference Include="..\Framework\Sockets\Sockets\Sockets.csproj" />
                                      </ItemGroup>

                                  </Project>
                                  """;

    internal const string ProjectFileAfter = """
                                  <Project Sdk="Microsoft.NET.Sdk">

                                      <PropertyGroup>
                                          <OutputType>Exe</OutputType>
                                          <TargetFramework>net9.0</TargetFramework>
                                          <RootNamespace>Server</RootNamespace>
                                          <AssemblyName>Server</AssemblyName>

                                      </PropertyGroup>

                                      <PropertyGroup Condition="'$(Configuration)|$(Platform)'=='Debug|AnyCPU'">
                                          <DefineConstants>DEBUG;TRACE</DefineConstants>
                                          <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
                                      </PropertyGroup>

                                      <PropertyGroup Condition="'$(Configuration)|$(Platform)'=='Release|AnyCPU'">
                                          <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
                                      </PropertyGroup>

                                      <ItemGroup>
                                          <PackageReference Include="CommunityToolkit.HighPerformance" Version="8.3.2" />
                                          <PackageReference Include="Dapper" Version="2.1.35" />
                                          <PackageReference Include="EmailValidation" Version="1.2.0" />
                                          <PackageReference Include="FluentMigrator" Version="5.2.0" />
                                          <PackageReference Include="FluentMigrator.Runner.MySql" Version="5.2.0" />
                                          <PackageReference Include="LibGit2Sharp.NativeBinaries" Version="2.0.322" />
                                          <PackageReference Include="log4net" Version="3.0.3" />
                                          <PackageReference Include="MailKit" Version="4.8.0" />
                                          <PackageReference Include="Microsoft.CodeAnalysis.CSharp" Version="4.11.0" />
                                          <PackageReference Include="Microsoft.IO.RecyclableMemoryStream" Version="3.0.1" />
                                          <PackageReference Include="MimeKit" Version="4.8.0" />
                                          <PackageReference Include="MySqlConnector" Version="2.4.0" />
                                          <PackageReference Include="System.IO.Pipelines" Version="9.0.0" />
                                          <PackageReference Include="System.Reactive" Version="6.0.1" />
                                          <PackageReference Include="System.Threading.Tasks.Extensions" Version="4.6.0" />
                                  		<PackageReference Include="SharpGit2" Version="0.5.1" />
                                      </ItemGroup>

                                      <ItemGroup>
                                          <ProjectReference Include="..\Framework\Core\Core\PMU.Core.csproj" />
                                          <ProjectReference Include="..\Framework\Sockets\Sockets\Sockets.csproj" />
                                      </ItemGroup>

                                  </Project>
                                  """;
}
