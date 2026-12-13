using System.Buffers;
using System.Text;
using TransmissionManager.Transmission.Services;

namespace TransmissionManager.Api.Services.Transmission;

/// <remarks>
/// Every hash it hands out names its torrent in the one form Transmission writes, 40 lowercase hex
/// digits, and a torrent it reports from a lookup is the torrent requested: an answer it cannot vouch for
/// is an unexpected response. Callers can therefore compare its hashes ordinally and act on them.
/// </remarks>
internal sealed class TransmissionClientWrapper(TransmissionClient transmissionClient)
{
    private const int _hashStringLength = 40;

    private const string _addUnexpectedResponseError =
        "Could not add a torrent to Transmission: its response holds neither torrent-added nor torrent-duplicate.";

    private const string _addInvalidHashError =
        "Could not add a torrent to Transmission: its response names the torrent without a valid hash.";

    // What C's isspace accepts, which Transmission trims off a requested hash.
    private const string _requestWhitespace = " \t\n\v\f\r";

    private static readonly SearchValues<char> _hexDigits = SearchValues.Create("0123456789ABCDEFabcdef");

    private static readonly SearchValues<char> _lowercaseHexDigits = SearchValues.Create("0123456789abcdef");

    private static readonly CompositeFormat _addRequestFailedError =
        CompositeFormat.Parse("Could not add a torrent to Transmission. {0}");

    private static readonly CompositeFormat _getNotFoundError =
        CompositeFormat.Parse("Could not get a torrent with hash '{0}' from Transmission.");

    private static readonly CompositeFormat _getUnexpectedResponseError =
        CompositeFormat.Parse(
            "Could not get a torrent with hash '{0}' from Transmission: its response does not name exactly that torrent by a valid hash.");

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
                { TorrentAdded: not null } =>
                    new(TransmissionAddTorrentResult.Added, transmissionResponse.Arguments.TorrentAdded, null),
                { TorrentDuplicate: not null } =>
                    new(TransmissionAddTorrentResult.Duplicate, transmissionResponse.Arguments.TorrentDuplicate, null),
                _ => new(TransmissionAddTorrentResult.UnexpectedResponse, null, _addUnexpectedResponseError)
            };

            return outcome.Torrent is { } torrent && !IsWrittenHashString(torrent.HashString)
                ? new(TransmissionAddTorrentResult.UnexpectedResponse, null, _addInvalidHashError)
                : outcome;
        }
        catch (HttpRequestException e)
        {
            return new(
                TransmissionAddTorrentResult.RequestFailed,
                null,
                string.Format(null, _addRequestFailedError, e.Message));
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
                    new(TransmissionGetTorrentResult.NotFound, null, string.Format(null, _getNotFoundError, hashString)),
                [{ } torrent] when NamesRequestedTorrent(hashString, torrent.HashString) =>
                    new(TransmissionGetTorrentResult.Found, torrent, null),
                _ => new(
                    TransmissionGetTorrentResult.UnexpectedResponse,
                    null,
                    string.Format(null, _getUnexpectedResponseError, hashString)),
            };
        }
        catch (HttpRequestException e)
        {
            return new(
                TransmissionGetTorrentResult.RequestFailed,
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

            return new(TransmissionRemoveTorrentResult.Removed, null);
        }
        catch (HttpRequestException e)
        {
            return new(
                TransmissionRemoveTorrentResult.RequestFailed,
                string.Format(null, _removeRequestFailedError, hashString, e.Message));
        }
    }

    private static bool IsWrittenHashString(string? hashString) =>
        hashString is { Length: _hashStringLength } && !hashString.AsSpan().ContainsAnyExcept(_lowercaseHexDigits);

    /// <remarks>
    /// Transmission reads a requested hash in either case and with surrounding whitespace. A request it
    /// resolves some other way, such as a magnet link, cannot be checked here, so its answer is taken as is.
    /// </remarks>
    private static bool NamesRequestedTorrent(string requested, string? answered)
    {
        if (!IsWrittenHashString(answered))
            return false;

        var readable = requested.AsSpan().Trim(_requestWhitespace);
        return readable.Length != _hashStringLength
            || readable.ContainsAnyExcept(_hexDigits)
            || readable.Equals(answered, StringComparison.OrdinalIgnoreCase);
    }
}
