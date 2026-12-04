namespace TransmissionManager.Api.Services.Concurrency;

/// <summary>
/// Orders this process's writes to the catalog and to Transmission, whose RPC cannot make a write
/// conditional on anything the catalog holds.
/// </summary>
/// <remarks>
/// Every such write holds it, and an operation whose writes span both systems holds it once across
/// all of them, re-reading inside it the row it acts on. Torrent sources, <c>torrent-get</c> and any
/// other read that decides nothing irreversible stay outside, so that it is held only for a few
/// round trips. It is not reentrant, must never be entered inside a database transaction, and
/// orders the operations of one process only. Each <c>Dispose</c> of the returned handle, or of a
/// copy of it, releases the lock, so exactly one <c>Dispose</c> must run per entry.
/// </remarks>
internal interface ITorrentMutationLock
{
    ValueTask<SemaphoreSlimHandle> EnterAsync(CancellationToken cancellationToken);
}
