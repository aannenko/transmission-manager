namespace TransmissionManager.Api.Services.Concurrency;

/// <remarks>
/// Valid only while its lock still records it as the holder, so a lease that was released, or made
/// without entering its lock, can neither pass <see cref="ThrowIfReleased"/> nor release the lock.
/// Use it only for calls awaited inside the <c>using</c> that took it.
/// </remarks>
internal sealed class TorrentMutationLease(TorrentMutationLock owner) : IDisposable
{
    public void ThrowIfReleased() => ObjectDisposedException.ThrowIf(!owner.IsHeldBy(this), this);

    public void Dispose() => owner.Release(this);
}
