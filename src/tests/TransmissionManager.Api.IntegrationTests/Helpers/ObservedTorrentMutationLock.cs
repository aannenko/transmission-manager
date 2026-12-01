using TransmissionManager.Api.Services.Concurrency;

namespace TransmissionManager.Api.IntegrationTests.Helpers;

internal sealed class ObservedTorrentMutationLock : ITorrentMutationLock
{
    private readonly TorrentMutationLock _lock = new();
    private readonly TaskCompletionSource _contended = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Completes once a caller has had to wait for the lock.</summary>
    public Task Contended => _contended.Task;

    public ValueTask<TorrentMutationLease> EnterAsync(CancellationToken cancellationToken)
    {
        var entering = _lock.EnterAsync(cancellationToken);
        if (!entering.IsCompleted)
            _ = _contended.TrySetResult();

        return entering;
    }

    /// <summary>Whether the lock could be taken at once; takes and releases it if so, without counting as contention.</summary>
    public async Task<bool> IsFreeAsync()
    {
        using var cancellation = new CancellationTokenSource();
        var entering = _lock.EnterAsync(cancellation.Token);
        var isFree = entering.IsCompleted;
        if (!isFree)
            await cancellation.CancelAsync().ConfigureAwait(false);

        try
        {
            (await entering.ConfigureAwait(false)).Dispose();
        }
        catch (OperationCanceledException)
        {
        }

        return isFree;
    }
}
