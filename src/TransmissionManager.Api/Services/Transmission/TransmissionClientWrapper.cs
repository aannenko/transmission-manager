using System.Buffers;
using System.Text;
using TransmissionManager.Transmission.Services;
using AddResponseItem = TransmissionManager.Transmission.Dto.TransmissionTorrentAddResponseItem;
using GetResponseItem = TransmissionManager.Transmission.Dto.TransmissionTorrentGetResponseItem;
using AddResult = TransmissionManager.Api.Services.Transmission.TransmissionAddTorrentResult;
using GetResult = TransmissionManager.Api.Services.Transmission.TransmissionGetTorrentResult;
using RemoveResult = TransmissionManager.Api.Services.Transmission.TransmissionRemoveTorrentResult;

namespace TransmissionManager.Api.Services.Transmission;

/// <remarks>
/// Every hash it hands out is 40 hex digits as Transmission wrote them. A lookup's answer names the
/// requested torrent whenever the request reads as such a hash; the answer to any other request, and an
/// add answer, is taken as Transmission gives it.
/// </remarks>
internal sealed class TransmissionClientWrapper(TransmissionClient transmissionClient)
{
    private const int _hashStringLength = 40;

    private const string _addUnexpectedResponseError =
        "Could not add a torrent to Transmission: its response holds neither torrent-added nor torrent-duplicate.";

    private const string _addAmbiguousResponseError =
        "Could not add a torrent to Transmission: its response holds both torrent-added and torrent-duplicate.";

    private const string _addInvalidHashError =
        "Could not add a torrent to Transmission: its response names the torrent without a valid hash.";

    // What C's isspace accepts, which Transmission trims off a requested hash.
    private const string _requestWhitespace = " \t\n\v\f\r";

    private static readonly SearchValues<char> _hexDigits = SearchValues.Create("0123456789ABCDEFabcdef");

    private static readonly CompositeFormat _addRequestFailedError =
        CompositeFormat.Parse("Could not add a torrent to Transmission. {0}");

    private static readonly CompositeFormat _getNotFoundError =
        CompositeFormat.Parse("Could not get a torrent with hash '{0}' from Transmission.");

    private static readonly CompositeFormat _getUnexpectedResponseError =
        CompositeFormat.Parse(
            "Could not get a torrent with hash '{0}' from Transmission: " +
            "its response does not name exactly that torrent by a valid hash.");

    private static readonly CompositeFormat _getRequestFailedError =
        CompositeFormat.Parse("Could not get a torrent with hash '{0}' from Transmission. {1}");

    private static readonly CompositeFormat _removeRequestFailedError =
        CompositeFormat.Parse("Could not remove a torrent with hash '{0}' from Transmission. {1}");

    public async Task<TransmissionAddTorrentOutcome> AddTorrentUsingMagnetAsync(
        Uri magnetUri,
        string downloadDir,
        CancellationToken cancellationToken)
    {
        try
        {
            var transmissionResponse = await transmissionClient
                .AddTorrentUsingMagnetUriAsync(magnetUri, downloadDir, cancellationToken)
                .ConfigureAwait(false);

            TransmissionAddTorrentOutcome outcome = transmissionResponse.Arguments switch
            {
                { TorrentAdded: not null, TorrentDuplicate: not null } =>
                    new(AddResult.UnexpectedResponse, null, _addAmbiguousResponseError),
                { TorrentAdded: not null } =>
                    new(AddResult.Added, transmissionResponse.Arguments.TorrentAdded, null),
                { TorrentDuplicate: not null } =>
                    new(AddResult.Duplicate, transmissionResponse.Arguments.TorrentDuplicate, null),
                _ => new(AddResult.UnexpectedResponse, null, _addUnexpectedResponseError)
            };

            return outcome.Torrent is { } torrent && !IsHashString(torrent.HashString)
                ? new(AddResult.UnexpectedResponse, null, _addInvalidHashError)
                : outcome;
        }
        catch (HttpRequestException e)
        {
            return new(AddResult.RequestFailed, null, string.Format(null, _addRequestFailedError, e.Message));
        }
    }

    public async Task<TransmissionGetTorrentOutcome> GetTorrentAsync(
        string hashString,
        CancellationToken cancellationToken)
    {
        try
        {
            var transmissionResponse = await transmissionClient
                .GetTorrentsAsync([hashString], cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            return transmissionResponse?.Arguments?.Torrents switch
            {
                null or [] =>
                    new(GetResult.NotFound, null, string.Format(null, _getNotFoundError, hashString)),
                [{ } torrent] when NamesRequestedTorrent(hashString, torrent.HashString) =>
                    new(GetResult.Found, torrent, null),
                _ => new(
                    GetResult.UnexpectedResponse,
                    null,
                    string.Format(null, _getUnexpectedResponseError, hashString)),
            };
        }
        catch (HttpRequestException e)
        {
            return new(
                GetResult.RequestFailed,
                null,
                string.Format(null, _getRequestFailedError, hashString, e.Message));
        }
    }

    public async Task<TransmissionRemoveTorrentOutcome> RemoveTorrentAsync(
        string hashString,
        bool deleteData,
        CancellationToken cancellationToken)
    {
        try
        {
            _ = await transmissionClient
                .RemoveTorrentsAsync([hashString], deleteData, cancellationToken)
                .ConfigureAwait(false);

            return new(RemoveResult.Removed, null);
        }
        catch (HttpRequestException e)
        {
            return new(
                RemoveResult.RequestFailed,
                string.Format(null, _removeRequestFailedError, hashString, e.Message));
        }
    }

    /// <remarks>
    /// Both torrents must be ones this wrapper returned, whose hashes it has checked.
    /// </remarks>
    public static bool IsSameTorrent(GetResponseItem found, AddResponseItem added) =>
        string.Equals(found.HashString, added.HashString, StringComparison.OrdinalIgnoreCase);

    private static bool IsHashString(ReadOnlySpan<char> hashString) =>
        hashString.Length == _hashStringLength && !hashString.ContainsAnyExcept(_hexDigits);

    /// <remarks>
    /// Transmission reads a requested hash in either case and with surrounding whitespace. A request it
    /// resolves some other way, such as a magnet link, cannot be checked here, so its answer is taken as is.
    /// </remarks>
    private static bool NamesRequestedTorrent(string requested, string? answered)
    {
        if (answered is null || !IsHashString(answered))
            return false;

        var readable = requested.AsSpan().Trim(_requestWhitespace);
        return !IsHashString(readable) || readable.Equals(answered, StringComparison.OrdinalIgnoreCase);
    }
}
