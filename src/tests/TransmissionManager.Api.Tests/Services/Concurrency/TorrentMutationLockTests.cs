using TransmissionManager.Api.Services.Concurrency;

namespace TransmissionManager.Api.Tests.Services.Concurrency;

[Parallelizable(ParallelScope.All)]
internal sealed class TorrentMutationLockTests
{
    private static readonly TimeSpan _hangGuard = TimeSpan.FromSeconds(10);

    [Test]
    public async Task Dispose_WhenTheLeaseDoesNotHoldTheLock_LeavesItHeld()
    {
        var mutationLock = new TorrentMutationLock();
        var released = await mutationLock.EnterAsync(CancellationToken.None).ConfigureAwait(false);
        released.Dispose();
        using var held = await WithinGuard(mutationLock.EnterAsync(CancellationToken.None)).ConfigureAwait(false);

        released.Dispose();
        new TorrentMutationLease(mutationLock).Dispose();
        var next = mutationLock.EnterAsync(CancellationToken.None);

        Assert.That(next.IsCompleted, Is.False);

        held.Dispose();
        (await WithinGuard(next).ConfigureAwait(false)).Dispose();
    }

    [Test]
    public async Task ThrowIfReleased_WhenTheLeaseDoesNotHoldTheLock_Throws()
    {
        var mutationLock = new TorrentMutationLock();
        var released = await mutationLock.EnterAsync(CancellationToken.None).ConfigureAwait(false);
        released.Dispose();
        using var held = await WithinGuard(mutationLock.EnterAsync(CancellationToken.None)).ConfigureAwait(false);
        using var forged = new TorrentMutationLease(mutationLock);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(held.ThrowIfReleased, Throws.Nothing);
            Assert.That(released.ThrowIfReleased, Throws.TypeOf<ObjectDisposedException>());
            Assert.That(forged.ThrowIfReleased, Throws.TypeOf<ObjectDisposedException>());
        }
    }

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

    private static Task<TorrentMutationLease> WithinGuard(ValueTask<TorrentMutationLease> entering) =>
        entering.AsTask().WaitAsync(_hangGuard);
}
