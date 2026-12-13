using System.Net;
using System.Text;
using TransmissionManager.BaseTests.HttpClient;
using TransmissionManager.Database.Dto;
using TransmissionManager.Database.Models;

namespace TransmissionManager.Api.IntegrationTests.Helpers;

internal static class TestData
{
    internal static class Database
    {
        public const string FirstTorrentHashString = "0bda511316a069e86dd8ee8a3610475d2013a7fa";
        public const string FirstTorrentName = "TV Show 1";
        public const string FirstTorrentWebPageAddress = "https://torrentTracker.com/forum/viewtopic.php?t=1234567";
        public const string FirstTorrentDownloadDir = "/tvshows";
        public const string FirstTorrentCron = "0 11,17 * * *";
        public static DateTime FirstTorrentRefreshDate = new(2024, 12, 3, 10, 20, 30, 400, DateTimeKind.Utc);

        public const string SecondTorrentHashString = "98ad2e3a694dfc69571c25241bd4042b94a55cf5";
        public const string SecondTorrentName = "TV Show 2";
        public const string SecondTorrentWebPageAddress = "https://torrentTracker.com/forum/viewtopic.php?t=1234568";
        public const string SecondTorrentDownloadDir = "/tvshows";
        public const string SecondTorrentMagnetRegexPattern = @"magnet:\?xt=[^""]+";
        public static DateTime SecondTorrentRefreshDate = new(2023, 11, 2, 11, 22, 33, 444, DateTimeKind.Utc);

        public const string ThirdTorrentHashString = "10824f01cccd5d4088d8fa04f3d46b7d319744b2";
        public const string ThirdTorrentName = "TV Show 3";
        public const string ThirdTorrentWebPageAddress = "https://torrentTracker.com/forum/viewtopic.php?t=1234569";
        public const string ThirdTorrentDownloadDir = "/tvshows";
        public const string ThirdTorrentMagnetRegexPattern = @"magnet:\?xt=urn:[^""]+";
        public const string ThirdTorrentCron = "30 9,15 * * *";
        public static DateTime ThirdTorrentRefreshDate = new(2022, 10, 1, 12, 34, 56, 777, DateTimeKind.Utc);

        public static Torrent[] CreateInitialTorrents() =>
            [
                new()
                {
                    Id = default,
                    HashString = FirstTorrentHashString,
                    Name = FirstTorrentName,
                    SourceUri = FirstTorrentWebPageAddress,
                    SourceKind = TorrentSourceKind.WebPage,
                    DownloadDir = FirstTorrentDownloadDir,
                    Cron = FirstTorrentCron,
                    RefreshDate = FirstTorrentRefreshDate,
                    Version = 1,
                },
                new()
                {
                    Id = default,
                    HashString = SecondTorrentHashString,
                    Name = SecondTorrentName,
                    SourceUri = SecondTorrentWebPageAddress,
                    SourceKind = TorrentSourceKind.WebPage,
                    DownloadDir = SecondTorrentDownloadDir,
                    MagnetRegexPattern = SecondTorrentMagnetRegexPattern,
                    RefreshDate = SecondTorrentRefreshDate,
                    Version = 1,
                },
                new()
                {
                    Id = default,
                    HashString = ThirdTorrentHashString,
                    Name = ThirdTorrentName,
                    SourceUri = ThirdTorrentWebPageAddress,
                    SourceKind = TorrentSourceKind.WebPage,
                    DownloadDir = ThirdTorrentDownloadDir,
                    MagnetRegexPattern = ThirdTorrentMagnetRegexPattern,
                    Cron = ThirdTorrentCron,
                    RefreshDate = ThirdTorrentRefreshDate,
                    Version = 1,
                },
            ];
    }

    internal static class WebPages
    {
        public const string WebPageHtml = """
            <!DOCTYPE html>
            <html lang="en">
            <head>
                <meta charset="UTF-8">
                <meta name="viewport" content="width=device-width, initial-scale=1.0">
                <title>Magnet Link Example</title>
            </head>
            <body>
                <h1>Magnet Link Example</h1>
                <p>Click the link below to open the Magnet URI:</p>
                <a href="{0}">Download via Magnet</a>
            </body>
            </html>
            """;

        public const string FirstPageMagnetExisting =
            "magnet:?xt=urn:btih:0BDA511316A069E86DD8EE8A3610475D2013A7FA&dn=TV+Show+1";

        public const string HashConflictPageAddress =
            "https://torrentTracker.com/forum/viewtopic.php?t=1234574";

        public const string HashConflictPageMagnet =
            "magnet:?xt=urn:btih:0BDA511316A069E86DD8EE8A3610475D2013A7FA&dn=TV+Show+1+Mirror";

        public const string SecondPageMagnetUpdated =
            "magnet:?xt=urn:btih:9EBC251E08FB1AECB7B24D26385341875473919A&dn=TV+Show+2";

        public const string ThirdPageMagnetNotInTansmission =
            "magnet:?xt=urn:btih:10824F01CCCD5D4088D8FA04F3D46B7D319744B2&dn=TV+Show+3";

        public const string FourthPageMagnetNew =
            "magnet:?xt=urn:btih:3A81AAA70E75439D332C146ABDE899E546356BE2&dn=TV+Show+4";

        public const string NoMagnetPageAddress = "https://torrentTracker.com/forum/viewtopic.php?t=1234571";

        public const string NoMagnetPageHtml = """
            <!DOCTYPE html>
            <html lang="en">
            <head><title>Just a moment...</title></head>
            <body>
                <h1>Checking your browser before accessing the forum.</h1>
            </body>
            </html>
            """;

        public const string RemovedPageAddress = "https://torrentTracker.com/forum/viewtopic.php?t=1234572";

        public const string TransmissionRefusedPageAddress = "https://torrentTracker.com/forum/viewtopic.php?t=1234573";

        public const string TransmissionRefusedMagnet =
            "magnet:?xt=urn:btih:5C7D9E1F2A3B4C5D6E7F8091A2B3C4D5E6F70819&dn=TV+Show+5";

        public const string TransmissionErrorPageAddress = "https://torrentTracker.com/forum/viewtopic.php?t=1234575";

        public const string TransmissionErrorMagnet =
            "magnet:?xt=urn:btih:9F8E7D6C5B4A39281706F5E4D3C2B1A098765432&dn=TV+Show+9";

        public const string RepointingDuplicatePageAddress = "https://torrentTracker.com/forum/viewtopic.php?t=1234577";

        public const string RepointingDuplicateMagnet =
            "magnet:?xt=urn:btih:B7E9D1C3A5F70B9D2E4C6A8F0D1B3E5C7A9F2D48&dn=TV+Show+10";

        public const string ReAddedPageAddress = "https://torrentTracker.com/forum/viewtopic.php?t=1234578";

        public const string ReAddedMagnet =
            "magnet:?xt=urn:btih:F2A4C6E8B0D1F3A5C7E9B1D3F5A7C9E0B2D4F6A8&dn=TV+Show+11";

        public const string CaseOnlyDuplicatePageAddress = "https://torrentTracker.com/forum/viewtopic.php?t=1234579";

        public const string CaseOnlyDuplicateMagnet =
            "magnet:?xt=urn:btih:0C2E4A6B8D1F3C5E7A9B0D2F4A6C8E1B3D5F7A90&dn=TV+Show+12";

        public const string PaddedHashPageAddress = "https://torrentTracker.com/forum/viewtopic.php?t=1234580";

        public const string PaddedHashMagnet =
            "magnet:?xt=urn:btih:5E7A9C1B3D5F7A9C2E4B6D8F0A1C3E5B7D9F1A3C&dn=TV+Show+13";

        public const string PaddedRepointPageAddress = "https://torrentTracker.com/forum/viewtopic.php?t=1234581";

        public const string PaddedRepointMagnet =
            "magnet:?xt=urn:btih:C1E3A5B7D9F0C2E4A6B8D1F3A5C7E9B0D2F4A6C8&dn=TV+Show+14";

        public static readonly CompositeFormat WebPageHtmlFormat = CompositeFormat.Parse(WebPageHtml);
    }

    internal static class JsonApi
    {
        public const string Address = "https://torrentTracker.com/v1/static/pvc/f/1106";

        public const string FirstTopicId = "6880555";

        public const string FirstPointer = $"#/result/{FirstTopicId}/2";

        public const string FirstHashString = "5f2d1a9c7b3e4068d1c2a5b8e9f0d3c4a6b7e8f9";

        public const string SecondTopicId = "6880554";

        public const string SecondPointer = $"#/result/{SecondTopicId}/2";

        public const string SecondHashString = "1c3e5a7b9d0f2468ace02468bdf13579eca86420";

        public const string Document = $$"""
            {
              "update_time": 1785441955,
              "result": {
                "{{SecondTopicId}}": [0, 12, "{{SecondHashString}}"],
                "{{FirstTopicId}}": [0, 50, "{{FirstHashString}}"]
              }
            }
            """;

        public const string FirstMagnet = $"magnet:?xt=urn:btih:{FirstHashString}";

        public const string SecondMagnet = $"magnet:?xt=urn:btih:{SecondHashString}";
    }

    internal static class Transmission
    {
        public const string SessionHeaderName = "X-Transmission-Session-Id";
        public const string SessionHeaderValue = "FctoNpkk6eYSSgmBV0B2DXI4SsLLSYc0lA5MdYkLpc9fDA59";

        public const string GetOneTorrentRequestBody =
            """{{"method":"torrent-get","arguments":{{"ids":["{0}"],"fields":["hashString","name","sizeWhenDone","percentDone","downloadDir"]}}}}""";

        public const string GetOneTorrentResponseBody =
            """{{"arguments":{{"torrents":[{{"downloadDir":"{0}","hashString":"{1}","name":"{2}","percentDone":1,"sizeWhenDone":34008064679}}]}},"result":"success"}}""";

        public const string GetOneTorrentNotFoundResponseBody =
            """{"arguments":{"torrents":[]},"result":"success"}""";

        public const string AddTorrentRequestBody =
            """{{"method":"torrent-add","arguments":{{"filename":"{0}","download-dir":"{1}"}}}}""";

        public const string AddTorrentAddedResponseBody =
            """{{"arguments":{{"torrent-added":{{"hashString":"{0}","id":{1},"name":"{2}"}}}},"result":"success"}}""";

        public const string AddTorrentDuplicateResponseBody =
            """{{"arguments":{{"torrent-duplicate":{{"hashString":"{0}","id":{1},"name":"{2}"}}}},"result":"success"}}""";

        public const string AddTorrentErrorResult = "invalid or corrupt torrent file";

        public const string AddTorrentErrorResponseBody =
            $$"""{"arguments":{},"result":"{{AddTorrentErrorResult}}"}""";

        public const string DeleteTorrentRequestBody =
            """{{"method":"torrent-remove","arguments":{{"ids":["{0}"],"delete-local-data":{1}}}}}""";

        public const string DeleteTorrentResponseBody =
            """{"arguments":{},"result":"success"}""";

        public const string ConflictResponseBody = $"""
            <h1>409: Conflict</h1><p>Your request had an invalid session-id header.</p><p>To fix this, follow these steps:<ol><li> When reading a response, get its X-Transmission-Session-Id header and remember it<li> Add the updated header to your outgoing requests<li> When you get this 409 error message, resend your request with the updated header</ol></p><p>This requirement has been added to help prevent <a href="https://en.wikipedia.org/wiki/Cross-site_request_forgery">CSRF</a> attacks.</p><p><code>{SessionHeaderName}: {SessionHeaderValue}</code></p>
            """;

        public static readonly CompositeFormat GetOneTorrentRequestBodyFormat =
            CompositeFormat.Parse(GetOneTorrentRequestBody);

        public static readonly CompositeFormat GetOneTorrentResponseBodyFormat =
            CompositeFormat.Parse(GetOneTorrentResponseBody);

        public static readonly CompositeFormat AddTorrentRequestBodyFormat =
            CompositeFormat.Parse(AddTorrentRequestBody);

        public static readonly CompositeFormat AddTorrentAddedResponseBodyFormat =
            CompositeFormat.Parse(AddTorrentAddedResponseBody);

        public static readonly CompositeFormat AddTorrentDuplicateResponseBodyFormat =
            CompositeFormat.Parse(AddTorrentDuplicateResponseBody);

        public static readonly CompositeFormat DeleteTorrentRequestBodyFormat =
            CompositeFormat.Parse(DeleteTorrentRequestBody);

        public static readonly Uri ApiUri = new("http://transmission:9091/transmission/rpc");

        public static readonly IReadOnlyDictionary<string, string> EmptyRequestHeaders =
            new Dictionary<string, string>
            {
                [SessionHeaderName] = string.Empty
            };

        public static readonly IReadOnlyDictionary<string, string> FilledRequestHeaders =
            new Dictionary<string, string>
            {
                [SessionHeaderName] = SessionHeaderValue
            };

        public static readonly IReadOnlyDictionary<string, string> DefaultResponseHeaders =
            new Dictionary<string, string>
            {
                ["Server"] = "Transmission",
                ["Access-Control-Allow-Origin"] = "*",
                ["Date"] = "Sun, 13 Oct 2024 09:25:11 GMT"
            };

        public static readonly IReadOnlyDictionary<string, string> ConflictResponseHeaders =
            new Dictionary<string, string>
            {
                ["Server"] = "Transmission",
                ["Access-Control-Allow-Origin"] = "*",
                [SessionHeaderName] = SessionHeaderValue,
                ["Access-Control-Expose-Headers"] = SessionHeaderName,
                ["Date"] = "Sun, 13 Oct 2024 09:25:11 GMT"
            };
    }

    public static readonly IReadOnlyDictionary<TestRequest, TestResponse> SourceRequestResponseMap =
        new Dictionary<TestRequest, TestResponse>
        {
            [new(HttpMethod.Get, new(Database.FirstTorrentWebPageAddress))] =
                new(HttpStatusCode.OK,
                    Content: string.Format(null, WebPages.WebPageHtmlFormat, WebPages.FirstPageMagnetExisting)),

            [new(HttpMethod.Get, new(WebPages.HashConflictPageAddress))] =
                new(HttpStatusCode.OK,
                    Content: string.Format(null, WebPages.WebPageHtmlFormat, WebPages.HashConflictPageMagnet)),

            [new(HttpMethod.Get, new(Database.SecondTorrentWebPageAddress))] =
                new(HttpStatusCode.OK,
                    Content: string.Format(null, WebPages.WebPageHtmlFormat, WebPages.SecondPageMagnetUpdated)),

            [new(HttpMethod.Get, new(Database.ThirdTorrentWebPageAddress))] =
                new(HttpStatusCode.OK,
                    Content: string.Format(null, WebPages.WebPageHtmlFormat, WebPages.ThirdPageMagnetNotInTansmission)),

            [new(HttpMethod.Get, new("https://torrentTracker.com/forum/viewtopic.php?t=1234570"))] =
                new(HttpStatusCode.OK,
                    Content: string.Format(null, WebPages.WebPageHtmlFormat, WebPages.FourthPageMagnetNew)),

            [new(HttpMethod.Get, new(WebPages.NoMagnetPageAddress))] =
                new(HttpStatusCode.OK, Content: WebPages.NoMagnetPageHtml),

            // Must stay a status the resilience pipeline does not retry, or requests to this address wait out its backoffs.
            [new(HttpMethod.Get, new(WebPages.RemovedPageAddress))] =
                new(HttpStatusCode.NotFound),

            [new(HttpMethod.Get, new(WebPages.TransmissionRefusedPageAddress))] =
                new(HttpStatusCode.OK,
                    Content: string.Format(null, WebPages.WebPageHtmlFormat, WebPages.TransmissionRefusedMagnet)),

            [new(HttpMethod.Get, new(WebPages.TransmissionErrorPageAddress))] =
                new(HttpStatusCode.OK,
                    Content: string.Format(null, WebPages.WebPageHtmlFormat, WebPages.TransmissionErrorMagnet)),

            [new(HttpMethod.Get, new(WebPages.RepointingDuplicatePageAddress))] =
                new(HttpStatusCode.OK,
                    Content: string.Format(null, WebPages.WebPageHtmlFormat, WebPages.RepointingDuplicateMagnet)),

            [new(HttpMethod.Get, new(WebPages.ReAddedPageAddress))] =
                new(HttpStatusCode.OK,
                    Content: string.Format(null, WebPages.WebPageHtmlFormat, WebPages.ReAddedMagnet)),

            [new(HttpMethod.Get, new(WebPages.CaseOnlyDuplicatePageAddress))] =
                new(HttpStatusCode.OK,
                    Content: string.Format(null, WebPages.WebPageHtmlFormat, WebPages.CaseOnlyDuplicateMagnet)),

            [new(HttpMethod.Get, new(WebPages.PaddedHashPageAddress))] =
                new(HttpStatusCode.OK,
                    Content: string.Format(null, WebPages.WebPageHtmlFormat, WebPages.PaddedHashMagnet)),

            [new(HttpMethod.Get, new(WebPages.PaddedRepointPageAddress))] =
                new(HttpStatusCode.OK,
                    Content: string.Format(null, WebPages.WebPageHtmlFormat, WebPages.PaddedRepointMagnet)),

            [new(HttpMethod.Get, new(JsonApi.Address))] =
                new(HttpStatusCode.OK, Content: JsonApi.Document),
        };
}
