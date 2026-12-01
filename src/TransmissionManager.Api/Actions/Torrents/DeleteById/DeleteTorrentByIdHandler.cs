using TransmissionManager.Api.Common.Constants;
using TransmissionManager.Api.Common.Dto.Torrents;
using TransmissionManager.Api.Services.Concurrency;
using TransmissionManager.Api.Services.Scheduling;
using TransmissionManager.Api.Services.Transmission;
using TransmissionManager.Database.Dto;
using TransmissionManager.Database.Services;
using RemoveTorrentResult = TransmissionManager.Api.Services.Transmission.TransmissionRemoveTorrentResult;
using Result = TransmissionManager.Api.Actions.Torrents.DeleteById.DeleteTorrentByIdResult;

namespace TransmissionManager.Api.Actions.Torrents.DeleteById;

internal sealed class DeleteTorrentByIdHandler(
    TransmissionClientWrapper transmissionService,
    TorrentService torrentService,
    TorrentSchedulerService scheduler,
    ITorrentMutationLock mutationLock)
{
    public async Task<DeleteTorrentByIdOutcome> TryDeleteTorrentByIdAsync(
        long id,
        long version,
        DeleteTorrentByIdType deleteType,
        CancellationToken cancellationToken)
    {
        DeleteTorrentByIdOutcome outcome;
        using (var lease = await mutationLock.EnterAsync(cancellationToken).ConfigureAwait(false))
        {
            outcome = await TryDeleteAsync(lease, id, version, deleteType, cancellationToken).ConfigureAwait(false);
        }

        if (outcome.Result is Result.Deleted)
            _ = scheduler.TryUnscheduleTorrentRefresh(id);

        return outcome;
    }

    private async Task<DeleteTorrentByIdOutcome> TryDeleteAsync(
        TorrentMutationLease lease,
        long id,
        long version,
        DeleteTorrentByIdType deleteType,
        CancellationToken cancellationToken)
    {
        if (deleteType is DeleteTorrentByIdType.Local)
            return await RemoveLocal(id, version, cancellationToken).ConfigureAwait(false);

        var torrent = await torrentService.FindOneByIdAsync(id, cancellationToken).ConfigureAwait(false);
        if (torrent is null)
            return OnNotFound();

        if (torrent.Version != version)
            return OnConflict(torrent.Version);

        var deleteData = deleteType is DeleteTorrentByIdType.LocalAndTransmissionAndData;
        var (trmRemoveResult, trmRemoveError) = await transmissionService
            .RemoveTorrentAsync(lease, torrent.HashString, deleteData, cancellationToken)
            .ConfigureAwait(false);

        if (trmRemoveResult is not RemoveTorrentResult.Removed)
            return OnDependencyFailed(trmRemoveError!);

        return await RemoveLocal(id, version, cancellationToken).ConfigureAwait(false);
    }

    private async Task<DeleteTorrentByIdOutcome> RemoveLocal(long id, long version, CancellationToken cancellationToken)
    {
        var result = await torrentService.DeleteOneAsync(id, version, cancellationToken).ConfigureAwait(false);
        return result.Result switch
        {
            TorrentMutationResult.Success => OnRemoved(),
            TorrentMutationResult.NotFound => OnNotFound(),
            TorrentMutationResult.VersionConflict => OnConflict(result.CurrentVersion!.Value),
            _ => throw new InvalidOperationException($"Unexpected {nameof(TorrentMutationResult)}: {result}")
        };
    }

    private static DeleteTorrentByIdOutcome OnRemoved() => new(Result.Deleted, null, []);

    private static DeleteTorrentByIdOutcome OnNotFound() =>
        new(Result.NotFound, null, [new(ProblemDetailsKeys.Id, [EndpointMessages.NoSuchTorrent])]);

    private static DeleteTorrentByIdOutcome OnConflict(long version) =>
        new(Result.VersionConflict,
            version,
            [new(ProblemDetailsKeys.Version, [EndpointMessages.TorrentModifiedConflict])]);

    private static DeleteTorrentByIdOutcome OnDependencyFailed(string message) =>
        new(Result.DependencyFailed, null, [new(ProblemDetailsKeys.Transmission, [message])]);
}
