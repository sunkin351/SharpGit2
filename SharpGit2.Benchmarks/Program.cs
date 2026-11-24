namespace SharpGit2.Benchmarks;

using System.Runtime.InteropServices;

using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Running;

public class Program
{
    public static void Main(string[] args)
    {
        UseCurrentDotNetInstall();

        var config = DefaultConfig.Instance;
        //var summary = BenchmarkRunner.Run<Benchmarks>(config, args);

        // Use this to select benchmarks from the console:
        var summaries = BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args, config);
    }

    /// <summary>
    /// BenchmarkDotNet builds and runs each benchmark with whichever <c>dotnet</c> is first on PATH. That can be an install
    /// without this runtime's SDK, such as a system install when an IDE starts this process from a user install
    /// (~/.dotnet). Putting the install that runs this process first on PATH makes BenchmarkDotNet use it as well.
    /// </summary>
    /// <remarks>
    /// Only needed while .NET 11 isn't installed system wide. The <c>--cli</c> option doesn't help, as it is ignored for
    /// jobs from attributes such as <c>[SimpleJob]</c>.
    /// </remarks>
    private static void UseCurrentDotNetInstall()
    {
        // The runtime lives in <root>/shared/Microsoft.NETCore.App/<version>/
        string runtimeDirectory = RuntimeEnvironment.GetRuntimeDirectory();
        string? root = Directory.GetParent(Path.TrimEndingDirectorySeparator(runtimeDirectory))?.Parent?.Parent?.FullName;

        if (root == null || !File.Exists(Path.Combine(root, OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet")))
        {
            return;
        }

        string path = Environment.GetEnvironmentVariable("PATH") ?? "";
        Environment.SetEnvironmentVariable("PATH", root + Path.PathSeparator + path);
    }
}
