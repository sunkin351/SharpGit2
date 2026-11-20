using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace SharpGit2.Managed.Tests.Network.GitProtocol;

/// <summary>
/// A <c>git daemon</c> serving the repositories under a directory on a free port of the loopback address, for the
/// git:// tests. Every repository is exported, and pushes are allowed.
/// </summary>
internal sealed class GitDaemon : IDisposable
{
    private readonly Process process;
    private readonly StringBuilder log = new();

    private GitDaemon(Process process, int port)
    {
        this.process = process;
        this.Port = port;
    }

    public int Port { get; }

    /// <summary>The git:// URL of a repository under the served directory.</summary>
    public string Url(string relativePath) => $"git://127.0.0.1:{this.Port}/{relativePath}";

    /// <summary>What the daemon logged (it's verbose), for failure messages.</summary>
    public string Log
    {
        get
        {
            lock (this.log)
            {
                return this.log.ToString();
            }
        }
    }

    public static GitDaemon Start(string basePath)
    {
        int port = FreePort();

        var startInfo = new ProcessStartInfo("git")
        {
            UseShellExecute = false,
            RedirectStandardError = true,
            RedirectStandardOutput = true
        };

        foreach (string argument in (string[])[
                     "daemon", "--verbose", "--reuseaddr", "--export-all", "--enable=receive-pack", "--informative-errors",
                     "--listen=127.0.0.1", $"--port={port}", $"--base-path={basePath}", basePath])
        {
            startInfo.ArgumentList.Add(argument);
        }

        var process = Process.Start(startInfo) ?? throw new InvalidOperationException("Could not start git daemon");
        var daemon = new GitDaemon(process, port);

        process.ErrorDataReceived += daemon.OnOutput;
        process.OutputDataReceived += daemon.OnOutput;
        process.BeginErrorReadLine();
        process.BeginOutputReadLine();

        daemon.WaitUntilListening();

        return daemon;
    }

    private void OnOutput(object sender, DataReceivedEventArgs e)
    {
        if (e.Data != null)
        {
            lock (this.log)
            {
                this.log.AppendLine(e.Data);
            }
        }
    }

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();

        return port;
    }

    private void WaitUntilListening()
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);

        while (DateTime.UtcNow < deadline)
        {
            if (this.process.HasExited)
            {
                throw new InvalidOperationException($"git daemon exited: {this.Log}");
            }

            try
            {
                using var client = new TcpClient();
                client.Connect(IPAddress.Loopback, this.Port);
                return;
            }
            catch (SocketException)
            {
                Thread.Sleep(50);
            }
        }

        throw new TimeoutException($"git daemon didn't start listening: {this.Log}");
    }

    public void Dispose()
    {
        try
        {
            if (!this.process.HasExited)
            {
                this.process.Kill(entireProcessTree: true);
                this.process.WaitForExit(5000);
            }
        }
        catch (InvalidOperationException)
        {
            // Already gone
        }

        this.process.Dispose();
    }
}
