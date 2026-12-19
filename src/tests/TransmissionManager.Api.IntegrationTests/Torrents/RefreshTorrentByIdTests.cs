using Microsoft.AspNetCore.Http;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using TransmissionManager.Api.Common.Constants;
using TransmissionManager.Api.Common.Dto.Torrents;
using TransmissionManager.Api.Common.Dto.Transmission;
using TransmissionManager.Api.IntegrationTests.Helpers;
using TransmissionManager.BaseTests.HttpClient;
using TransmissionManager.Database.Dto;
using TransmissionManager.Database.Models;
using TransmissionManager.Database.Services;
using DbSourceKind = TransmissionManager.Database.Dto.TorrentSourceKind;

namespace TransmissionManager.Api.IntegrationTests.Torrents;

[Parallelizable(ParallelScope.Self)]
internal sealed class RefreshTorrentByIdTests
{
    private const string OutdatedTorrentUpdatedHashString = "9ebc251e08fb1aecb7b24d26385341875473919a";

    private const string CleanupWarningTorrentHashString = "4f0334f9eac58c76d128cdb4ba7a62c269e98559";
    private const string CleanupWarningTorrentUpdatedHashString = "3a81aaa70e75439d332c146abde899e546356be2";
    private const string CleanupWarningTorrentName = "TV Show 4";
    private const string CleanupWarningTorrentUpdatedName = "TV Show 4 Updated";
    private const string CleanupWarningTorrentWebPageAddress = "https://torrentTracker.com/forum/viewtopic.php?t=1234570";
    private const string CleanupWarningTorrentDownloadDir = "/tvshows";

    private const string NoMagnetTorrentHashString = "7c9e6679742d4f3e9a1b0c5d8e2f4a6b3d5c7e91";
    private const string NoMagnetTorrentName = "TV Show 5";
    private const string NoMagnetTorrentDownloadDir = "/tvshows";

    private const string UnreadableSourceTorrentHashString = "2b8f4d6a0c1e3579bd8f2a4c6e0b1d3f5a7c9e02";
    private const string UnreadableSourceTorrentName = "TV Show 6";
    private const string UnreadableSourceTorrentDownloadDir = "/tvshows";

    private const string TransmissionRefusedTorrentHashString = "8e0a2c4f6b1d3579ace13579bdf02468ace13579";
    private const string TransmissionRefusedTorrentName = "TV Show 7";
    private const string TransmissionRefusedTorrentDownloadDir = "/tvshows";

    private const string LookupFailedTorrentHashString = "c4e6a8b0d2f4c6e8a0b2d4f6a8c0e2b4d6f8a0c2";
    private const string LookupFailedTorrentName = "TV Show 8";
    private const string LookupFailedTorrentWebPageAddress = "https://torrentTracker.com/forum/viewtopic.php?t=1234576";
    private const string LookupFailedTorrentDownloadDir = "/tvshows";

    private const string TransmissionErrorTorrentHashString = "e1f3a5c7b9d1e3f5a7c9b1d3e5f7a9c1b3d5e7f9";
    private const string TransmissionErrorTorrentName = "TV Show 9";
    private const string TransmissionErrorTorrentDownloadDir = "/tvshows";

    private const string RepointingDuplicateTorrentHashString = "6d1f3b5a7c9e0b2d4f6a8c0e1b3d5f7a9c2e4b60";
    private const string RepointingDuplicateTorrentUpdatedHashString = "b7e9d1c3a5f70b9d2e4c6a8f0d1b3e5c7a9f2d48";
    private const string RepointingDuplicateTorrentName = "TV Show 10";
    private const string RepointingDuplicateTorrentUpdatedName = "TV Show 10 Updated";
    private const string RepointingDuplicateTorrentDownloadDir = "/tvshows";

    private const string ReAddedTorrentHashString = "f2a4c6e8b0d1f3a5c7e9b1d3f5a7c9e0b2d4f6a8";
    private const string ReAddedTorrentName = "TV Show 11";
    private const string ReAddedTorrentDownloadDir = "/tvshows";

    private const string CaseOnlyDuplicateTorrentHashString = "0c2e4a6b8d1f3c5e7a9b0d2f4a6c8e1b3d5f7a90";
    private const string CaseOnlyDuplicateTorrentName = "TV Show 12";
    private const string CaseOnlyDuplicateTorrentDownloadDir = "/tvshows";

    private const string PaddedHashTorrentHashString = "5e7a9c1b3d5f7a9c2e4b6d8f0a1c3e5b7d9f1a3c";
    private const string PaddedHashTorrentStoredHashString = PaddedHashTorrentHashString + " ";
    private const string PaddedHashTorrentName = "TV Show 13";
    private const string PaddedHashTorrentDownloadDir = "/tvshows";

    private const string PaddedRepointTorrentHashString = "8b0d2f4a6c8e1b3d5f7a9c0e2b4d6f8a1c3e5b70";
    private const string PaddedRepointTorrentStoredHashString = PaddedRepointTorrentHashString + " ";
    private const string PaddedRepointTorrentUpdatedHashString = "c1e3a5b7d9f0c2e4a6b8d1f3a5c7e9b0d2f4a6c8";
    private const string PaddedRepointTorrentName = "TV Show 14";
    private const string PaddedRepointTorrentUpdatedName = "TV Show 14 Updated";
    private const string PaddedRepointTorrentDownloadDir = "/tvshows";

    private const string MisnamedLookupTorrentHashString = "d4f6a8c0e2b4d6f8a1c3e5b7d9f0a2c4e6b8d1f3";
    private const string MisnamedLookupTorrentAnsweredHashString = "e7b9d1f3a5c7e9b0d2f4a6c8e1b3d5f7a9c0e2b4";
    private const string MisnamedLookupTorrentName = "TV Show 15";
    private const string MisnamedLookupTorrentWebPageAddress = "https://torrentTracker.com/forum/viewtopic.php?t=1234582";
    private const string MisnamedLookupTorrentDownloadDir = "/tvshows";

    private static readonly DateTime _noMagnetTorrentRefreshDate =
        new(2021, 8, 3, 12, 34, 56, 789, DateTimeKind.Utc);

    private static readonly DateTime _cleanupWarningTorrentRefreshDate =
        new(2021, 9, 4, 13, 45, 57, 888, DateTimeKind.Utc);

    private static readonly string _caseOnlyDuplicateTorrentStoredHashString =
        CaseOnlyDuplicateTorrentHashString.ToUpperInvariant();

    private static readonly Torrent[] _initialTorrents =
    [
        .. TestData.Database.CreateInitialTorrents(),
        new()
        {
            Id = default,
            HashString = CleanupWarningTorrentHashString,
            Name = CleanupWarningTorrentName,
            SourceUri = CleanupWarningTorrentWebPageAddress,
            SourceKind = DbSourceKind.WebPage,
            DownloadDir = CleanupWarningTorrentDownloadDir,
            RefreshDate = _cleanupWarningTorrentRefreshDate,
            Version = 1,
        },
        new()
        {
            Id = default,
            HashString = NoMagnetTorrentHashString,
            Name = NoMagnetTorrentName,
            SourceUri = TestData.WebPages.NoMagnetPageAddress,
            SourceKind = DbSourceKind.WebPage,
            DownloadDir = NoMagnetTorrentDownloadDir,
            RefreshDate = _noMagnetTorrentRefreshDate,
            Version = 1,
        },
        new()
        {
            Id = default,
            HashString = UnreadableSourceTorrentHashString,
            Name = UnreadableSourceTorrentName,
            SourceUri = TestData.WebPages.RemovedPageAddress,
            SourceKind = DbSourceKind.WebPage,
            DownloadDir = UnreadableSourceTorrentDownloadDir,
            RefreshDate = _noMagnetTorrentRefreshDate,
            Version = 1,
        },
        new()
        {
            Id = default,
            HashString = TransmissionRefusedTorrentHashString,
            Name = TransmissionRefusedTorrentName,
            SourceUri = TestData.WebPages.TransmissionRefusedPageAddress,
            SourceKind = DbSourceKind.WebPage,
            DownloadDir = TransmissionRefusedTorrentDownloadDir,
            RefreshDate = _noMagnetTorrentRefreshDate,
            Version = 1,
        },
        new()
        {
            Id = default,
            HashString = LookupFailedTorrentHashString,
            Name = LookupFailedTorrentName,
            SourceUri = LookupFailedTorrentWebPageAddress,
            SourceKind = DbSourceKind.WebPage,
            DownloadDir = LookupFailedTorrentDownloadDir,
            RefreshDate = _noMagnetTorrentRefreshDate,
            Version = 1,
        },
        new()
        {
            Id = default,
            HashString = TransmissionErrorTorrentHashString,
            Name = TransmissionErrorTorrentName,
            SourceUri = TestData.WebPages.TransmissionErrorPageAddress,
            SourceKind = DbSourceKind.WebPage,
            DownloadDir = TransmissionErrorTorrentDownloadDir,
            RefreshDate = _noMagnetTorrentRefreshDate,
            Version = 1,
        },
        new()
        {
            Id = default,
            HashString = RepointingDuplicateTorrentHashString,
            Name = RepointingDuplicateTorrentName,
            SourceUri = TestData.WebPages.RepointingDuplicatePageAddress,
            SourceKind = DbSourceKind.WebPage,
            DownloadDir = RepointingDuplicateTorrentDownloadDir,
            RefreshDate = _noMagnetTorrentRefreshDate,
            Version = 1,
        },
        new()
        {
            Id = default,
            HashString = ReAddedTorrentHashString,
            Name = ReAddedTorrentName,
            SourceUri = TestData.WebPages.ReAddedPageAddress,
            SourceKind = DbSourceKind.WebPage,
            DownloadDir = ReAddedTorrentDownloadDir,
            RefreshDate = _noMagnetTorrentRefreshDate,
            Version = 1,
        },
        new()
        {
            Id = default,
            HashString = _caseOnlyDuplicateTorrentStoredHashString,
            Name = CaseOnlyDuplicateTorrentName,
            SourceUri = TestData.WebPages.CaseOnlyDuplicatePageAddress,
            SourceKind = DbSourceKind.WebPage,
            DownloadDir = CaseOnlyDuplicateTorrentDownloadDir,
            RefreshDate = _noMagnetTorrentRefreshDate,
            Version = 1,
        },
        new()
        {
            Id = default,
            HashString = PaddedHashTorrentStoredHashString,
            Name = PaddedHashTorrentName,
            SourceUri = TestData.WebPages.PaddedHashPageAddress,
            SourceKind = DbSourceKind.WebPage,
            DownloadDir = PaddedHashTorrentDownloadDir,
            RefreshDate = _noMagnetTorrentRefreshDate,
            Version = 1,
        },
        new()
        {
            Id = default,
            HashString = PaddedRepointTorrentStoredHashString,
            Name = PaddedRepointTorrentName,
            SourceUri = TestData.WebPages.PaddedRepointPageAddress,
            SourceKind = DbSourceKind.WebPage,
            DownloadDir = PaddedRepointTorrentDownloadDir,
            RefreshDate = _noMagnetTorrentRefreshDate,
            Version = 1,
        },
        new()
        {
            Id = default,
            HashString = MisnamedLookupTorrentHashString,
            Name = MisnamedLookupTorrentName,
            SourceUri = MisnamedLookupTorrentWebPageAddress,
            SourceKind = DbSourceKind.WebPage,
            DownloadDir = MisnamedLookupTorrentDownloadDir,
            RefreshDate = _noMagnetTorrentRefreshDate,
            Version = 1,
        },
    ];

    #region Transmission Test Data

    // Common

    private static readonly TestResponse _invalidHeaderResponse = new(
        HttpStatusCode.Conflict,
        TestData.Transmission.ConflictResponseHeaders,
        TestData.Transmission.ConflictResponseBody);

    // Get Duplicate Torrent

    private static readonly string _getDuplicateTorrentRequestBody = string.Format(
        null,
        TestData.Transmission.GetOneTorrentRequestBodyFormat,
        _initialTorrents[0].HashString);

    private static readonly TestRequest _getDuplicateTorrentInvalidHeaderRequest = new(
        HttpMethod.Post,
        TestData.Transmission.ApiUri,
        TestData.Transmission.EmptyRequestHeaders,
        _getDuplicateTorrentRequestBody);

    private static readonly TestRequest _getDuplicateTorrentValidHeaderRequest = new(
        HttpMethod.Post,
        TestData.Transmission.ApiUri,
        TestData.Transmission.FilledRequestHeaders,
        _getDuplicateTorrentRequestBody);

    private static readonly string _getDuplicateTorrentResponseBody = string.Format(
        null,
        TestData.Transmission.GetOneTorrentResponseBodyFormat,
        _initialTorrents[0].DownloadDir,
        _initialTorrents[0].HashString,
        _initialTorrents[0].Name);

    private static readonly TestResponse _getDuplicateTorrentValidHeaderResponse = new(
        HttpStatusCode.OK,
        TestData.Transmission.DefaultResponseHeaders,
        _getDuplicateTorrentResponseBody);

    // Add Duplicate Torrent

    private static readonly string _addDuplicateTorrentRequestBody = string.Format(
        null,
        TestData.Transmission.AddTorrentRequestBodyFormat,
        TestData.WebPages.FirstPageMagnetExisting,
        _initialTorrents[0].DownloadDir);

    private static readonly TestRequest _addDuplicateTorrentValidHeaderRequest = new(
        HttpMethod.Post,
        TestData.Transmission.ApiUri,
        TestData.Transmission.FilledRequestHeaders,
        _addDuplicateTorrentRequestBody);

    private static readonly string _addDuplicateTorrentResponseBody = string.Format(
        null,
        TestData.Transmission.AddTorrentDuplicateResponseBodyFormat,
        _initialTorrents[0].HashString,
        25,
        _initialTorrents[0].Name);

    private static readonly TestResponse _addDuplicateTorrentValidHeaderResponse = new(
        HttpStatusCode.OK,
        TestData.Transmission.DefaultResponseHeaders,
        _addDuplicateTorrentResponseBody);

    // Get Outdated Torrent

    private static readonly string _getOutdatedTorrentRequestBody = string.Format(
        null,
        TestData.Transmission.GetOneTorrentRequestBodyFormat,
        _initialTorrents[1].HashString);

    private static readonly TestRequest _getOutdatedTorrentInvalidHeaderRequest = new(
        HttpMethod.Post,
        TestData.Transmission.ApiUri,
        TestData.Transmission.EmptyRequestHeaders,
        _getOutdatedTorrentRequestBody);

    private static readonly TestRequest _getOutdatedTorrentValidHeaderRequest = new(
        HttpMethod.Post,
        TestData.Transmission.ApiUri,
        TestData.Transmission.FilledRequestHeaders,
        _getOutdatedTorrentRequestBody);

    private static readonly string _getOutdatedTorrentResponseBody = string.Format(
        null,
        TestData.Transmission.GetOneTorrentResponseBodyFormat,
        _initialTorrents[1].DownloadDir,
        _initialTorrents[1].HashString,
        _initialTorrents[1].Name);

    private static readonly TestResponse _getOutdatedTorrentValidHeaderResponse = new(
        HttpStatusCode.OK,
        TestData.Transmission.DefaultResponseHeaders,
        _getOutdatedTorrentResponseBody);

    // Add Updated Torrent

    private static readonly string _addUpdatedTorrentRequestBody = string.Format(
        null,
        TestData.Transmission.AddTorrentRequestBodyFormat,
        TestData.WebPages.SecondPageMagnetUpdated,
        _initialTorrents[1].DownloadDir);

    private static readonly TestRequest _addUpdatedTorrentValidHeaderRequest = new(
        HttpMethod.Post,
        TestData.Transmission.ApiUri,
        TestData.Transmission.FilledRequestHeaders,
        _addUpdatedTorrentRequestBody);

    private static readonly string _addUpdatedTorrentResponseBody = string.Format(
        null,
        TestData.Transmission.AddTorrentAddedResponseBodyFormat,
        OutdatedTorrentUpdatedHashString,
        26,
        _initialTorrents[1].Name);

    private static readonly TestResponse _addOutdatedTorrentValidHeaderResponse = new(
        HttpStatusCode.OK,
        TestData.Transmission.DefaultResponseHeaders,
        _addUpdatedTorrentResponseBody);

    // Remove Outdated Torrent

    private static readonly string _removeOutdatedTorrentRequestBody = string.Format(
        null,
        TestData.Transmission.DeleteTorrentRequestBodyFormat,
        _initialTorrents[1].HashString,
        "false");

    private static readonly TestRequest _removeOutdatedTorrentValidHeaderRequest = new(
        HttpMethod.Post,
        TestData.Transmission.ApiUri,
        TestData.Transmission.FilledRequestHeaders,
        _removeOutdatedTorrentRequestBody);

    private static readonly TestResponse _removeOutdatedTorrentValidHeaderResponse = new(
        HttpStatusCode.OK,
        TestData.Transmission.DefaultResponseHeaders,
        TestData.Transmission.DeleteTorrentResponseBody);

    // Get Cleanup-Warning Torrent

    private static readonly string _getCleanupWarningTorrentRequestBody = string.Format(
        null,
        TestData.Transmission.GetOneTorrentRequestBodyFormat,
        _initialTorrents[3].HashString);

    private static readonly TestRequest _getCleanupWarningTorrentInvalidHeaderRequest = new(
        HttpMethod.Post,
        TestData.Transmission.ApiUri,
        TestData.Transmission.EmptyRequestHeaders,
        _getCleanupWarningTorrentRequestBody);

    private static readonly TestRequest _getCleanupWarningTorrentValidHeaderRequest = new(
        HttpMethod.Post,
        TestData.Transmission.ApiUri,
        TestData.Transmission.FilledRequestHeaders,
        _getCleanupWarningTorrentRequestBody);

    private static readonly string _getCleanupWarningTorrentResponseBody = string.Format(
        null,
        TestData.Transmission.GetOneTorrentResponseBodyFormat,
        _initialTorrents[3].DownloadDir,
        _initialTorrents[3].HashString,
        _initialTorrents[3].Name);

    private static readonly TestResponse _getCleanupWarningTorrentValidHeaderResponse = new(
        HttpStatusCode.OK,
        TestData.Transmission.DefaultResponseHeaders,
        _getCleanupWarningTorrentResponseBody);

    // Add Cleanup-Warning Torrent

    private static readonly string _addCleanupWarningTorrentRequestBody = string.Format(
        null,
        TestData.Transmission.AddTorrentRequestBodyFormat,
        TestData.WebPages.FourthPageMagnetNew,
        _initialTorrents[3].DownloadDir);

    private static readonly TestRequest _addCleanupWarningTorrentValidHeaderRequest = new(
        HttpMethod.Post,
        TestData.Transmission.ApiUri,
        TestData.Transmission.FilledRequestHeaders,
        _addCleanupWarningTorrentRequestBody);

    private static readonly string _addCleanupWarningTorrentResponseBody = string.Format(
        null,
        TestData.Transmission.AddTorrentAddedResponseBodyFormat,
        CleanupWarningTorrentUpdatedHashString,
        27,
        CleanupWarningTorrentUpdatedName);

    private static readonly TestResponse _addCleanupWarningTorrentValidHeaderResponse = new(
        HttpStatusCode.OK,
        TestData.Transmission.DefaultResponseHeaders,
        _addCleanupWarningTorrentResponseBody);

    // Remove Cleanup-Warning Torrent

    private static readonly string _removeCleanupWarningTorrentRequestBody = string.Format(
        null,
        TestData.Transmission.DeleteTorrentRequestBodyFormat,
        _initialTorrents[3].HashString,
        "false");

    private static readonly TestRequest _removeCleanupWarningTorrentValidHeaderRequest = new(
        HttpMethod.Post,
        TestData.Transmission.ApiUri,
        TestData.Transmission.FilledRequestHeaders,
        _removeCleanupWarningTorrentRequestBody);

    private static readonly TestResponse _removeCleanupWarningTorrentValidHeaderResponse = new(
        HttpStatusCode.OK,
        TestData.Transmission.DefaultResponseHeaders,
        """{"arguments":{},"result":"remove failed"}""");

    // Get Removed Torrent

    private static readonly string _getRemovedTorrentRequestBody = string.Format(
        null,
        TestData.Transmission.GetOneTorrentRequestBodyFormat,
        _initialTorrents[2].HashString);

    private static readonly TestRequest _getRemovedTorrentInvalidHeaderRequest = new(
        HttpMethod.Post,
        TestData.Transmission.ApiUri,
        TestData.Transmission.EmptyRequestHeaders,
        _getRemovedTorrentRequestBody);

    private static readonly TestRequest _getRemovedTorrentValidHeaderRequest = new(
        HttpMethod.Post,
        TestData.Transmission.ApiUri,
        TestData.Transmission.FilledRequestHeaders,
        _getRemovedTorrentRequestBody);

    private static readonly TestResponse _getRemovedTorrentValidHeaderResponse = new(
        HttpStatusCode.OK,
        TestData.Transmission.DefaultResponseHeaders,
        TestData.Transmission.GetOneTorrentNotFoundResponseBody);

    // Get No-Magnet Torrent

    private static readonly string _getNoMagnetTorrentRequestBody = string.Format(
        null,
        TestData.Transmission.GetOneTorrentRequestBodyFormat,
        NoMagnetTorrentHashString);

    private static readonly TestRequest _getNoMagnetTorrentInvalidHeaderRequest = new(
        HttpMethod.Post,
        TestData.Transmission.ApiUri,
        TestData.Transmission.EmptyRequestHeaders,
        _getNoMagnetTorrentRequestBody);

    private static readonly TestRequest _getNoMagnetTorrentValidHeaderRequest = new(
        HttpMethod.Post,
        TestData.Transmission.ApiUri,
        TestData.Transmission.FilledRequestHeaders,
        _getNoMagnetTorrentRequestBody);

    private static readonly TestResponse _getNoMagnetTorrentValidHeaderResponse = new(
        HttpStatusCode.OK,
        TestData.Transmission.DefaultResponseHeaders,
        string.Format(
            null,
            TestData.Transmission.GetOneTorrentResponseBodyFormat,
            NoMagnetTorrentDownloadDir,
            NoMagnetTorrentHashString,
            NoMagnetTorrentName));

    // Get Unreadable-Source Torrent

    private static readonly string _getUnreadableSourceTorrentRequestBody = string.Format(
        null,
        TestData.Transmission.GetOneTorrentRequestBodyFormat,
        UnreadableSourceTorrentHashString);

    private static readonly TestRequest _getUnreadableSourceTorrentInvalidHeaderRequest = new(
        HttpMethod.Post,
        TestData.Transmission.ApiUri,
        TestData.Transmission.EmptyRequestHeaders,
        _getUnreadableSourceTorrentRequestBody);

    private static readonly TestRequest _getUnreadableSourceTorrentValidHeaderRequest = new(
        HttpMethod.Post,
        TestData.Transmission.ApiUri,
        TestData.Transmission.FilledRequestHeaders,
        _getUnreadableSourceTorrentRequestBody);

    private static readonly TestResponse _getUnreadableSourceTorrentValidHeaderResponse = new(
        HttpStatusCode.OK,
        TestData.Transmission.DefaultResponseHeaders,
        string.Format(
            null,
            TestData.Transmission.GetOneTorrentResponseBodyFormat,
            UnreadableSourceTorrentDownloadDir,
            UnreadableSourceTorrentHashString,
            UnreadableSourceTorrentName));

    // Get And Fail To Add Transmission-Refused Torrent

    private static readonly string _getTransmissionRefusedTorrentRequestBody = string.Format(
        null,
        TestData.Transmission.GetOneTorrentRequestBodyFormat,
        TransmissionRefusedTorrentHashString);

    private static readonly TestRequest _getTransmissionRefusedTorrentInvalidHeaderRequest = new(
        HttpMethod.Post,
        TestData.Transmission.ApiUri,
        TestData.Transmission.EmptyRequestHeaders,
        _getTransmissionRefusedTorrentRequestBody);

    private static readonly TestRequest _getTransmissionRefusedTorrentValidHeaderRequest = new(
        HttpMethod.Post,
        TestData.Transmission.ApiUri,
        TestData.Transmission.FilledRequestHeaders,
        _getTransmissionRefusedTorrentRequestBody);

    private static readonly TestResponse _getTransmissionRefusedTorrentValidHeaderResponse = new(
        HttpStatusCode.OK,
        TestData.Transmission.DefaultResponseHeaders,
        string.Format(
            null,
            TestData.Transmission.GetOneTorrentResponseBodyFormat,
            TransmissionRefusedTorrentDownloadDir,
            TransmissionRefusedTorrentHashString,
            TransmissionRefusedTorrentName));

    private static readonly TestRequest _addTransmissionRefusedTorrentValidHeaderRequest = new(
        HttpMethod.Post,
        TestData.Transmission.ApiUri,
        TestData.Transmission.FilledRequestHeaders,
        string.Format(
            null,
            TestData.Transmission.AddTorrentRequestBodyFormat,
            TestData.WebPages.TransmissionRefusedMagnet,
            TransmissionRefusedTorrentDownloadDir));

    private static readonly TestResponse _addTransmissionRefusedTorrentValidHeaderResponse = new(
        HttpStatusCode.OK,
        TestData.Transmission.DefaultResponseHeaders,
        """{"arguments":{},"result":"success"}""");

    // Fail To Get Lookup-Failed Torrent

    private static readonly string _getLookupFailedTorrentRequestBody = string.Format(
        null,
        TestData.Transmission.GetOneTorrentRequestBodyFormat,
        LookupFailedTorrentHashString);

    private static readonly TestRequest _getLookupFailedTorrentInvalidHeaderRequest = new(
        HttpMethod.Post,
        TestData.Transmission.ApiUri,
        TestData.Transmission.EmptyRequestHeaders,
        _getLookupFailedTorrentRequestBody);

    private static readonly TestRequest _getLookupFailedTorrentValidHeaderRequest = new(
        HttpMethod.Post,
        TestData.Transmission.ApiUri,
        TestData.Transmission.FilledRequestHeaders,
        _getLookupFailedTorrentRequestBody);

    // Must stay a status the resilience pipeline does not retry, or the request waits out its backoffs.
    private static readonly TestResponse _getLookupFailedTorrentValidHeaderResponse = new(
        HttpStatusCode.Forbidden,
        TestData.Transmission.DefaultResponseHeaders);

    // Get And Fail To Add Transmission-Error Torrent

    private static readonly string _getTransmissionErrorTorrentRequestBody = string.Format(
        null,
        TestData.Transmission.GetOneTorrentRequestBodyFormat,
        TransmissionErrorTorrentHashString);

    private static readonly TestRequest _getTransmissionErrorTorrentInvalidHeaderRequest = new(
        HttpMethod.Post,
        TestData.Transmission.ApiUri,
        TestData.Transmission.EmptyRequestHeaders,
        _getTransmissionErrorTorrentRequestBody);

    private static readonly TestRequest _getTransmissionErrorTorrentValidHeaderRequest = new(
        HttpMethod.Post,
        TestData.Transmission.ApiUri,
        TestData.Transmission.FilledRequestHeaders,
        _getTransmissionErrorTorrentRequestBody);

    private static readonly TestResponse _getTransmissionErrorTorrentValidHeaderResponse = new(
        HttpStatusCode.OK,
        TestData.Transmission.DefaultResponseHeaders,
        string.Format(
            null,
            TestData.Transmission.GetOneTorrentResponseBodyFormat,
            TransmissionErrorTorrentDownloadDir,
            TransmissionErrorTorrentHashString,
            TransmissionErrorTorrentName));

    private static readonly TestRequest _addTransmissionErrorTorrentValidHeaderRequest = new(
        HttpMethod.Post,
        TestData.Transmission.ApiUri,
        TestData.Transmission.FilledRequestHeaders,
        string.Format(
            null,
            TestData.Transmission.AddTorrentRequestBodyFormat,
            TestData.WebPages.TransmissionErrorMagnet,
            TransmissionErrorTorrentDownloadDir));

    private static readonly TestResponse _addTransmissionErrorTorrentValidHeaderResponse = new(
        HttpStatusCode.OK,
        TestData.Transmission.DefaultResponseHeaders,
        TestData.Transmission.AddTorrentErrorResponseBody);

    private static readonly string _getRepointingDuplicateTorrentRequestBody = string.Format(
        null,
        TestData.Transmission.GetOneTorrentRequestBodyFormat,
        RepointingDuplicateTorrentHashString);

    private static readonly TestRequest _getRepointingDuplicateTorrentInvalidHeaderRequest = new(
        HttpMethod.Post,
        TestData.Transmission.ApiUri,
        TestData.Transmission.EmptyRequestHeaders,
        _getRepointingDuplicateTorrentRequestBody);

    private static readonly TestRequest _getRepointingDuplicateTorrentValidHeaderRequest = new(
        HttpMethod.Post,
        TestData.Transmission.ApiUri,
        TestData.Transmission.FilledRequestHeaders,
        _getRepointingDuplicateTorrentRequestBody);

    private static readonly TestResponse _getRepointingDuplicateTorrentValidHeaderResponse = new(
        HttpStatusCode.OK,
        TestData.Transmission.DefaultResponseHeaders,
        string.Format(
            null,
            TestData.Transmission.GetOneTorrentResponseBodyFormat,
            RepointingDuplicateTorrentDownloadDir,
            RepointingDuplicateTorrentHashString,
            RepointingDuplicateTorrentName));

    private static readonly TestRequest _addRepointingDuplicateTorrentValidHeaderRequest = new(
        HttpMethod.Post,
        TestData.Transmission.ApiUri,
        TestData.Transmission.FilledRequestHeaders,
        string.Format(
            null,
            TestData.Transmission.AddTorrentRequestBodyFormat,
            TestData.WebPages.RepointingDuplicateMagnet,
            RepointingDuplicateTorrentDownloadDir));

    private static readonly TestResponse _addRepointingDuplicateTorrentValidHeaderResponse = new(
        HttpStatusCode.OK,
        TestData.Transmission.DefaultResponseHeaders,
        string.Format(
            null,
            TestData.Transmission.AddTorrentDuplicateResponseBodyFormat,
            RepointingDuplicateTorrentUpdatedHashString,
            28,
            RepointingDuplicateTorrentUpdatedName));

    private static readonly TestRequest _removeRepointingDuplicateTorrentValidHeaderRequest = new(
        HttpMethod.Post,
        TestData.Transmission.ApiUri,
        TestData.Transmission.FilledRequestHeaders,
        string.Format(
            null,
            TestData.Transmission.DeleteTorrentRequestBodyFormat,
            RepointingDuplicateTorrentHashString,
            "false"));

    // Fails on purpose: a refresh reports only a failed removal, so a success would look like no removal at all.
    private static readonly TestResponse _removeRepointingDuplicateTorrentValidHeaderResponse = new(
        HttpStatusCode.OK,
        TestData.Transmission.DefaultResponseHeaders,
        """{"arguments":{},"result":"remove failed"}""");

    private static readonly string _getReAddedTorrentRequestBody = string.Format(
        null,
        TestData.Transmission.GetOneTorrentRequestBodyFormat,
        ReAddedTorrentHashString);

    private static readonly TestRequest _getReAddedTorrentInvalidHeaderRequest = new(
        HttpMethod.Post,
        TestData.Transmission.ApiUri,
        TestData.Transmission.EmptyRequestHeaders,
        _getReAddedTorrentRequestBody);

    private static readonly TestRequest _getReAddedTorrentValidHeaderRequest = new(
        HttpMethod.Post,
        TestData.Transmission.ApiUri,
        TestData.Transmission.FilledRequestHeaders,
        _getReAddedTorrentRequestBody);

    private static readonly TestResponse _getReAddedTorrentValidHeaderResponse = new(
        HttpStatusCode.OK,
        TestData.Transmission.DefaultResponseHeaders,
        string.Format(
            null,
            TestData.Transmission.GetOneTorrentResponseBodyFormat,
            ReAddedTorrentDownloadDir,
            ReAddedTorrentHashString,
            ReAddedTorrentName));

    private static readonly TestRequest _addReAddedTorrentValidHeaderRequest = new(
        HttpMethod.Post,
        TestData.Transmission.ApiUri,
        TestData.Transmission.FilledRequestHeaders,
        string.Format(
            null,
            TestData.Transmission.AddTorrentRequestBodyFormat,
            TestData.WebPages.ReAddedMagnet,
            ReAddedTorrentDownloadDir));

    private static readonly TestResponse _addReAddedTorrentValidHeaderResponse = new(
        HttpStatusCode.OK,
        TestData.Transmission.DefaultResponseHeaders,
        string.Format(
            null,
            TestData.Transmission.AddTorrentAddedResponseBodyFormat,
            ReAddedTorrentHashString,
            29,
            ReAddedTorrentName));

    private static readonly string _getCaseOnlyDuplicateTorrentRequestBody = string.Format(
        null,
        TestData.Transmission.GetOneTorrentRequestBodyFormat,
        _caseOnlyDuplicateTorrentStoredHashString);

    private static readonly TestRequest _getCaseOnlyDuplicateTorrentInvalidHeaderRequest = new(
        HttpMethod.Post,
        TestData.Transmission.ApiUri,
        TestData.Transmission.EmptyRequestHeaders,
        _getCaseOnlyDuplicateTorrentRequestBody);

    private static readonly TestRequest _getCaseOnlyDuplicateTorrentValidHeaderRequest = new(
        HttpMethod.Post,
        TestData.Transmission.ApiUri,
        TestData.Transmission.FilledRequestHeaders,
        _getCaseOnlyDuplicateTorrentRequestBody);

    private static readonly TestResponse _getCaseOnlyDuplicateTorrentValidHeaderResponse = new(
        HttpStatusCode.OK,
        TestData.Transmission.DefaultResponseHeaders,
        string.Format(
            null,
            TestData.Transmission.GetOneTorrentResponseBodyFormat,
            CaseOnlyDuplicateTorrentDownloadDir,
            _caseOnlyDuplicateTorrentStoredHashString,
            CaseOnlyDuplicateTorrentName));

    private static readonly TestRequest _addCaseOnlyDuplicateTorrentValidHeaderRequest = new(
        HttpMethod.Post,
        TestData.Transmission.ApiUri,
        TestData.Transmission.FilledRequestHeaders,
        string.Format(
            null,
            TestData.Transmission.AddTorrentRequestBodyFormat,
            TestData.WebPages.CaseOnlyDuplicateMagnet,
            CaseOnlyDuplicateTorrentDownloadDir));

    private static readonly TestResponse _addCaseOnlyDuplicateTorrentValidHeaderResponse = new(
        HttpStatusCode.OK,
        TestData.Transmission.DefaultResponseHeaders,
        string.Format(
            null,
            TestData.Transmission.AddTorrentDuplicateResponseBodyFormat,
            CaseOnlyDuplicateTorrentHashString,
            32,
            CaseOnlyDuplicateTorrentName));

    private static readonly string _getPaddedHashTorrentRequestBody = string.Format(
        null,
        TestData.Transmission.GetOneTorrentRequestBodyFormat,
        PaddedHashTorrentStoredHashString);

    private static readonly TestRequest _getPaddedHashTorrentInvalidHeaderRequest = new(
        HttpMethod.Post,
        TestData.Transmission.ApiUri,
        TestData.Transmission.EmptyRequestHeaders,
        _getPaddedHashTorrentRequestBody);

    private static readonly TestRequest _getPaddedHashTorrentValidHeaderRequest = new(
        HttpMethod.Post,
        TestData.Transmission.ApiUri,
        TestData.Transmission.FilledRequestHeaders,
        _getPaddedHashTorrentRequestBody);

    private static readonly TestResponse _getPaddedHashTorrentValidHeaderResponse = new(
        HttpStatusCode.OK,
        TestData.Transmission.DefaultResponseHeaders,
        string.Format(
            null,
            TestData.Transmission.GetOneTorrentResponseBodyFormat,
            PaddedHashTorrentDownloadDir,
            PaddedHashTorrentHashString,
            PaddedHashTorrentName));

    private static readonly TestRequest _addPaddedHashTorrentValidHeaderRequest = new(
        HttpMethod.Post,
        TestData.Transmission.ApiUri,
        TestData.Transmission.FilledRequestHeaders,
        string.Format(
            null,
            TestData.Transmission.AddTorrentRequestBodyFormat,
            TestData.WebPages.PaddedHashMagnet,
            PaddedHashTorrentDownloadDir));

    private static readonly TestResponse _addPaddedHashTorrentValidHeaderResponse = new(
        HttpStatusCode.OK,
        TestData.Transmission.DefaultResponseHeaders,
        string.Format(
            null,
            TestData.Transmission.AddTorrentDuplicateResponseBodyFormat,
            PaddedHashTorrentHashString,
            33,
            PaddedHashTorrentName));

    private static readonly string _getPaddedRepointTorrentRequestBody = string.Format(
        null,
        TestData.Transmission.GetOneTorrentRequestBodyFormat,
        PaddedRepointTorrentStoredHashString);

    private static readonly TestRequest _getPaddedRepointTorrentInvalidHeaderRequest = new(
        HttpMethod.Post,
        TestData.Transmission.ApiUri,
        TestData.Transmission.EmptyRequestHeaders,
        _getPaddedRepointTorrentRequestBody);

    private static readonly TestRequest _getPaddedRepointTorrentValidHeaderRequest = new(
        HttpMethod.Post,
        TestData.Transmission.ApiUri,
        TestData.Transmission.FilledRequestHeaders,
        _getPaddedRepointTorrentRequestBody);

    private static readonly TestResponse _getPaddedRepointTorrentValidHeaderResponse = new(
        HttpStatusCode.OK,
        TestData.Transmission.DefaultResponseHeaders,
        string.Format(
            null,
            TestData.Transmission.GetOneTorrentResponseBodyFormat,
            PaddedRepointTorrentDownloadDir,
            PaddedRepointTorrentHashString,
            PaddedRepointTorrentName));

    private static readonly TestRequest _addPaddedRepointTorrentValidHeaderRequest = new(
        HttpMethod.Post,
        TestData.Transmission.ApiUri,
        TestData.Transmission.FilledRequestHeaders,
        string.Format(
            null,
            TestData.Transmission.AddTorrentRequestBodyFormat,
            TestData.WebPages.PaddedRepointMagnet,
            PaddedRepointTorrentDownloadDir));

    private static readonly TestResponse _addPaddedRepointTorrentValidHeaderResponse = new(
        HttpStatusCode.OK,
        TestData.Transmission.DefaultResponseHeaders,
        string.Format(
            null,
            TestData.Transmission.AddTorrentAddedResponseBodyFormat,
            PaddedRepointTorrentUpdatedHashString,
            34,
            PaddedRepointTorrentUpdatedName));

    private static readonly TestRequest _removePaddedRepointTorrentValidHeaderRequest = new(
        HttpMethod.Post,
        TestData.Transmission.ApiUri,
        TestData.Transmission.FilledRequestHeaders,
        string.Format(
            null,
            TestData.Transmission.DeleteTorrentRequestBodyFormat,
            PaddedRepointTorrentHashString,
            "false"));

    private static readonly TestResponse _removePaddedRepointTorrentValidHeaderResponse = new(
        HttpStatusCode.OK,
        TestData.Transmission.DefaultResponseHeaders,
        """{"arguments":{},"result":"remove failed"}""");

    private static readonly string _getMisnamedLookupTorrentRequestBody = string.Format(
        null,
        TestData.Transmission.GetOneTorrentRequestBodyFormat,
        MisnamedLookupTorrentHashString);

    private static readonly TestRequest _getMisnamedLookupTorrentInvalidHeaderRequest = new(
        HttpMethod.Post,
        TestData.Transmission.ApiUri,
        TestData.Transmission.EmptyRequestHeaders,
        _getMisnamedLookupTorrentRequestBody);

    private static readonly TestRequest _getMisnamedLookupTorrentValidHeaderRequest = new(
        HttpMethod.Post,
        TestData.Transmission.ApiUri,
        TestData.Transmission.FilledRequestHeaders,
        _getMisnamedLookupTorrentRequestBody);

    private static readonly TestResponse _getMisnamedLookupTorrentValidHeaderResponse = new(
        HttpStatusCode.OK,
        TestData.Transmission.DefaultResponseHeaders,
        string.Format(
            null,
            TestData.Transmission.GetOneTorrentResponseBodyFormat,
            MisnamedLookupTorrentDownloadDir,
            MisnamedLookupTorrentAnsweredHashString,
            MisnamedLookupTorrentName));

    // Request-Response map

    private static readonly Dictionary<TestRequest, TestResponse> _transmissionRequestResponseMap = new()
    {
        [_getDuplicateTorrentInvalidHeaderRequest] = _invalidHeaderResponse,
        [_getDuplicateTorrentValidHeaderRequest] = _getDuplicateTorrentValidHeaderResponse,
        [_addDuplicateTorrentValidHeaderRequest] = _addDuplicateTorrentValidHeaderResponse,
        [_getOutdatedTorrentInvalidHeaderRequest] = _invalidHeaderResponse,
        [_getOutdatedTorrentValidHeaderRequest] = _getOutdatedTorrentValidHeaderResponse,
        [_addUpdatedTorrentValidHeaderRequest] = _addOutdatedTorrentValidHeaderResponse,
        [_removeOutdatedTorrentValidHeaderRequest] = _removeOutdatedTorrentValidHeaderResponse,
        [_getCleanupWarningTorrentInvalidHeaderRequest] = _invalidHeaderResponse,
        [_getCleanupWarningTorrentValidHeaderRequest] = _getCleanupWarningTorrentValidHeaderResponse,
        [_addCleanupWarningTorrentValidHeaderRequest] = _addCleanupWarningTorrentValidHeaderResponse,
        [_removeCleanupWarningTorrentValidHeaderRequest] = _removeCleanupWarningTorrentValidHeaderResponse,
        [_getRemovedTorrentInvalidHeaderRequest] = _invalidHeaderResponse,
        [_getRemovedTorrentValidHeaderRequest] = _getRemovedTorrentValidHeaderResponse,
        [_getNoMagnetTorrentInvalidHeaderRequest] = _invalidHeaderResponse,
        [_getNoMagnetTorrentValidHeaderRequest] = _getNoMagnetTorrentValidHeaderResponse,
        [_getUnreadableSourceTorrentInvalidHeaderRequest] = _invalidHeaderResponse,
        [_getUnreadableSourceTorrentValidHeaderRequest] = _getUnreadableSourceTorrentValidHeaderResponse,
        [_getTransmissionRefusedTorrentInvalidHeaderRequest] = _invalidHeaderResponse,
        [_getTransmissionRefusedTorrentValidHeaderRequest] = _getTransmissionRefusedTorrentValidHeaderResponse,
        [_addTransmissionRefusedTorrentValidHeaderRequest] = _addTransmissionRefusedTorrentValidHeaderResponse,
        [_getLookupFailedTorrentInvalidHeaderRequest] = _invalidHeaderResponse,
        [_getLookupFailedTorrentValidHeaderRequest] = _getLookupFailedTorrentValidHeaderResponse,
        [_getTransmissionErrorTorrentInvalidHeaderRequest] = _invalidHeaderResponse,
        [_getTransmissionErrorTorrentValidHeaderRequest] = _getTransmissionErrorTorrentValidHeaderResponse,
        [_addTransmissionErrorTorrentValidHeaderRequest] = _addTransmissionErrorTorrentValidHeaderResponse,
        [_getRepointingDuplicateTorrentInvalidHeaderRequest] = _invalidHeaderResponse,
        [_getRepointingDuplicateTorrentValidHeaderRequest] = _getRepointingDuplicateTorrentValidHeaderResponse,
        [_addRepointingDuplicateTorrentValidHeaderRequest] = _addRepointingDuplicateTorrentValidHeaderResponse,
        [_removeRepointingDuplicateTorrentValidHeaderRequest] = _removeRepointingDuplicateTorrentValidHeaderResponse,
        [_getReAddedTorrentInvalidHeaderRequest] = _invalidHeaderResponse,
        [_getReAddedTorrentValidHeaderRequest] = _getReAddedTorrentValidHeaderResponse,
        [_addReAddedTorrentValidHeaderRequest] = _addReAddedTorrentValidHeaderResponse,
        [_getCaseOnlyDuplicateTorrentInvalidHeaderRequest] = _invalidHeaderResponse,
        [_getCaseOnlyDuplicateTorrentValidHeaderRequest] = _getCaseOnlyDuplicateTorrentValidHeaderResponse,
        [_addCaseOnlyDuplicateTorrentValidHeaderRequest] = _addCaseOnlyDuplicateTorrentValidHeaderResponse,
        [_getPaddedHashTorrentInvalidHeaderRequest] = _invalidHeaderResponse,
        [_getPaddedHashTorrentValidHeaderRequest] = _getPaddedHashTorrentValidHeaderResponse,
        [_addPaddedHashTorrentValidHeaderRequest] = _addPaddedHashTorrentValidHeaderResponse,
        [_getPaddedRepointTorrentInvalidHeaderRequest] = _invalidHeaderResponse,
        [_getPaddedRepointTorrentValidHeaderRequest] = _getPaddedRepointTorrentValidHeaderResponse,
        [_addPaddedRepointTorrentValidHeaderRequest] = _addPaddedRepointTorrentValidHeaderResponse,
        [_removePaddedRepointTorrentValidHeaderRequest] = _removePaddedRepointTorrentValidHeaderResponse,
        [_getMisnamedLookupTorrentInvalidHeaderRequest] = _invalidHeaderResponse,
        [_getMisnamedLookupTorrentValidHeaderRequest] = _getMisnamedLookupTorrentValidHeaderResponse,
    };

    #endregion

    private TestWebApplicationFactory<Program> _factory;
    private HttpClient _client;

    [OneTimeSetUp]
    public void Setup()
    {
        _factory = new TestWebApplicationFactory<Program>(
            _initialTorrents,
            TestData.SourceRequestResponseMap,
            _transmissionRequestResponseMap);

        _client = _factory.CreateClient();
    }

    [OneTimeTearDown]
    public async ValueTask TearDown()
    {
        _client?.Dispose();
        await _factory.DisposeAsync().ConfigureAwait(false);
    }

    [Test]
    public async Task RefreshTorrentByIdAsync_WhenDuplicateCarriesTheStoredHash_ChangesNothingAndReturnsDuplicate()
    {
        var response = await _client.PostAsync($"{EndpointAddresses.Torrents}/1", null).ConfigureAwait(false);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var result = await response.Content.ReadFromJsonAsync<RefreshTorrentByIdResponse>().ConfigureAwait(false);

        Assert.That(result, Is.Not.Null);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.TransmissionResult, Is.EqualTo(TransmissionAddResult.Duplicate));
            Assert.That(result.Message, Is.Null);
        }

        TorrentAssertions.AssertEqual(result.TorrentDto, _initialTorrents[0]);
    }

    [Test]
    public async Task RefreshTorrentByIdAsync_WhenIdExistsAndHashStringIsOutdatedInTransmission_RefreshesTorrentAndReturnsAdded()
    {
        var response = await _client.PostAsync($"{EndpointAddresses.Torrents}/2", null).ConfigureAwait(false);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var result = await response.Content.ReadFromJsonAsync<RefreshTorrentByIdResponse>().ConfigureAwait(false);

        Assert.That(result, Is.Not.Null);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.TransmissionResult, Is.EqualTo(TransmissionAddResult.Added));
            Assert.That(result.Message, Is.Null);
        }

        // Build a local Torrent so we don't mutate the static `_initialTorrents` shared by other tests.
        var source = _initialTorrents[1];
        var expected = new Torrent
        {
            Id = source.Id,
            HashString = OutdatedTorrentUpdatedHashString,
            Name = source.Name,
            SourceUri = source.SourceUri,
            SourceKind = source.SourceKind,
            DownloadDir = source.DownloadDir,
            MagnetRegexPattern = source.MagnetRegexPattern,
            Cron = source.Cron,
            RefreshDate = DateTime.Now,
            Version = source.Version + 1,
        };

        TorrentAssertions.AssertEqual(result.TorrentDto, expected, TimeSpan.FromSeconds(1));
    }

    [Test]
    public async Task RefreshTorrentByIdAsync_WhenDuplicateCarriesANewHash_RepointsTorrentAndRequestsOldTorrentRemoval()
    {
        var index = Array.FindIndex(_initialTorrents, static t => t.HashString == RepointingDuplicateTorrentHashString);

        var response = await _client
            .PostAsync($"{EndpointAddresses.Torrents}/{index + 1}", null)
            .ConfigureAwait(false);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var result = await response.Content.ReadFromJsonAsync<RefreshTorrentByIdResponse>().ConfigureAwait(false);

        Assert.That(result, Is.Not.Null);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.TransmissionResult, Is.EqualTo(TransmissionAddResult.Duplicate));
            Assert.That(
                result.Message,
                Does.StartWith($"Could not remove a torrent with hash '{RepointingDuplicateTorrentHashString}'")
                    .And.Contain("remove failed"));
        }

        var source = _initialTorrents[index];
        var expected = new Torrent
        {
            Id = source.Id,
            HashString = RepointingDuplicateTorrentUpdatedHashString,
            Name = RepointingDuplicateTorrentUpdatedName,
            SourceUri = source.SourceUri,
            SourceKind = source.SourceKind,
            DownloadDir = source.DownloadDir,
            MagnetRegexPattern = source.MagnetRegexPattern,
            Cron = source.Cron,
            RefreshDate = DateTime.Now,
            Version = source.Version + 1,
        };

        TorrentAssertions.AssertEqual(result.TorrentDto, expected, TimeSpan.FromSeconds(1));

        using var storedResponse = await _client
            .GetAsync($"{EndpointAddresses.Torrents}/{index + 1}")
            .ConfigureAwait(false);

        var stored = await storedResponse.Content.ReadFromJsonAsync<TorrentDto>().ConfigureAwait(false);

        TorrentAssertions.AssertEqual(stored, expected, TimeSpan.FromSeconds(1));
    }

    [Test]
    public async Task RefreshTorrentByIdAsync_WhenAddedCarriesTheStoredHash_ChangesNothingAndReturnsAdded()
    {
        var index = Array.FindIndex(_initialTorrents, static t => t.HashString == ReAddedTorrentHashString);

        var response = await _client
            .PostAsync($"{EndpointAddresses.Torrents}/{index + 1}", null)
            .ConfigureAwait(false);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var result = await response.Content.ReadFromJsonAsync<RefreshTorrentByIdResponse>().ConfigureAwait(false);

        Assert.That(result, Is.Not.Null);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.TransmissionResult, Is.EqualTo(TransmissionAddResult.Added));
            Assert.That(result.Message, Is.Null);
        }

        TorrentAssertions.AssertEqual(result.TorrentDto, _initialTorrents[index]);
    }

    [Test]
    public async Task RefreshTorrentByIdAsync_WhenDuplicateCarriesTheStoredHashInAnotherCase_ChangesNothing()
    {
        var index = Array.FindIndex(
            _initialTorrents,
            static t => t.HashString == _caseOnlyDuplicateTorrentStoredHashString);

        var response = await _client
            .PostAsync($"{EndpointAddresses.Torrents}/{index + 1}", null)
            .ConfigureAwait(false);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var result = await response.Content.ReadFromJsonAsync<RefreshTorrentByIdResponse>().ConfigureAwait(false);

        Assert.That(result, Is.Not.Null);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.TransmissionResult, Is.EqualTo(TransmissionAddResult.Duplicate));
            Assert.That(result.Message, Is.Null);
        }

        TorrentAssertions.AssertEqual(result.TorrentDto, _initialTorrents[index]);
    }

    [Test]
    public async Task RefreshTorrentByIdAsync_WhenTransmissionHoldsTheTorrentUnderAnotherSpellingOfTheStoredHash_ChangesNothing()
    {
        var index = Array.FindIndex(_initialTorrents, static t => t.HashString == PaddedHashTorrentStoredHashString);

        var response = await _client
            .PostAsync($"{EndpointAddresses.Torrents}/{index + 1}", null)
            .ConfigureAwait(false);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var result = await response.Content.ReadFromJsonAsync<RefreshTorrentByIdResponse>().ConfigureAwait(false);

        Assert.That(result, Is.Not.Null);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.TransmissionResult, Is.EqualTo(TransmissionAddResult.Duplicate));
            Assert.That(result.Message, Is.Null);
        }

        TorrentAssertions.AssertEqual(result.TorrentDto, _initialTorrents[index]);
    }

    [Test]
    public async Task RefreshTorrentByIdAsync_WhenRepointingFromAnotherSpellingOfTheHeldHash_RequestsRemovalByTheHeldHash()
    {
        var index = Array.FindIndex(_initialTorrents, static t => t.HashString == PaddedRepointTorrentStoredHashString);

        var response = await _client
            .PostAsync($"{EndpointAddresses.Torrents}/{index + 1}", null)
            .ConfigureAwait(false);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var result = await response.Content.ReadFromJsonAsync<RefreshTorrentByIdResponse>().ConfigureAwait(false);

        Assert.That(result, Is.Not.Null);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.TransmissionResult, Is.EqualTo(TransmissionAddResult.Added));
            Assert.That(
                result.Message,
                Does.StartWith($"Could not remove a torrent with hash '{PaddedRepointTorrentHashString}'")
                    .And.Contain("remove failed"));
        }

        var source = _initialTorrents[index];
        var expected = new Torrent
        {
            Id = source.Id,
            HashString = PaddedRepointTorrentUpdatedHashString,
            Name = PaddedRepointTorrentUpdatedName,
            SourceUri = source.SourceUri,
            SourceKind = source.SourceKind,
            DownloadDir = source.DownloadDir,
            MagnetRegexPattern = source.MagnetRegexPattern,
            Cron = source.Cron,
            RefreshDate = DateTime.Now,
            Version = source.Version + 1,
        };

        TorrentAssertions.AssertEqual(result.TorrentDto, expected, TimeSpan.FromSeconds(1));
    }

    [Test]
    public async Task RefreshTorrentByIdAsync_WhenTransmissionAnswersTheLookupWithAnotherTorrent_Returns424BlamingTransmission()
    {
        var id = Array.FindIndex(_initialTorrents, static t => t.HashString == MisnamedLookupTorrentHashString) + 1;

        var response = await _client.PostAsync($"{EndpointAddresses.Torrents}/{id}", null).ConfigureAwait(false);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.FailedDependency));

        var problem = await response.Content
            .ReadFromJsonAsync<HttpValidationProblemDetails>()
            .ConfigureAwait(false);

        Assert.That(problem, Is.Not.Null);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                problem.Errors["transmission"],
                Is.EqualTo([
                    $"Could not get a torrent with hash '{MisnamedLookupTorrentHashString}' from Transmission: " +
                    "its response does not name exactly that torrent by a valid hash."]));
            Assert.That(problem.Errors.ContainsKey("torrentSource"), Is.False);
        }
    }

    [Test]
    public async Task RefreshTorrentByIdAsync_WhenOldTorrentCleanupFails_ReturnsRefreshedTorrentWithWarning()
    {
        var response = await _client.PostAsync($"{EndpointAddresses.Torrents}/4", null).ConfigureAwait(false);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var result = await response.Content.ReadFromJsonAsync<RefreshTorrentByIdResponse>().ConfigureAwait(false);

        Assert.That(result, Is.Not.Null);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.TransmissionResult, Is.EqualTo(TransmissionAddResult.Added));
            Assert.That(
                result.Message,
                Does.StartWith("Could not remove a torrent").And.Contain("remove failed"));
        }

        var source = _initialTorrents[3];
        var expected = new Torrent
        {
            Id = source.Id,
            HashString = CleanupWarningTorrentUpdatedHashString,
            Name = CleanupWarningTorrentUpdatedName,
            SourceUri = source.SourceUri,
            SourceKind = source.SourceKind,
            DownloadDir = source.DownloadDir,
            MagnetRegexPattern = source.MagnetRegexPattern,
            Cron = source.Cron,
            RefreshDate = DateTime.Now,
            Version = source.Version + 1,
        };

        TorrentAssertions.AssertEqual(result.TorrentDto, expected, TimeSpan.FromSeconds(1));
    }

    [Test]
    public async Task RefreshTorrentByIdAsync_WhenLocalVersionChangesAfterTransmissionAdd_ReturnsConflictBlamingVersion()
    {
        var (statusCode, problem) = await RefreshCleanupWarningTorrentWithMutationAsync(
            static async (torrentService, cancellationToken) =>
            {
                var result = await torrentService.UpdateOneAsync(
                        4,
                        1,
                        new(refreshDate: DateTime.UtcNow),
                        cancellationToken)
                    .ConfigureAwait(false);

                EnsureMutationSucceeded(result.Result);
            })
            .ConfigureAwait(false);

        Assert.That(statusCode, Is.EqualTo(HttpStatusCode.Conflict));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(problem.Errors["version"], Has.Length.EqualTo(1));
            Assert.That(problem.Errors.ContainsKey("id"), Is.False);
            Assert.That(problem.Extensions, Contains.Key("currentVersion"));
        }

        var currentVersion = ((JsonElement)problem.Extensions["currentVersion"]!).GetInt64();

        Assert.That(currentVersion, Is.EqualTo(2));
    }

    [Test]
    public async Task RefreshTorrentByIdAsync_WhenLocalTorrentIsRemovedAfterTransmissionAdd_ReturnsNotFoundBlamingId()
    {
        var (statusCode, problem) = await RefreshCleanupWarningTorrentWithMutationAsync(
            static async (torrentService, cancellationToken) =>
            {
                var result = await torrentService.DeleteOneAsync(4, 1, cancellationToken).ConfigureAwait(false);
                EnsureMutationSucceeded(result.Result);
            })
            .ConfigureAwait(false);

        Assert.That(statusCode, Is.EqualTo(HttpStatusCode.NotFound));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(problem.Errors["id"], Has.Length.EqualTo(1));
            Assert.That(problem.Errors.ContainsKey("version"), Is.False);
        }
    }

    [Test]
    public async Task RefreshTorrentByIdAsync_WhenUpdatedHashAppearsLocallyAfterTransmissionAdd_ReturnsConflictBlamingTorrent()
    {
        var (statusCode, problem) = await RefreshCleanupWarningTorrentWithMutationAsync(
            static async (torrentService, cancellationToken) =>
            {
                var result = await torrentService.AddOneAsync(
                        new(
                            CleanupWarningTorrentUpdatedHashString,
                            DateTime.UtcNow,
                            "Conflicting torrent",
                            new("https://torrentTracker.com/forum/viewtopic.php?t=conflict"),
                            DbSourceKind.WebPage,
                            CleanupWarningTorrentDownloadDir),
                        cancellationToken)
                    .ConfigureAwait(false);

                EnsureMutationSucceeded(result.Result);
            })
            .ConfigureAwait(false);

        Assert.That(statusCode, Is.EqualTo(HttpStatusCode.Conflict));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(problem.Errors["torrent"], Has.Length.EqualTo(1));
            Assert.That(problem.Errors.ContainsKey("id"), Is.False);
            Assert.That(problem.Errors.ContainsKey("version"), Is.False);
        }
    }

    /// <remarks>
    /// Transmission answered and simply does not hold the torrent, so nothing the caller sent is at
    /// fault - the key has to say the daemon, not the id.
    /// </remarks>
    [Test]
    public async Task RefreshTorrentByIdAsync_WhenIdExistsAndHashStringDoesNotExistInTransmission_Returns422UnprocessableEntity()
    {
        var response = await _client.PostAsync($"{EndpointAddresses.Torrents}/3", null).ConfigureAwait(false);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.UnprocessableEntity));

        var problem = await response.Content
            .ReadFromJsonAsync<HttpValidationProblemDetails>()
            .ConfigureAwait(false);

        Assert.That(problem, Is.Not.Null);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                problem.Errors["transmission"],
                Is.EqualTo([$"Could not get a torrent with hash '{_initialTorrents[2].HashString}' from Transmission."]));
            Assert.That(problem.Errors.ContainsKey("torrentSource"), Is.False);
        }
    }

    /// <remarks>
    /// The counterpart of the case above: here it is the id that is wrong, and a 404 has to say so
    /// rather than blame the daemon.
    /// </remarks>
    [Test]
    public async Task RefreshTorrentByIdAsync_WhenIdDoesNotExist_ReturnsNotFound()
    {
        var response = await _client.PostAsync($"{EndpointAddresses.Torrents}/-1", null).ConfigureAwait(false);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

        var problem = await response.Content
            .ReadFromJsonAsync<HttpValidationProblemDetails>()
            .ConfigureAwait(false);

        Assert.That(problem, Is.Not.Null);
        Assert.That(problem.Errors["id"], Is.EqualTo(["No such torrent."]));

        // The point of keying the messages is that there is nothing else to read.
        Assert.That(problem.Detail, Is.Null);
    }

    /// <remarks>
    /// A refresh leans on the same two dependencies an addition does, failing with the same 424, so
    /// only the key tells them apart. This is the cron-driven path, where the key is the whole of
    /// the diagnostic - nobody is watching the response.
    /// </remarks>
    [Test]
    public async Task RefreshTorrentByIdAsync_WhenStoredSourceCannotBeRead_Returns424BlamingTheSource()
    {
        var id = Array.FindIndex(_initialTorrents, static t => t.HashString == UnreadableSourceTorrentHashString) + 1;

        var response = await _client.PostAsync($"{EndpointAddresses.Torrents}/{id}", null).ConfigureAwait(false);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.FailedDependency));

        var problem = await response.Content
            .ReadFromJsonAsync<HttpValidationProblemDetails>()
            .ConfigureAwait(false);

        Assert.That(problem, Is.Not.Null);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(problem.Errors["torrentSource"], Has.One.Contains("404"));
            Assert.That(problem.Errors.ContainsKey("transmission"), Is.False);
        }
    }

    [Test]
    public async Task RefreshTorrentByIdAsync_WhenTransmissionRefusesTheMagnet_Returns424BlamingTransmission()
    {
        var id = Array.FindIndex(_initialTorrents, static t => t.HashString == TransmissionRefusedTorrentHashString) + 1;

        var response = await _client.PostAsync($"{EndpointAddresses.Torrents}/{id}", null).ConfigureAwait(false);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.FailedDependency));

        var problem = await response.Content
            .ReadFromJsonAsync<HttpValidationProblemDetails>()
            .ConfigureAwait(false);

        Assert.That(problem, Is.Not.Null);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(problem.Errors, Contains.Key("transmission"));
            Assert.That(
                problem.Errors["transmission"],
                Has.One.Contains("neither torrent-added nor torrent-duplicate"));
            Assert.That(problem.Errors.ContainsKey("torrentSource"), Is.False);
        }
    }

    [Test]
    public async Task RefreshTorrentByIdAsync_WhenTransmissionLookupFails_Returns424BlamingTransmission()
    {
        var id = Array.FindIndex(_initialTorrents, static t => t.HashString == LookupFailedTorrentHashString) + 1;

        var response = await _client.PostAsync($"{EndpointAddresses.Torrents}/{id}", null).ConfigureAwait(false);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.FailedDependency));

        var problem = await response.Content
            .ReadFromJsonAsync<HttpValidationProblemDetails>()
            .ConfigureAwait(false);

        Assert.That(problem, Is.Not.Null);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(problem.Errors["transmission"], Has.One.StartsWith("Could not get a torrent"));
            Assert.That(problem.Errors["transmission"], Has.One.Contains("403"));
            Assert.That(problem.Errors.ContainsKey("torrentSource"), Is.False);
        }
    }

    [Test]
    public async Task RefreshTorrentByIdAsync_WhenTransmissionFailsToAddTheMagnet_Returns424BlamingTransmission()
    {
        var id = Array.FindIndex(_initialTorrents, static t => t.HashString == TransmissionErrorTorrentHashString) + 1;

        var response = await _client.PostAsync($"{EndpointAddresses.Torrents}/{id}", null).ConfigureAwait(false);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.FailedDependency));

        var problem = await response.Content
            .ReadFromJsonAsync<HttpValidationProblemDetails>()
            .ConfigureAwait(false);

        Assert.That(problem, Is.Not.Null);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                problem.Errors["transmission"],
                Has.One.StartsWith("Could not add a torrent to Transmission."));
            Assert.That(
                problem.Errors["transmission"],
                Has.One.Contains(TestData.Transmission.AddTorrentErrorResult));
            Assert.That(problem.Errors.ContainsKey("torrentSource"), Is.False);
        }
    }

    /// <remarks>
    /// The stored source is fetched successfully and simply holds no magnet, so the dependency did
    /// its job and only the extraction failed - the stored configuration is what must change, hence
    /// 422 rather than 424. This is the cron-driven path, so it is the one that fails unattended.
    /// </remarks>
    [Test]
    public async Task RefreshTorrentByIdAsync_WhenStoredSourceHoldsNoMagnet_Returns422UnprocessableEntity()
    {
        var response = await _client.PostAsync($"{EndpointAddresses.Torrents}/5", null).ConfigureAwait(false);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.UnprocessableEntity));

        var problem = await response.Content
            .ReadFromJsonAsync<HttpValidationProblemDetails>()
            .ConfigureAwait(false);

        Assert.That(problem, Is.Not.Null);
        Assert.That(problem.Errors["torrentSource"], Has.One.Contains("No magnet link was found"));
    }

    private static async Task<(HttpStatusCode StatusCode, HttpValidationProblemDetails Problem)>
        RefreshCleanupWarningTorrentWithMutationAsync(
            Func<TorrentService, CancellationToken, Task> mutation)
    {
        var factory = new TestWebApplicationFactory<Program>(
            _initialTorrents,
            TestData.SourceRequestResponseMap,
            _transmissionRequestResponseMap,
            mutation);
        try
        {
            using var client = factory.CreateClient();
            using var response = await client
                .PostAsync($"{EndpointAddresses.Torrents}/4", null)
                .ConfigureAwait(false);

            var problem = await response.Content
                .ReadFromJsonAsync<HttpValidationProblemDetails>()
                .ConfigureAwait(false);

            Assert.That(problem, Is.Not.Null);
            return (response.StatusCode, problem!);
        }
        finally
        {
            await factory.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static void EnsureMutationSucceeded(TorrentMutationResult result)
    {
        if (result is not TorrentMutationResult.Success)
            throw new InvalidOperationException($"Test database mutation failed: {result}.");
    }
}
