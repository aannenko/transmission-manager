using System.Net;
using System.Net.Sockets;
using TransmissionManager.Api.Services.Transmission;
using TransmissionManager.BaseTests.HttpClient;
using TransmissionManager.BaseTests.Options;
using TransmissionManager.Transmission.Dto;
using TransmissionManager.Transmission.Options;
using TransmissionManager.Transmission.Services;

namespace TransmissionManager.Api.Tests.Services.Transmission;

[Parallelizable(ParallelScope.All)]
internal sealed class TransmissionClientWrapperTests
{
    private const string _hashString = "0bda511316a069e86dd8ee8a3610475d2013a7fa";
    private const string _upperCaseHashString = "0BDA511316A069E86DD8EE8A3610475D2013A7FA";
    private const string _rpcError = "invalid or corrupt torrent file";
    private const string _connectionRefused = "Connection refused (transmission:9091)";

    private static readonly Uri _magnetUri = new($"magnet:?xt=urn:btih:{_hashString}");

    private static readonly Func<HttpRequestMessage, HttpResponseMessage> _unreachable = static _ =>
        throw new HttpRequestException(_connectionRefused, new SocketException((int)SocketError.ConnectionRefused));

    [TestCase("torrent-added", TransmissionAddTorrentResult.Added, _hashString)]
    [TestCase("torrent-duplicate", TransmissionAddTorrentResult.Duplicate, _hashString)]
    [TestCase("torrent-added", TransmissionAddTorrentResult.Added, _upperCaseHashString)]
    public async Task AddTorrentUsingMagnetAsync_WhenTransmissionNamesTheTorrent_ReturnsItWithoutError(
        string argument,
        TransmissionAddTorrentResult expected,
        string hashString)
    {
        var (result, torrent, error) = await AddAsync(Json(
                $$$"""{"arguments":{"{{{argument}}}":{"hashString":"{{{hashString}}}","id":1,"name":"TV Show 1"}},"result":"success"}"""))
            .ConfigureAwait(false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(expected));
            Assert.That(torrent?.HashString, Is.EqualTo(hashString));
            Assert.That(error, Is.Null);
        }
    }

    [Test]
    public async Task AddTorrentUsingMagnetAsync_WhenSuccessNamesNoTorrent_ReturnsUnexpectedResponse()
    {
        var (result, torrent, error) = await AddAsync(Json("""{"arguments":{},"result":"success"}"""))
            .ConfigureAwait(false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(TransmissionAddTorrentResult.UnexpectedResponse));
            Assert.That(torrent, Is.Null);
            Assert.That(
                error,
                Is.EqualTo(
                    "Could not add a torrent to Transmission: its response holds neither torrent-added nor torrent-duplicate."));
        }
    }

    [Test]
    public async Task AddTorrentUsingMagnetAsync_WhenSuccessNamesTheTorrentAsBothAddedAndDuplicate_ReturnsUnexpectedResponse()
    {
        var torrentJson = $$"""{"hashString":"{{_hashString}}","id":1,"name":"TV Show 1"}""";

        var (result, torrent, error) = await AddAsync(Json(
                $$"""{"arguments":{"torrent-added":{{torrentJson}},"torrent-duplicate":{{torrentJson}}},"result":"success"}"""))
            .ConfigureAwait(false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(TransmissionAddTorrentResult.UnexpectedResponse));
            Assert.That(torrent, Is.Null);
            Assert.That(
                error,
                Is.EqualTo(
                    "Could not add a torrent to Transmission: its response holds both torrent-added and torrent-duplicate."));
        }
    }

    [TestCase("torrent-added", "null")]
    [TestCase("torrent-duplicate", "null")]
    [TestCase(
        "torrent-duplicate",
        "\" \"",
        TestName = "AddTorrentUsingMagnetAsync_WhenTransmissionNamesTheTorrentWithoutAValidHash_ReturnsUnexpectedResponse(torrent-duplicate, blank hash)")]
    [TestCase(
        "torrent-duplicate",
        "\"0bda511316a069e86dd8ee8a3610475d2013a7fa \"",
        TestName = "AddTorrentUsingMagnetAsync_WhenTransmissionNamesTheTorrentWithoutAValidHash_ReturnsUnexpectedResponse(torrent-duplicate, hash then space)")]
    [TestCase("torrent-duplicate", "\"0bda511316a069e86dd8ee8a3610475d2013a7f\"")]
    [TestCase("torrent-added", "\"0bda511316a069e86dd8ee8a3610475d2013a7fa0\"")]
    [TestCase("torrent-added", "\"0bda511316a069e86dd8ee8a3610475d2013a7fg\"")]
    public async Task AddTorrentUsingMagnetAsync_WhenTransmissionNamesTheTorrentWithoutAValidHash_ReturnsUnexpectedResponse(
        string argument,
        string hashJson)
    {
        var (result, torrent, error) = await AddAsync(Json(
                $$$"""{"arguments":{"{{{argument}}}":{"hashString":{{{hashJson}}},"id":1,"name":"TV Show 1"}},"result":"success"}"""))
            .ConfigureAwait(false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(TransmissionAddTorrentResult.UnexpectedResponse));
            Assert.That(torrent, Is.Null);
            Assert.That(
                error,
                Is.EqualTo("Could not add a torrent to Transmission: its response names the torrent without a valid hash."));
        }
    }

    [Test]
    public async Task AddTorrentUsingMagnetAsync_WhenTransmissionReportsAnError_ReturnsRequestFailedWithTheReason()
    {
        var (result, torrent, error) = await AddAsync(Json($$"""{"arguments":{},"result":"{{_rpcError}}"}"""))
            .ConfigureAwait(false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(TransmissionAddTorrentResult.RequestFailed));
            Assert.That(torrent, Is.Null);
            Assert.That(error, Does.StartWith("Could not add a torrent to Transmission. ").And.Contain(_rpcError));
        }
    }

    [TestCase(_hashString, _hashString)]
    [TestCase(_upperCaseHashString, _hashString)]
    [TestCase(_hashString, _upperCaseHashString)]
    [TestCase(
        " 0bda511316a069e86dd8ee8a3610475d2013a7fa\t",
        _hashString,
        TestName = "GetTorrentAsync_WhenTransmissionHoldsTheRequestedTorrent_ReturnsItWithoutError(hash between whitespace)")]
    [TestCase($"magnet:?xt=urn:btih:{_hashString}", _hashString)]
    public async Task GetTorrentAsync_WhenTransmissionHoldsTheRequestedTorrent_ReturnsItWithoutError(
        string requested,
        string answered)
    {
        var (result, torrent, error) = await GetAsync(Torrents($"\"{answered}\""), requested).ConfigureAwait(false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(TransmissionGetTorrentResult.Found));
            Assert.That(torrent?.HashString, Is.EqualTo(answered));
            Assert.That(error, Is.Null);
        }
    }

    [TestCase("null")]
    [TestCase(
        "\" \"",
        TestName = "GetTorrentAsync_WhenTransmissionNamesTheTorrentWithoutAValidHash_ReturnsUnexpectedResponse(blank hash)")]
    [TestCase(
        "\"0bda511316a069e86dd8ee8a3610475d2013a7fa \"",
        TestName = "GetTorrentAsync_WhenTransmissionNamesTheTorrentWithoutAValidHash_ReturnsUnexpectedResponse(hash then space)")]
    [TestCase("\"0bda511316a069e86dd8ee8a3610475d2013a7f\"")]
    [TestCase("\"0bda511316a069e86dd8ee8a3610475d2013a7fa0\"")]
    [TestCase("\"0bda511316a069e86dd8ee8a3610475d2013a7fg\"")]
    public async Task GetTorrentAsync_WhenTransmissionNamesTheTorrentWithoutAValidHash_ReturnsUnexpectedResponse(
        string hashJson)
    {
        var requested = _magnetUri.OriginalString;

        var (result, torrent, error) = await GetAsync(Torrents(hashJson), requested).ConfigureAwait(false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(TransmissionGetTorrentResult.UnexpectedResponse));
            Assert.That(torrent, Is.Null);
            Assert.That(error, Is.EqualTo(UnexpectedLookupError(requested)));
        }
    }

    [TestCase(_hashString)]
    [TestCase(_upperCaseHashString)]
    [TestCase(
        "\t\n\v\f\r " + _hashString,
        TestName = "GetTorrentAsync_WhenTransmissionNamesAnotherTorrent_ReturnsUnexpectedResponse(every whitespace then hash)")]
    [TestCase(
        _hashString + " \r\f\v\n\t",
        TestName = "GetTorrentAsync_WhenTransmissionNamesAnotherTorrent_ReturnsUnexpectedResponse(hash then every whitespace)")]
    public async Task GetTorrentAsync_WhenTransmissionNamesAnotherTorrent_ReturnsUnexpectedResponse(string requested)
    {
        var (result, torrent, error) = await GetAsync(Torrents("\"98ad2e3a694dfc69571c25241bd4042b94a55cf5\""), requested)
            .ConfigureAwait(false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(TransmissionGetTorrentResult.UnexpectedResponse));
            Assert.That(torrent, Is.Null);
            Assert.That(error, Is.EqualTo(UnexpectedLookupError(requested)));
        }
    }

    [Test]
    public async Task GetTorrentAsync_WhenTransmissionNamesMoreThanOneTorrent_ReturnsUnexpectedResponse()
    {
        var (result, torrent, error) = await GetAsync(
                Torrents($"\"{_hashString}\"", "\"98ad2e3a694dfc69571c25241bd4042b94a55cf5\""))
            .ConfigureAwait(false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(TransmissionGetTorrentResult.UnexpectedResponse));
            Assert.That(torrent, Is.Null);
            Assert.That(error, Is.EqualTo(UnexpectedLookupError(_hashString)));
        }
    }

    [TestCase("""{"arguments":{"torrents":[]},"result":"success"}""")]
    [TestCase("""{"arguments":{},"result":"success"}""")]
    [TestCase("""{"result":"success"}""")]
    public async Task GetTorrentAsync_WhenTransmissionAnswersWithoutTheTorrent_ReturnsNotFound(string body)
    {
        var (result, torrent, error) = await GetAsync(Json(body)).ConfigureAwait(false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(TransmissionGetTorrentResult.NotFound));
            Assert.That(torrent, Is.Null);
            Assert.That(error, Is.EqualTo($"Could not get a torrent with hash '{_hashString}' from Transmission."));
        }
    }

    [Test]
    public async Task GetTorrentAsync_WhenTransmissionIsUnreachable_ReturnsRequestFailedWithTheReason()
    {
        var (result, torrent, error) = await GetAsync(_unreachable).ConfigureAwait(false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(TransmissionGetTorrentResult.RequestFailed));
            Assert.That(torrent, Is.Null);
            Assert.That(
                error,
                Does.StartWith($"Could not get a torrent with hash '{_hashString}' from Transmission. ")
                    .And.Contain(_connectionRefused));
        }
    }

    [Test]
    public async Task GetTorrentAsync_WhenSomethingElseAnswers_ReturnsRequestFailedQuotingItSummarized()
    {
        var (result, torrent, error) = await GetAsync(static _ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("<html>\r\n\u001b[31m" + new string('x', 100_000) + "</html>"),
            })
            .ConfigureAwait(false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(TransmissionGetTorrentResult.RequestFailed));
            Assert.That(torrent, Is.Null);
            Assert.That(
                error,
                Is.EqualTo(
                    $"Could not get a torrent with hash '{_hashString}' from Transmission. " +
                    "Unexpected response from Transmission. Cannot deserialize the following content to " +
                    "TransmissionManager.Transmission.Dto.TransmissionTorrentGetResponse: " +
                    $"'<html>___[31m{new string('x', 67)}...'."));
        }
    }

    [Test]
    public async Task RemoveTorrentAsync_WhenTransmissionRemovesTheTorrent_ReturnsRemovedWithoutError()
    {
        var (result, error) = await RemoveAsync(Json("""{"arguments":{},"result":"success"}""")).ConfigureAwait(false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(TransmissionRemoveTorrentResult.Removed));
            Assert.That(error, Is.Null);
        }
    }

    [Test]
    public async Task RemoveTorrentAsync_WhenTransmissionIsUnreachable_ReturnsRequestFailedWithTheReason()
    {
        var (result, error) = await RemoveAsync(_unreachable).ConfigureAwait(false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(TransmissionRemoveTorrentResult.RequestFailed));
            Assert.That(
                error,
                Does.StartWith($"Could not remove a torrent with hash '{_hashString}' from Transmission. ")
                    .And.Contain(_connectionRefused));
        }
    }

    [TestCase(_hashString, _hashString, true)]
    [TestCase(_hashString, _upperCaseHashString, true)]
    [TestCase(_hashString, "98ad2e3a694dfc69571c25241bd4042b94a55cf5", false)]
    public void IsSameTorrent_WhenGivenALookedUpAndAnAddedTorrent_TellsWhetherTheyAreOne(
        string foundHashString,
        string addedHashString,
        bool expected)
    {
        var found = new TransmissionTorrentGetResponseItem { HashString = foundHashString };
        var added = new TransmissionTorrentAddResponseItem { HashString = addedHashString, Name = "TV Show 1" };

        Assert.That(TransmissionClientWrapper.IsSameTorrent(found, added), Is.EqualTo(expected));
    }

    private static Func<HttpRequestMessage, HttpResponseMessage> Json(string body) =>
        _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) };

    private static Task<TransmissionAddTorrentOutcome> AddAsync(Func<HttpRequestMessage, HttpResponseMessage> answer) =>
        CallAsync(answer, static w => w.AddTorrentUsingMagnetAsync(_magnetUri, "/tvshows", CancellationToken.None));

    private static Task<TransmissionGetTorrentOutcome> GetAsync(
        Func<HttpRequestMessage, HttpResponseMessage> answer,
        string requested = _hashString) =>
        CallAsync(answer, w => w.GetTorrentAsync(requested, CancellationToken.None));

    private static Func<HttpRequestMessage, HttpResponseMessage> Torrents(params string[] hashJsons)
    {
        var torrents = string.Join(
            ',',
            hashJsons.Select(static hashJson => $"{{\"hashString\":{hashJson},\"name\":\"TV Show 1\"}}"));

        return Json($$"""{"arguments":{"torrents":[{{torrents}}]},"result":"success"}""");
    }

    private static string UnexpectedLookupError(string requested) =>
        $"Could not get a torrent with hash '{requested}' from Transmission: its response does not name exactly that torrent by a valid hash.";

    private static Task<TransmissionRemoveTorrentOutcome> RemoveAsync(
        Func<HttpRequestMessage, HttpResponseMessage> answer) =>
        CallAsync(answer, static w => w.RemoveTorrentAsync(_hashString, false, CancellationToken.None));

    private static async Task<TOutcome> CallAsync<TOutcome>(
        Func<HttpRequestMessage, HttpResponseMessage> answer,
        Func<TransmissionClientWrapper, Task<TOutcome>> call)
    {
        using var handler = new SequencedHttpMessageHandler();
        handler.Enqueue(answer);

        var options = new FakeOptionsMonitor<TransmissionClientOptions>(new()
        {
            BaseAddress = "http://transmission:9091",
            RpcEndpointAddressSuffix = "/transmission/rpc",
        });

        using var httpClient = new HttpClient(handler) { BaseAddress = new(options.CurrentValue.BaseAddress) };

        return await call(new TransmissionClientWrapper(new TransmissionClient(options, httpClient))).ConfigureAwait(false);
    }
}
