using TransmissionManager.Api.Services.Concurrency;

namespace TransmissionManager.Api.Tests.Services.Concurrency;

[Parallelizable(ParallelScope.All)]
internal sealed class TorrentMutationLockTests
{
    private static readonly TimeSpan _hangGuard = TimeSpan.FromSeconds(10);

    [Test]
    public async Task EnterAsync_WhenCancelledWhileWaiting_TakesNothing()
    {
        var mutationLock = new TorrentMutationLock();
        var held = await mutationLock.EnterAsync(CancellationToken.None).ConfigureAwait(false);
        using var cancellation = new CancellationTokenSource();
        var waiting = mutationLock.EnterAsync(cancellation.Token);

        await cancellation.CancelAsync().ConfigureAwait(false);
        await Assert.ThatAsync(() => WithinGuard(waiting), Throws.InstanceOf<OperationCanceledException>())
            .ConfigureAwait(false);

        held.Dispose();
        var next = mutationLock.EnterAsync(CancellationToken.None);

        Assert.That(next.IsCompleted, Is.True);
        (await next.ConfigureAwait(false)).Dispose();
    }

    private static Task<SemaphoreSlimHandle> WithinGuard(ValueTask<SemaphoreSlimHandle> entering) =>
        entering.AsTask().WaitAsync(_hangGuard);
}
