namespace Kiji.Incremental;

internal sealed class CacheLease : IAsyncDisposable
{
    private readonly FileStream _handle;

    private CacheLease(FileStream handle)
    {
        _handle = handle;
    }

    internal static async Task<CacheLease> AcquireAsync(string directory, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(directory);
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var lease = new CacheLease(new FileStream(Path.Combine(directory, "build.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None));
                CachePublicationTrace.Record(CachePublicationStep.Acquire);
                return lease;
            }
            catch (IOException) { await Task.Delay(50, cancellationToken); }
        }
    }

    public async ValueTask DisposeAsync()
    {
        try { CachePublicationTrace.Record(CachePublicationStep.Release); }
        finally { await _handle.DisposeAsync(); }
    }
}
