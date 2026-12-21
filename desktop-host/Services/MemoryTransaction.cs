namespace WinTweakStudio.Services;

// Synchronous, thread-affine lease; never hold it across await.
internal sealed class MemoryTransaction : IDisposable
{
    internal const string MutexName = @"Global\MyTweakerStudio.MemoryTransactions.v1";
    private readonly Mutex _mutex = new(false, MutexName);

    public MemoryTransaction()
    {
        try
        {
            if (!_mutex.WaitOne(TimeSpan.FromSeconds(30)))
                throw new TimeoutException("Memory file is busy. Retry the operation.");
        }
        catch (AbandonedMutexException) { /* This thread now owns the mutex. */ }
        catch { _mutex.Dispose(); throw; }
    }

    public void Dispose()
    {
        _mutex.ReleaseMutex();
        _mutex.Dispose();
    }
}
