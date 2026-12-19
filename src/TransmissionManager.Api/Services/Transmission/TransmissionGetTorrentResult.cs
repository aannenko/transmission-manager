namespace TransmissionManager.Api.Services.Transmission;

internal enum TransmissionGetTorrentResult
{
    /// <summary>
    /// Transmission holds the torrent.
    /// </summary>
    Found,

    /// <summary>
    /// Transmission answered without the torrent.
    /// </summary>
    NotFound,

    /// <summary>
    /// The request to Transmission failed, or Transmission reported an error.
    /// </summary>
    RequestFailed,

    /// <summary>
    /// Transmission answered with more than one torrent, or with one that is not named by a valid hash or
    /// is not the requested torrent.
    /// </summary>
    UnexpectedResponse,
}
