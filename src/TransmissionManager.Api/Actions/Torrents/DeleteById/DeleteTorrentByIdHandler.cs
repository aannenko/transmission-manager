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
        TorrentMutationOutcome result;
        using (await mutationLock.EnterAsync(cancellationToken).ConfigureAwait(false))
        {
            if (deleteType is not DeleteTorrentByIdType.Local)
            {
                var torrent = await torrentService.FindOneByIdAsync(id, cancellationToken).ConfigureAwait(false);
                if (torrent is null)
                    return OnNotFound();

                if (torrent.Version != version)
                    return OnConflict(torrent.Version);

                var deleteData = deleteType is DeleteTorrentByIdType.LocalAndTransmissionAndData;
                var (trmRemoveResult, trmRemoveError) = await transmissionService
                    .RemoveTorrentAsync(torrent.HashString, deleteData, cancellationToken)
                    .ConfigureAwait(false);

                if (trmRemoveResult is not RemoveTorrentResult.Removed)
                    return OnDependencyFailed(trmRemoveError!);
            }

            result = await torrentService.DeleteOneAsync(id, version, cancellationToken).ConfigureAwait(false);
        }

        return result.Result switch
        {
            TorrentMutationResult.Success => OnRemoved(id),
            TorrentMutationResult.NotFound => OnNotFound(),
            TorrentMutationResult.VersionConflict => OnConflict(result.CurrentVersion!.Value),
            _ => throw new InvalidOperationException($"Unexpected {nameof(TorrentMutationResult)}: {result}")
        };
    }

    private DeleteTorrentByIdOutcome OnRemoved(long id)
    {
        _ = scheduler.TryUnscheduleTorrentRefresh(id);
        return new(Result.Deleted, null, []);
    }

    private static DeleteTorrentByIdOutcome OnNotFound() =>
        new(Result.NotFound, null, [new(ProblemDetailsKeys.Id, [EndpointMessages.NoSuchTorrent])]);

    private static DeleteTorrentByIdOutcome OnConflict(long version) =>
        new(Result.VersionConflict,
            version,
            [new(ProblemDetailsKeys.Version, [EndpointMessages.TorrentModifiedConflict])]);

    private static DeleteTorrentByIdOutcome OnDependencyFailed(string message) =>
        new(Result.DependencyFailed, null, [new(ProblemDetailsKeys.Transmission, [message])]);
}
