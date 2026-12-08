using TransmissionManager.Api.Common.Constants;
using TransmissionManager.Api.Common.Dto.Torrents;
using TransmissionManager.Api.Common.Dto.Transmission;
using TransmissionManager.Api.Services.Background;
using TransmissionManager.Api.Services.Concurrency;
using TransmissionManager.Api.Services.Transmission;
using TransmissionManager.Database.Dto;
using TransmissionManager.Database.Models;
using TransmissionManager.Database.Services;
using GetTorrentResult = TransmissionManager.Api.Services.Transmission.TransmissionGetTorrentResult;
using Outcome = TransmissionManager.Api.Actions.Torrents.RefreshById.RefreshTorrentByIdOutcome;
using Result = TransmissionManager.Api.Actions.Torrents.RefreshById.RefreshTorrentByIdResult;

namespace TransmissionManager.Api.Actions.Torrents.RefreshById;

internal sealed class RefreshTorrentByIdHandler(
    IServiceProvider serviceProvider,
    TransmissionClientWrapper transmissionService,
    TorrentService torrentService,
    BackgroundTorrentUpdateService backgroundUpdateService,
    ITorrentMutationLock mutationLock)
    : IRefreshTorrentByIdHandler
{
    public async Task<Outcome> RefreshTorrentByIdAsync(long id, CancellationToken cancellationToken)
    {
        var torrent = await torrentService.FindOneByIdAsync(id, cancellationToken).ConfigureAwait(false);
        if (torrent is null)
            return OnNotFoundLocally();

        var (trmGetResult, _, trmGetError) = await transmissionService
            .GetTorrentAsync(torrent.HashString, cancellationToken)
            .ConfigureAwait(false);

        if (trmGetResult is not GetTorrentResult.Found)
        {
            return trmGetResult is GetTorrentResult.NotFound
                ? OnNotFoundInTransmission(trmGetError!)
                : OnDependencyFailed(ProblemDetailsKeys.Transmission, trmGetError!);
        }

        var (searchResult, magnetUri, getMagnetError) = await serviceProvider
            .FindMagnetUriAsync(
                new(torrent.SourceUri),
                torrent.SourceKind,
                torrent.MagnetRegexPattern,
                torrent.JsonValueFormat,
                cancellationToken)
            .ConfigureAwait(false);

        if (magnetUri is null)
        {
            return searchResult.IsUnprocessableSource()
                ? OnInvalidConfiguration(getMagnetError!)
                : OnDependencyFailed(ProblemDetailsKeys.TorrentSource, getMagnetError!);
        }

        using var handle = await mutationLock.EnterAsync(cancellationToken).ConfigureAwait(false);

        var current = await torrentService.FindOneByIdAsync(id, cancellationToken).ConfigureAwait(false);
        if (current is null)
            return OnRemoved(null);

        if (HasNewTargetOrSource(torrent, current))
            return OnConflict(null, current.Version);

        torrent = current;

        var (addResult, transmissionTorrent, addError) = await transmissionService
            .AddTorrentUsingMagnetAsync(magnetUri, torrent.DownloadDir, cancellationToken)
            .ConfigureAwait(false);

        if (transmissionTorrent is null)
            return OnDependencyFailed(ProblemDetailsKeys.Transmission, addError!);

        var transmissionResult = addResult.ToTransmissionAddResult();

        // Transmission resolves a hash in either case, so a case-only difference must not repoint: the
        // removal below would then take the torrent the row had just been repointed at.
        if (!string.Equals(transmissionTorrent.HashString, torrent.HashString, StringComparison.OrdinalIgnoreCase))
        {
            var torrentName = GetTorrentUpdatedName(
                torrent.Name,
                transmissionTorrent.Name,
                transmissionTorrent.HashString,
                out var isNameBackgroundUpdateRequired);

            var torrentUpdateDto = transmissionTorrent.ToTorrentUpdateDto(DateTime.UtcNow, torrentName);
            var (updateResult, currentVersion) = await torrentService
                .UpdateOneAsync(torrent.Id, torrent.Version, torrentUpdateDto, cancellationToken)
                .ConfigureAwait(false);

            switch (updateResult)
            {
                case TorrentMutationResult.Success:
                    break;
                case TorrentMutationResult.NotFound:
                    return OnRemoved(transmissionResult);
                case TorrentMutationResult.VersionConflict:
                    return OnConflict(transmissionResult, currentVersion!.Value);
                case TorrentMutationResult.NotUnique:
                    return OnExists(transmissionResult);
                default:
                    throw new InvalidOperationException(
                        $"Unexpected {nameof(TorrentMutationResult)}: {updateResult}");
            }

            // Remove the old Transmission torrent only after the local row points at the new hash.
            var removeError = (await transmissionService
                .RemoveTorrentAsync(torrent.HashString, false, cancellationToken)
                .ConfigureAwait(false)).Error;

            torrent.HashString = torrentUpdateDto.HashString!;
            torrent.RefreshDate = torrentUpdateDto.RefreshDate!.Value;
            torrent.Name = torrentName ?? torrent.Name;
            torrent.Version = currentVersion!.Value;

            if (isNameBackgroundUpdateRequired)
            {
                _ = backgroundUpdateService.UpdateTorrentNameAsync(
                    id,
                    transmissionTorrent.HashString,
                    torrent.Name,
                    torrent.Version);
            }

            return OnRefreshed(torrent.ToDto(), transmissionResult, removeError);
        }
        else if (torrent.Name == torrent.HashString)
        {
            _ = backgroundUpdateService.UpdateTorrentNameAsync(
                id,
                torrent.HashString,
                torrent.Name,
                torrent.Version);
        }

        return OnRefreshed(torrent.ToDto(), transmissionResult);
    }

    private static Outcome OnRefreshed(
        TorrentDto torrent,
        TransmissionAddResult? transmissionResult,
        string? warning = null) =>
        new(Result.Refreshed, torrent, transmissionResult, warning, []);

    private static Outcome OnNotFoundLocally() =>
        new(Result.NotFoundLocally, null, null, null, [new(ProblemDetailsKeys.Id, [EndpointMessages.NoSuchTorrent])]);

    private static Outcome OnNotFoundInTransmission(string message) =>
        new(Result.NotFoundInTransmission, null, null, null, [new(ProblemDetailsKeys.Transmission, [message])]);

    private static Outcome OnDependencyFailed(string key, string message) =>
        new(Result.DependencyFailed, null, null, null, [new(key, [message])]);

    private static Outcome OnInvalidConfiguration(string message) =>
        new(Result.InvalidConfiguration, null, null, null, [new(ProblemDetailsKeys.TorrentSource, [message])]);

    private static Outcome OnRemoved(TransmissionAddResult? transmissionResult)
    {
        return new(
            Result.Removed,
            null,
            transmissionResult,
            null,
            [new(ProblemDetailsKeys.Id, [EndpointMessages.TorrentRemovedConflict])]);
    }

    /// <remarks>
    /// The refreshed magnet is already in Transmission and the previous torrent has <b>not</b> been
    /// removed, because another row already holds the new hash. The partial outcome is surfaced as
    /// it is for the user to resolve; the two systems are independent, so nothing compensates.
    /// </remarks>
    private static Outcome OnExists(TransmissionAddResult? transmissionResult)
    {
        return new(
            Result.Exists,
            null,
            transmissionResult,
            null,
            [new(ProblemDetailsKeys.Torrent, [EndpointMessages.TorrentAlreadyExists])]);
    }

    private static Outcome OnConflict(TransmissionAddResult? transmissionResult, long currentVersion)
    {
        return new(
            Result.VersionConflict,
            null,
            transmissionResult,
            null,
            [new(ProblemDetailsKeys.Version, [EndpointMessages.TorrentModifiedConflict])],
            currentVersion);
    }

    private static string? GetTorrentUpdatedName(
        string oldName,
        string newTransmissionName,
        string newTransmissionHashString,
        out bool isBackgroundUpdateRequired)
    {
        if (newTransmissionName == newTransmissionHashString)
        {
            isBackgroundUpdateRequired = true;
            return null; // keep the old name for now, update in the background
        }

        if (string.IsNullOrWhiteSpace(newTransmissionName) || newTransmissionName == oldName)
        {
            isBackgroundUpdateRequired = false;
            return null; // no update required
        }

        isBackgroundUpdateRequired = false;
        return newTransmissionName;
    }

    /// <remarks>
    /// Compares what the lookup and the source fetch read, and the refresh date, which every repoint
    /// rewrites: a change to any of these may have invalidated what was read before the lock, while
    /// a change to the name, the schedule or the download directory cannot have.
    /// </remarks>
    private static bool HasNewTargetOrSource(Torrent read, Torrent current)
    {
        return current.HashString != read.HashString
            || current.RefreshDate != read.RefreshDate
            || current.SourceUri != read.SourceUri
            || current.SourceKind != read.SourceKind
            || current.MagnetRegexPattern != read.MagnetRegexPattern
            || current.JsonValueFormat != read.JsonValueFormat;
    }
}
