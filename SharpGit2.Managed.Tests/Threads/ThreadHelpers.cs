using System.Runtime.ExceptionServices;

namespace SharpGit2.Managed.Tests.Threads;

/// <summary>
/// Helpers for running a test body on several threads.
/// </summary>
internal static class ThreadHelpers
{
    /// <summary>
    /// Runs <paramref name="func"/> on <paramref name="threads"/> threads at once (each gets its thread number),
    /// <paramref name="repeats"/> times, with <paramref name="beforeTest"/> before and <paramref name="afterTest"/>
    /// after each round. The first exception a thread throws is rethrown once all threads are joined.
    /// </summary>
    public static void RunInParallel(int repeats, int threads, Action<int> func, Action? beforeTest = null, Action? afterTest = null)
    {
        for (int r = 0; r < repeats; ++r)
        {
            beforeTest?.Invoke();

            RunThreads(threads, func);

            afterTest?.Invoke();
        }
    }

    /// <summary>
    /// Starts <paramref name="threads"/> threads running <paramref name="func"/> (each gets its thread number), joins
    /// them, then rethrows the first exception any of them threw.
    /// </summary>
    public static void RunThreads(int threads, Action<int> func)
    {
        var errors = new ExceptionDispatchInfo?[threads];
        var th = new Thread[threads];

        for (int t = 0; t < threads; ++t)
        {
            int id = t;

            th[t] = new Thread(() =>
            {
                try
                {
                    func(id);
                }
                catch (Exception e)
                {
                    errors[id] = ExceptionDispatchInfo.Capture(e);
                }
            });

            th[t].Start();
        }

        foreach (var thread in th)
        {
            thread.Join();
        }

        foreach (var error in errors)
        {
            error?.Throw();
        }
    }
}
