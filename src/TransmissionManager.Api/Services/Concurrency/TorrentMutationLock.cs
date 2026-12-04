namespace TransmissionManager.Api.Services.Concurrency;

#pragma warning disable CA1001 // Types that own disposable fields should be disposable - disposing a SemaphoreSlim strands its queued waiters and makes a later Release throw, and it holds nothing to dispose while AvailableWaitHandle is never read
internal sealed class TorrentMutationLock : ITorrentMutationLock
#pragma warning restore CA1001 // Types that own disposable fields should be disposable
{
    private readonly SemaphoreSlim _semaphore = new(1, 1);

    public async ValueTask<SemaphoreSlimHandle> EnterAsync(CancellationToken cancellationToken)
    {
        await _semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
        return new(_semaphore);
    }
}
