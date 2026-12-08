namespace TransmissionManager.Api.Services.Concurrency;

internal readonly struct SemaphoreSlimHandle : IDisposable
{
    private readonly SemaphoreSlim? _semaphore;

    public SemaphoreSlimHandle(SemaphoreSlim semaphore)
    {
        _semaphore = semaphore;
    }

    public void Dispose() => _ = _semaphore?.Release();
}
