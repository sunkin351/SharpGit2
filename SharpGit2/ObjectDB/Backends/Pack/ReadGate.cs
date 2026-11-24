namespace SharpGit2.Managed.ObjectDB.Backends.Pack;

/// <summary>
/// Lets any number of readers use something without locking, while another thread releases it:
/// releasing waits (without blocking anyone) for the readers that are already in, and then the last one out does the work.
/// </summary>
/// <remarks>
/// Once closed, readers which are already inside may still enter again, so that an operation which calls others on the same
/// object can't be cut in half. New readers are turned away as soon as nobody is inside.
/// </remarks>
internal struct ReadGate
{
    // The sign bit means closed, and the rest counts the readers that are inside.
    private int state;

    /// <returns><see langword="false"/> if the gate is closed and nobody is inside.</returns>
    public bool TryEnter()
    {
        while (true)
        {
            int current = Volatile.Read(ref this.state);

            if (current == int.MinValue)
            {
                return false;
            }

            if (Interlocked.CompareExchange(ref this.state, current + 1, current) == current)
            {
                return true;
            }
        }
    }

    /// <returns><see langword="true"/> if this was the last reader of a closed gate, so the caller has to release what it guarded.</returns>
    public bool Exit()
    {
        return Interlocked.Decrement(ref this.state) == int.MinValue;
    }

    /// <returns><see langword="true"/> if nobody was inside, so the caller has to release what it guarded right away.</returns>
    public bool Close()
    {
        return Interlocked.Or(ref this.state, int.MinValue) == 0;
    }
}

internal interface IReadGated
{
    void ExitRead();
}

/// <summary>Keeps a <see cref="GitPackFile"/> or <see cref="GitMultiPackIndexFile"/> from being released until it is disposed.</summary>
internal readonly struct ReadLease(IReadGated? owner) : IDisposable
{
    public void Dispose() => owner?.ExitRead();
}
