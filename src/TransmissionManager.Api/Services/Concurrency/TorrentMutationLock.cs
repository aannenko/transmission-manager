namespace TransmissionManager.Api.Services.Concurrency;

#pragma warning disable CA1001 // Types that own disposable fields should be disposable - disposing a SemaphoreSlim strands its queued waiters and makes a later Release throw, and it holds nothing to dispose while AvailableWaitHandle is never read
internal sealed class TorrentMutationLock : ITorrentMutationLock
#pragma warning restore CA1001 // Types that own disposable fields should be disposable
{
    private readonly SemaphoreSlim _semaphore = new(1, 1);

    private TorrentMutationLease? _holder;

    public async ValueTask<TorrentMutationLease> EnterAsync(CancellationToken cancellationToken)
    {
        await _semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);

        var lease = new TorrentMutationLease(this);
        Volatile.Write(ref _holder, lease);
        return lease;
    }

    public bool IsHeldBy(TorrentMutationLease lease) => Volatile.Read(ref _holder) == lease;

    public void Release(TorrentMutationLease lease)
    {
        if (Interlocked.CompareExchange(ref _holder, null, lease) == lease)
            _ = _semaphore.Release();
    }
}
