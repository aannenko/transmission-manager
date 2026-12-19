using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Time.Testing;
using System.Collections.Concurrent;
using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using TransmissionManager.Api.Common.Constants;
using TransmissionManager.Api.Common.Dto.Torrents;
using TransmissionManager.Api.Common.Dto.Transmission;
using TransmissionManager.Api.IntegrationTests.Helpers;
using TransmissionManager.Api.Services.Background;
using TransmissionManager.Api.Services.Concurrency;
using TransmissionManager.Database.Models;
using TransmissionManager.Database.Services;
using TransmissionManager.TorrentSources.JsonPointer;
using TransmissionManager.TorrentSources.WebPage;
using TransmissionManager.Transmission.Services;
using DbSourceKind = TransmissionManager.Database.Dto.TorrentSourceKind;

namespace TransmissionManager.Api.IntegrationTests.Torrents;

[Parallelizable(ParallelScope.All)]
internal sealed class TorrentMutationInterleavingTests
{
    private const string _hashA = "1f0c9d1e2a3b4c5d6e7f8091a2b3c4d5e6f70812";
    private const string _hashB = "2e1d0c9b8a7f6e5d4c3b2a1908f7e6d5c4b3a291";
    private const string _hashZ = "3d2c1b0a9f8e7d6c5b4a3928170f6e5d4c3b2a19";
    private const string _magnetA = $"magnet:?xt=urn:btih:{_hashA}&dn=Show+A";
    private const string _magnetB = $"magnet:?xt=urn:btih:{_hashB}&dn=Show+B";
    private const string _pageA = "https://torrenttracker.com/forum/viewtopic.php?t=2000001";
    private const string _pageB = "https://torrenttracker.com/forum/viewtopic.php?t=2000002";
    private const string _pageC = "https://torrenttracker.com/forum/viewtopic.php?t=2000003";
    private const string _jsonSourceA = "https://torrenttracker.com/v1/topics#/result/0";

    private static readonly string _torrentAddress = $"{EndpointAddresses.Torrents}/1";
    private static readonly TimeSpan _guard = TimeSpan.FromSeconds(30);

    [TestCase(DeleteTorrentByIdType.Local)]
    [TestCase(DeleteTorrentByIdType.LocalAndTransmissionAndData)]
    public async Task RefreshTorrentByIdAsync_WhenTheTorrentIsDeletedDuringTheSourceFetch_ReturnsNotFoundWithoutAddingIt(
        DeleteTorrentByIdType deleteType)
    {
        var host = CreateHostWithTorrentA(_magnetA);
        await using var hostAwaiter = host.ConfigureAwait(false);
        var sourceFetch = host.PauseAt(_pageA);

        var refresh = host.StartRefresh();
        await sourceFetch.Reached.ConfigureAwait(false);

        using var deleteResponse = await host.StartDelete(deleteType).ConfigureAwait(false);

        sourceFetch.Release();
        using var refreshResponse = await refresh.ConfigureAwait(false);
        var problem = await ReadProblemAsync(refreshResponse).ConfigureAwait(false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(deleteResponse.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            Assert.That(refreshResponse.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(problem.Errors["id"], Is.EqualTo(["The torrent has been removed by another client."]));
            Assert.That(host.Transmission.Calls, Has.None.Matches<TransmissionCall>(static call => call.Method == "torrent-add"));
            Assert.That(host.Transmission.Holds(_hashA), Is.EqualTo(deleteType is DeleteTorrentByIdType.Local));
        }
    }

    [Test]
    public async Task RefreshTorrentByIdAsync_WhenADeleteHoldsTheLock_WaitsAndReturnsNotFoundWithoutAddingIt()
    {
        var host = CreateHostWithTorrentA(_magnetA);
        await using var hostAwaiter = host.ConfigureAwait(false);
        var removal = host.PauseAt($"torrent-remove {_hashA}");

        var delete = host.StartDelete(DeleteTorrentByIdType.LocalAndTransmission);
        await removal.Reached.ConfigureAwait(false);

        var refresh = host.StartRefresh();
        await host.ExpectContentionAsync(refresh).ConfigureAwait(false);

        removal.Release();
        using var deleteResponse = await delete.ConfigureAwait(false);
        using var refreshResponse = await refresh.ConfigureAwait(false);
        var problem = await ReadProblemAsync(refreshResponse).ConfigureAwait(false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(deleteResponse.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            Assert.That(refreshResponse.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(problem.Errors["id"], Is.EqualTo(["The torrent has been removed by another client."]));
            Assert.That(host.Transmission.Calls, Has.None.Matches<TransmissionCall>(static call => call.Method == "torrent-add"));
            Assert.That(host.Transmission.Holds(_hashA), Is.False);
        }
    }

    [TestCase(DeleteTorrentByIdType.Local)]
    [TestCase(DeleteTorrentByIdType.LocalAndTransmissionAndData)]
    public async Task DeleteTorrentByIdAsync_WhenARefreshIsRepointingTheTorrent_WaitsAndReturnsConflictWithoutRemovingIt(
        DeleteTorrentByIdType deleteType)
    {
        var host = CreateHostWithTorrentA(_magnetB);
        await using var hostAwaiter = host.ConfigureAwait(false);
        var torrentAdd = host.PauseAt($"torrent-add {_magnetB}");

        var refresh = host.StartRefresh();
        await torrentAdd.Reached.ConfigureAwait(false);

        var delete = host.StartDelete(deleteType);
        await host.ExpectContentionAsync(delete).ConfigureAwait(false);

        torrentAdd.Release();
        using var refreshResponse = await refresh.ConfigureAwait(false);
        using var deleteResponse = await delete.ConfigureAwait(false);
        var refreshed = await refreshResponse.Content
            .ReadFromJsonAsync<RefreshTorrentByIdResponse>()
            .ConfigureAwait(false);

        var problem = await ReadProblemAsync(deleteResponse).ConfigureAwait(false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(refreshResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(refreshed?.TorrentDto.HashString, Is.EqualTo(_hashB));
            Assert.That(deleteResponse.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(problem.Errors["version"], Is.EqualTo(["The torrent has been modified by another client."]));
            Assert.That(ReadCurrentVersion(problem), Is.EqualTo(2));
            Assert.That(
                host.Transmission.Calls.Where(static call => call.Method == "torrent-remove").Select(static call => call.Target),
                Is.EqualTo([_hashA]));
            Assert.That(host.Transmission.Holds(_hashA), Is.False);
            Assert.That(host.Transmission.Holds(_hashB), Is.True);
        }
    }

    [Test]
    public async Task AddTorrentAsync_WhenARefreshIsReleasingTheSameHash_WaitsAndAddsTheTorrentBack()
    {
        var host = CreateHostWithTorrentA(_magnetB);
        await using var hostAwaiter = host.ConfigureAwait(false);
        host.Serve(_pageC, _magnetA);
        var removal = host.PauseAt($"torrent-remove {_hashA}");

        var refresh = host.StartRefresh();
        await removal.Reached.ConfigureAwait(false);

        var add = host.StartAdd();
        await host.ExpectContentionAsync(add).ConfigureAwait(false);

        removal.Release();
        using var refreshResponse = await refresh.ConfigureAwait(false);
        using var addResponse = await add.ConfigureAwait(false);
        var added = await addResponse.Content.ReadFromJsonAsync<AddTorrentResponse>().ConfigureAwait(false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(refreshResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(addResponse.StatusCode, Is.EqualTo(HttpStatusCode.Created));
            Assert.That(added?.TorrentDto.HashString, Is.EqualTo(_hashA));
            Assert.That(added?.TransmissionResult, Is.EqualTo(TransmissionAddResult.Added));
            Assert.That(host.Transmission.Holds(_hashA), Is.True);
            Assert.That(host.Transmission.Holds(_hashB), Is.True);
        }
    }

    [Test]
    public async Task AddTorrentAsync_WhileInsertingAHashThatAWaitingRefreshWillRelease_ReturnsConflict()
    {
        var host = CreateHostWithTorrentA(_magnetB);
        await using var hostAwaiter = host.ConfigureAwait(false);
        host.Serve(_pageC, _magnetA);
        var sourceFetch = host.PauseAt(_pageA);
        var insert = host.PauseAt("INSERT");

        var refresh = host.StartRefresh();
        await sourceFetch.Reached.ConfigureAwait(false);

        var add = host.StartAdd();
        await insert.Reached.ConfigureAwait(false);

        sourceFetch.Release();
        await host.ExpectContentionAsync(refresh).ConfigureAwait(false);

        insert.Release();
        using var addResponse = await add.ConfigureAwait(false);
        using var refreshResponse = await refresh.ConfigureAwait(false);
        var problem = await ReadProblemAsync(addResponse).ConfigureAwait(false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(addResponse.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(problem.Errors["torrent"], Is.EqualTo(["A torrent with the same URI or hash already exists."]));
            Assert.That(refreshResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(host.Transmission.Holds(_hashA), Is.False);
            Assert.That(host.Transmission.Holds(_hashB), Is.True);
        }
    }

    [Test]
    public async Task RefreshTorrentByIdAsync_WhenAnotherRefreshIsReleasingTheHashItsSourceServes_WaitsAndAddsTheTorrentBack()
    {
        var adoptingTorrent = CreateTorrent(_hashZ, "Show Z");
        adoptingTorrent.SourceUri = _pageB;
        var host = new InterleavingTestHost(
            [CreateTorrent(_hashA, "Show A"), adoptingTorrent],
            (_hashA, "Show A"),
            (_hashB, "Show B"),
            (_hashZ, "Show Z"));

        await using var hostAwaiter = host.ConfigureAwait(false);
        host.Serve(_pageA, _magnetB);
        host.Serve(_pageB, _magnetA);
        var removal = host.PauseAt($"torrent-remove {_hashA}");

        var releasing = host.StartRefresh(1);
        await removal.Reached.ConfigureAwait(false);

        var adopting = host.StartRefresh(2);
        await host.ExpectContentionAsync(adopting).ConfigureAwait(false);

        removal.Release();
        using var releasingResponse = await releasing.ConfigureAwait(false);
        using var adoptingResponse = await adopting.ConfigureAwait(false);
        var released = await releasingResponse.Content
            .ReadFromJsonAsync<RefreshTorrentByIdResponse>()
            .ConfigureAwait(false);

        var adopted = await adoptingResponse.Content
            .ReadFromJsonAsync<RefreshTorrentByIdResponse>()
            .ConfigureAwait(false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(releasingResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(released?.TorrentDto.HashString, Is.EqualTo(_hashB));
            Assert.That(released?.TransmissionResult, Is.EqualTo(TransmissionAddResult.Duplicate));
            Assert.That(adoptingResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(adopted?.TorrentDto.HashString, Is.EqualTo(_hashA));
            Assert.That(adopted?.TransmissionResult, Is.EqualTo(TransmissionAddResult.Added));
            Assert.That(
                host.Transmission.Calls.Where(static call => call.Method == "torrent-remove").Select(static call => call.Target),
                Is.EqualTo([_hashA, _hashZ]));
            Assert.That(host.Transmission.Holds(_hashA), Is.True);
            Assert.That(host.Transmission.Holds(_hashB), Is.True);
            Assert.That(host.Transmission.Holds(_hashZ), Is.False);
        }
    }

    [Test]
    public async Task RefreshTorrentByIdAsync_WhenTheSourceServesAHashAnotherTorrentHolds_ReturnsConflictWithoutRemovingEitherTorrent()
    {
        var holdingTorrent = CreateTorrent(_hashB, "Show B");
        holdingTorrent.SourceUri = _pageB;
        var host = new InterleavingTestHost(
            [CreateTorrent(_hashA, "Show A"), holdingTorrent],
            (_hashA, "Show A"),
            (_hashB, "Show B"));

        await using var hostAwaiter = host.ConfigureAwait(false);
        host.Serve(_pageA, _magnetB);

        using var response = await host.StartRefresh(1).ConfigureAwait(false);
        var problem = await ReadProblemAsync(response).ConfigureAwait(false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(problem.Errors["torrent"], Is.EqualTo(["A torrent with the same URI or hash already exists."]));
            Assert.That(
                host.Transmission.Calls.Where(static call => call.Method == "torrent-add").Select(static call => call.Target),
                Is.EqualTo([_magnetB]));
            Assert.That(host.Transmission.Calls, Has.None.Matches<TransmissionCall>(static call => call.Method == "torrent-remove"));
            Assert.That(host.Transmission.Holds(_hashA), Is.True);
            Assert.That(host.Transmission.Holds(_hashB), Is.True);
        }
    }

    [Test]
    public async Task UpdateTorrentByIdAsync_WhenTheTorrentIsBeingDeleted_WaitsAndReturnsNotFound()
    {
        var host = CreateHostWithTorrentA(_magnetA);
        await using var hostAwaiter = host.ConfigureAwait(false);
        var rowDelete = host.PauseAt("DELETE");

        var delete = host.StartDelete(DeleteTorrentByIdType.LocalAndTransmission);
        await rowDelete.Reached.ConfigureAwait(false);

        var update = host.StartUpdate(new() { DownloadDir = "/movies" });
        await host.ExpectContentionAsync(update).ConfigureAwait(false);

        rowDelete.Release();
        using var deleteResponse = await delete.ConfigureAwait(false);
        using var updateResponse = await update.ConfigureAwait(false);
        var problem = await ReadProblemAsync(updateResponse).ConfigureAwait(false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(deleteResponse.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            Assert.That(updateResponse.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(problem.Errors["id"], Is.EqualTo(["No such torrent."]));
            Assert.That(host.Transmission.Holds(_hashA), Is.False);
        }
    }

    [Test]
    public async Task DeleteTorrentByIdAsync_WhenCancelledAfterRemovingTheTorrentFromTransmission_LeavesTheRowAndLetsTheNextWriterIn()
    {
        var host = CreateHostWithTorrentA(_magnetA);
        await using var hostAwaiter = host.ConfigureAwait(false);
        var rowDelete = host.PauseAt("DELETE");
        using var cancellation = new CancellationTokenSource();

        var delete = host.StartDelete(DeleteTorrentByIdType.LocalAndTransmission, cancellation.Token);
        await rowDelete.Reached.ConfigureAwait(false);

        var update = host.StartUpdate(new() { DownloadDir = "/movies" });
        await host.ExpectContentionAsync(update).ConfigureAwait(false);

        await cancellation.CancelAsync().ConfigureAwait(false);
        await Assert.ThatAsync(() => delete, Throws.InstanceOf<OperationCanceledException>()).ConfigureAwait(false);

        using var updateResponse = await update.ConfigureAwait(false);
        var torrent = await host.Client.GetFromJsonAsync<TorrentDto>(_torrentAddress).ConfigureAwait(false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(updateResponse.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            Assert.That(torrent?.DownloadDir, Is.EqualTo("/movies"));
            Assert.That(host.Transmission.Holds(_hashA), Is.False);
            Assert.That(host.Transmission.Calls, Has.None.Matches<TransmissionCall>(static call => call.Method == "torrent-add"));
        }
    }

    [TestCase("[a-f0-9]{40}", null)]
    [TestCase(null, "magnet:?xt=urn:btih:{0}")]
    public async Task RefreshTorrentByIdAsync_WhenTheSourceSettingsChangeDuringTheSourceFetch_ReturnsConflictWithoutAdding(
        string? magnetRegexPattern,
        string? jsonValueFormat)
    {
        var host = CreateHostWithJsonTorrentA();
        await using var hostAwaiter = host.ConfigureAwait(false);
        var sourceFetch = host.PauseAt(_jsonSourceA);

        var refresh = host.StartRefresh();
        await sourceFetch.Reached.ConfigureAwait(false);

        using var updateResponse = await host
            .StartUpdate(new() { MagnetRegexPattern = magnetRegexPattern, JsonValueFormat = jsonValueFormat })
            .ConfigureAwait(false);

        sourceFetch.Release();
        using var refreshResponse = await refresh.ConfigureAwait(false);
        var problem = await ReadProblemAsync(refreshResponse).ConfigureAwait(false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(updateResponse.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            Assert.That(refreshResponse.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(problem.Errors["version"], Is.EqualTo(["The torrent has been modified by another client."]));
            Assert.That(ReadCurrentVersion(problem), Is.EqualTo(2));
            Assert.That(host.Transmission.Calls, Has.None.Matches<TransmissionCall>(static call => call.Method == "torrent-add"));
        }
    }

    [Test]
    public async Task RefreshTorrentByIdAsync_WhenOtherRefreshesRepointTheTorrentAwayAndBackDuringItsSourceFetch_ReturnsConflictWithoutAdding()
    {
        var host = CreateHostWithTorrentA(_magnetA);
        await using var hostAwaiter = host.ConfigureAwait(false);
        var sourceFetch = host.PauseAt(_pageA);

        var refresh = host.StartRefresh();
        await sourceFetch.Reached.ConfigureAwait(false);

        host.Serve(_pageA, _magnetB);
        using var awayResponse = await host.StartRefresh().ConfigureAwait(false);

        host.Serve(_pageA, _magnetA);
        using var backResponse = await host.StartRefresh().ConfigureAwait(false);

        sourceFetch.Release();
        using var refreshResponse = await refresh.ConfigureAwait(false);
        var problem = await ReadProblemAsync(refreshResponse).ConfigureAwait(false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(awayResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(backResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(refreshResponse.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(problem.Errors["version"], Is.EqualTo(["The torrent has been modified by another client."]));
            Assert.That(ReadCurrentVersion(problem), Is.EqualTo(3));
            Assert.That(
                host.Transmission.Calls.Where(static call => call.Method == "torrent-add").Select(static call => call.Target),
                Is.EqualTo([_magnetB, _magnetA]));
            Assert.That(host.Transmission.Holds(_hashA), Is.True);
            Assert.That(host.Transmission.Holds(_hashB), Is.False);
        }
    }

    [Test]
    public async Task RefreshTorrentByIdAsync_WhenTheDownloadDirChangesDuringTheSourceFetch_AddsToTheNewDir()
    {
        var host = CreateHostWithTorrentA(_magnetB);
        await using var hostAwaiter = host.ConfigureAwait(false);
        var sourceFetch = host.PauseAt(_pageA);

        var refresh = host.StartRefresh();
        await sourceFetch.Reached.ConfigureAwait(false);

        using var updateResponse = await host.StartUpdate(new() { DownloadDir = "/movies" }).ConfigureAwait(false);

        sourceFetch.Release();
        using var refreshResponse = await refresh.ConfigureAwait(false);
        var refreshed = await refreshResponse.Content
            .ReadFromJsonAsync<RefreshTorrentByIdResponse>()
            .ConfigureAwait(false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(updateResponse.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            Assert.That(refreshResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(refreshed?.TorrentDto.HashString, Is.EqualTo(_hashB));
            Assert.That(refreshed?.TorrentDto.DownloadDir, Is.EqualTo("/movies"));
            Assert.That(refreshed?.TorrentDto.Version, Is.EqualTo(3));
            Assert.That(
                host.Transmission.Calls,
                Has.One.EqualTo(new TransmissionCall("torrent-add", _magnetB, "/movies")));
        }
    }

    [Test]
    public async Task RefreshTorrentByIdAsync_WhileLookingUpTheTorrentAndFetchingItsSource_LeavesTheLockFree()
    {
        var host = CreateHostWithTorrentA(_magnetA);
        await using var hostAwaiter = host.ConfigureAwait(false);
        var lookup = host.PauseAt($"torrent-get {_hashA}");
        var sourceFetch = host.PauseAt(_pageA);

        var refresh = host.StartRefresh();

        await lookup.Reached.ConfigureAwait(false);
        var isFreeDuringLookup = host.IsLockFree();
        lookup.Release();

        await sourceFetch.Reached.ConfigureAwait(false);
        var isFreeDuringFetch = host.IsLockFree();
        sourceFetch.Release();

        using var refreshResponse = await refresh.ConfigureAwait(false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(isFreeDuringLookup, Is.True);
            Assert.That(isFreeDuringFetch, Is.True);
            Assert.That(refreshResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        }
    }

    [Test]
    public async Task AddTorrentAsync_WhileFetchingTheSource_LeavesTheLockFree()
    {
        var host = new InterleavingTestHost([]);
        await using var hostAwaiter = host.ConfigureAwait(false);
        host.Serve(_pageC, _magnetA);
        var sourceFetch = host.PauseAt(_pageC);

        var add = host.StartAdd();
        await sourceFetch.Reached.ConfigureAwait(false);
        var isFree = host.IsLockFree();
        sourceFetch.Release();

        using var addResponse = await add.ConfigureAwait(false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(isFree, Is.True);
            Assert.That(addResponse.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        }
    }

    [Test]
    public async Task UpdateTorrentNameAsync_WhilePollingTransmission_LeavesTheLockFree()
    {
        var host = new InterleavingTestHost([CreateTorrent(_hashA, _hashA)], (_hashA, "Show A"));
        await using var hostAwaiter = host.ConfigureAwait(false);
        var poll = host.PauseAt($"torrent-get {_hashA}");

        var nameUpdate = host.StartNameUpdate();
        var isFreeBeforePoll = host.IsLockFree();
        host.Time.Advance(TimeSpan.FromSeconds(1));
        await poll.Reached.ConfigureAwait(false);
        var isFreeDuringPoll = host.IsLockFree();
        poll.Release();

        await nameUpdate.ConfigureAwait(false);
        var torrent = await host.Client.GetFromJsonAsync<TorrentDto>(_torrentAddress).ConfigureAwait(false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(isFreeBeforePoll, Is.True);
            Assert.That(isFreeDuringPoll, Is.True);
            Assert.That(torrent?.Name, Is.EqualTo("Show A"));
        }
    }

    [Test]
    public async Task UpdateTorrentByIdAsync_WhileWritingTheRow_HoldsTheLock()
    {
        var host = CreateHostWithTorrentA(_magnetA);
        await using var hostAwaiter = host.ConfigureAwait(false);
        var rowUpdate = host.PauseAt("UPDATE");

        var update = host.StartUpdate(new() { DownloadDir = "/movies" });
        await rowUpdate.Reached.ConfigureAwait(false);
        var isFree = host.IsLockFree();
        rowUpdate.Release();

        using var updateResponse = await update.ConfigureAwait(false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(isFree, Is.False);
            Assert.That(updateResponse.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        }
    }

    [Test]
    public async Task UpdateTorrentNameAsync_WhileWritingTheRow_HoldsTheLock()
    {
        var host = new InterleavingTestHost([CreateTorrent(_hashA, _hashA)], (_hashA, "Show A"));
        await using var hostAwaiter = host.ConfigureAwait(false);
        var rowUpdate = host.PauseAt("UPDATE");

        var nameUpdate = host.StartNameUpdate();
        host.Time.Advance(TimeSpan.FromSeconds(1));
        await rowUpdate.Reached.ConfigureAwait(false);
        var isFree = host.IsLockFree();
        rowUpdate.Release();

        await nameUpdate.ConfigureAwait(false);
        var torrent = await host.Client.GetFromJsonAsync<TorrentDto>(_torrentAddress).ConfigureAwait(false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(isFree, Is.False);
            Assert.That(torrent?.Name, Is.EqualTo("Show A"));
        }
    }

    [Test]
    public async Task GetRequiredService_WhenTheMutationLockIsResolvedInTwoScopes_ReturnsOneInstance()
    {
        var factory = new TestWebApplicationFactory<Program>([], null, null);
        await using var factoryAwaiter = factory.ConfigureAwait(false);
        using var first = factory.Services.CreateScope();
        using var second = factory.Services.CreateScope();

        Assert.That(
            first.ServiceProvider.GetRequiredService<ITorrentMutationLock>(),
            Is.SameAs(second.ServiceProvider.GetRequiredService<ITorrentMutationLock>()));
    }

    private static InterleavingTestHost CreateHostWithTorrentA(string servedMagnet)
    {
        var host = new InterleavingTestHost([CreateTorrent(_hashA, "Show A")], (_hashA, "Show A"));
        host.Serve(_pageA, servedMagnet);
        return host;
    }

    private static InterleavingTestHost CreateHostWithJsonTorrentA()
    {
        var torrent = CreateTorrent(_hashA, "Show A");
        torrent.SourceUri = _jsonSourceA;
        torrent.SourceKind = DbSourceKind.JsonPointer;
        torrent.MagnetRegexPattern = "[0-9a-f]{40}";
        torrent.JsonValueFormat = "magnet:?xt=urn:btih:{0}&dn=Show+A";

        var host = new InterleavingTestHost([torrent], (_hashA, "Show A"));
        host.ServeJson(_jsonSourceA, $$"""{"result":["{{_hashA}}"]}""");
        return host;
    }

    private static Torrent CreateTorrent(string hashString, string name)
    {
        return new()
        {
            Id = default,
            HashString = hashString,
            Name = name,
            SourceUri = _pageA,
            SourceKind = DbSourceKind.WebPage,
            DownloadDir = "/tvshows",
            RefreshDate = new(2024, 1, 2, 3, 4, 5, DateTimeKind.Utc),
            Version = 1,
        };
    }

    private static async Task<HttpValidationProblemDetails> ReadProblemAsync(HttpResponseMessage response)
    {
        var problem = await response.Content.ReadFromJsonAsync<HttpValidationProblemDetails>().ConfigureAwait(false);
        Assert.That(problem, Is.Not.Null);
        return problem!;
    }

    private static long ReadCurrentVersion(HttpValidationProblemDetails problem) =>
        ((JsonElement)problem.Extensions["currentVersion"]!).GetInt64();

    /// <remarks>
    /// The clock is fake, so no resilience timeout can fire while a request is paused. That clock would also
    /// keep the resilience pipelines waiting forever on disposal for a request still in flight, so disposal
    /// releases every pause and waits for the operations this started before stopping the app.
    /// </remarks>
    private sealed class InterleavingTestHost : ITorrentMutationLock, IDbCommandInterceptor, IAsyncDisposable
    {
#pragma warning disable CA2213 // Disposable fields should be disposed - DisposeAsync disposes it inside Task.Run, which the analyzer does not follow
        private readonly TestWebApplicationFactory<Program> _factory;
#pragma warning restore CA2213
        private readonly IServiceProvider _services;
        private readonly TorrentMutationLock _lock = new();
        private readonly TaskCompletionSource _contended = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly ConcurrentDictionary<string, Pause> _pauses = new();
        private readonly ConcurrentDictionary<string, string> _sources = new();
        private readonly List<Task> _operations = [];

        public InterleavingTestHost(Torrent[] torrents, params (string HashString, string Name)[] transmissionTorrents)
        {
            Transmission = new(HoldIfPausedAsync, transmissionTorrents);
            _factory = new(torrents, null, null);
            var app = _factory.WithWebHostBuilder(builder => builder.ConfigureServices(ConfigureServices));
            Client = app.CreateClient();
            _services = app.Services;
        }

        public FakeTransmission Transmission { get; }

        public FakeTimeProvider Time { get; } = new();

        public HttpClient Client { get; }

        public void Serve(string pageAddress, string magnet) =>
            _sources[pageAddress] = string.Format(null, TestData.WebPages.WebPageHtmlFormat, magnet);

        public void ServeJson(string sourceAddress, string document) => _sources[sourceAddress] = document;

        /// <summary>
        /// Holds the first request to reach <paramref name="checkpoint"/> until released: a Transmission call,
        /// such as <c>torrent-remove {hash}</c>, after it is recorded and before it takes effect; a torrent
        /// source's address; or a SQL statement's first word, such as <c>DELETE</c>.
        /// </summary>
        public Pause PauseAt(string checkpoint) => _pauses.GetOrAdd(checkpoint, static _ => new());

        public Task<HttpResponseMessage> StartRefresh(long id = 1) =>
            Track(Client.PostAsync($"{EndpointAddresses.Torrents}/{id}", null));

        public Task<HttpResponseMessage> StartDelete(
            DeleteTorrentByIdType deleteType,
            CancellationToken cancellationToken = default) =>
            Track(Client.DeleteAsync($"{_torrentAddress}?version=1&deleteType={deleteType}", cancellationToken));

        public Task<HttpResponseMessage> StartUpdate(UpdateTorrentByIdRequest request) =>
            Track(Client.PatchAsJsonAsync($"{_torrentAddress}?version=1", request));

        public Task<HttpResponseMessage> StartAdd()
        {
            var request = new AddTorrentRequest { SourceUri = new(_pageC), DownloadDir = "/tvshows" };
            return Track(Client.PostAsJsonAsync(EndpointAddresses.Torrents, request));
        }

        public Task StartNameUpdate()
        {
            var updater = _services.GetRequiredService<BackgroundTorrentUpdateService>();
            return Track(updater.UpdateTorrentNameAsync(1, _hashA, _hashA, 1));
        }

        public async Task ExpectContentionAsync(Task operation)
        {
            var first = await Task.WhenAny(_contended.Task, operation).WaitAsync(_guard).ConfigureAwait(false);
            Assert.That(first, Is.SameAs(_contended.Task), "The operation did not wait for the lock.");
        }

        public bool IsLockFree()
        {
            var entering = _lock.EnterAsync(CancellationToken.None).AsTask();
            _operations.Add(ReleaseWhenEnteredAsync(entering));
            return entering.IsCompletedSuccessfully;

            static async Task ReleaseWhenEnteredAsync(Task<SemaphoreSlimHandle> entering) =>
                (await entering.ConfigureAwait(false)).Dispose();
        }

        public async ValueTask DisposeAsync()
        {
            foreach (var pause in _pauses.Values)
                pause.Release();

            var operations = Task.WhenAll(_operations);
            await operations.WaitAsync(_guard).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            var drained = operations.IsCompleted;

            // The factory's disposal ends in a blocking Host.Dispose, so it starts off this thread to stay guarded.
            var disposal = Task.Run(() => _factory.DisposeAsync().AsTask());
            await disposal.WaitAsync(_guard).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

            if (!drained || !disposal.IsCompletedSuccessfully)
                Assert.Warn("The test host did not stop cleanly.");
        }

        ValueTask<SemaphoreSlimHandle> ITorrentMutationLock.EnterAsync(CancellationToken cancellationToken)
        {
            var entering = _lock.EnterAsync(cancellationToken);
            if (!entering.IsCompleted)
                _ = _contended.TrySetResult();

            return entering;
        }

        ValueTask<InterceptionResult<DbDataReader>> IDbCommandInterceptor.ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken) =>
            HoldAtStatementAsync(command, result, cancellationToken);

        ValueTask<InterceptionResult<int>> IDbCommandInterceptor.NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken) =>
            HoldAtStatementAsync(command, result, cancellationToken);

        private void ConfigureServices(IServiceCollection services)
        {
            _ = services.PostConfigure(nameof(TransmissionClient), (HttpClientFactoryOptions options) =>
                options.HttpMessageHandlerBuilderActions.Add(builder =>
                    builder.PrimaryHandler = new Handler(Transmission.AnswerAsync)));

            _ = services.PostConfigure(nameof(TorrentWebPageClient), (HttpClientFactoryOptions options) =>
                options.HttpMessageHandlerBuilderActions.Add(builder =>
                    builder.PrimaryHandler = new Handler(AnswerSourceAsync)));

            _ = services.PostConfigure(nameof(TorrentJsonPointerClient), (HttpClientFactoryOptions options) =>
                options.HttpMessageHandlerBuilderActions.Add(builder =>
                    builder.PrimaryHandler = new Handler(AnswerSourceAsync)));

            _ = services.ConfigureDbContext<AppDbContext>(options => options.AddInterceptors(this));
            _ = services.Replace(ServiceDescriptor.Singleton<ITorrentMutationLock>(this));
            _ = services.Replace(ServiceDescriptor.Singleton<TimeProvider>(Time));
        }

        private Task<T> Track<T>(Task<T> operation)
        {
            _operations.Add(operation);
            return operation.WaitAsync(_guard);
        }

        private Task Track(Task operation)
        {
            _operations.Add(operation);
            return operation.WaitAsync(_guard);
        }

        private Task HoldIfPausedAsync(string checkpoint, CancellationToken cancellationToken) =>
            _pauses.TryGetValue(checkpoint, out var pause) ? pause.HoldAsync(cancellationToken) : Task.CompletedTask;

        private async ValueTask<T> HoldAtStatementAsync<T>(DbCommand command, T result, CancellationToken cancellationToken)
        {
            var text = command.CommandText.AsSpan().TrimStart();
            var end = text.IndexOfAny(' ', '\r', '\n');
            var statement = (end < 0 ? text : text[..end]).ToString();
            await HoldIfPausedAsync(statement, cancellationToken).ConfigureAwait(false);
            return result;
        }

        private async Task<HttpResponseMessage> AnswerSourceAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var sourceAddress = request.RequestUri!.ToString();
            await HoldIfPausedAsync(sourceAddress, cancellationToken).ConfigureAwait(false);
            return new(HttpStatusCode.OK) { Content = new StringContent(_sources[sourceAddress]) };
        }
    }

    private sealed class FakeTransmission(
        Func<string, CancellationToken, Task> holdIfPaused,
        (string HashString, string Name)[] torrents)
    {
        private static readonly Dictionary<string, (string HashString, string Name)> _magnets = new()
        {
            [_magnetA] = (_hashA, "Show A"),
            [_magnetB] = (_hashB, "Show B"),
        };

        private readonly Lock _lock = new();
        private readonly Dictionary<string, string> _torrents = torrents.ToDictionary(
            static torrent => torrent.HashString,
            static torrent => torrent.Name,
            StringComparer.OrdinalIgnoreCase);

        private readonly List<TransmissionCall> _calls = [];

        public IReadOnlyList<TransmissionCall> Calls
        {
            get
            {
                lock (_lock)
                    return [.. _calls];
            }
        }

        public bool Holds(string hashString)
        {
            lock (_lock)
                return _torrents.ContainsKey(hashString);
        }

        public async Task<HttpResponseMessage> AnswerAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var call = await ReadCallAsync(request, cancellationToken).ConfigureAwait(false);

            Task hold;
            lock (_lock)
            {
                _calls.Add(call);
                hold = holdIfPaused($"{call.Method} {call.Target}", cancellationToken);
            }

            await hold.ConfigureAwait(false);

            string body;
            lock (_lock)
                body = Apply(call);

            return new(HttpStatusCode.OK) { Content = new StringContent(body) };
        }

        private static async Task<TransmissionCall> ReadCallAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var body = await request.Content!.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            using var document = JsonDocument.Parse(body);
            var method = document.RootElement.GetProperty("method").GetString()!;
            var arguments = document.RootElement.GetProperty("arguments");

            return method == "torrent-add"
                ? new(method, arguments.GetProperty("filename").GetString()!, arguments.GetProperty("download-dir").GetString())
                : new(method, arguments.GetProperty("ids")[0].GetString()!);
        }

        private string Apply(TransmissionCall call)
        {
            switch (call.Method)
            {
                case "torrent-get":
                    return _torrents.TryGetValue(call.Target, out var name)
                        ? string.Format(null, TestData.Transmission.GetOneTorrentResponseBodyFormat, "/tvshows", call.Target, name)
                        : TestData.Transmission.GetOneTorrentNotFoundResponseBody;

                case "torrent-add":
                    var (hashString, magnetName) = _magnets[call.Target];
                    var format = _torrents.TryAdd(hashString, magnetName)
                        ? TestData.Transmission.AddTorrentAddedResponseBodyFormat
                        : TestData.Transmission.AddTorrentDuplicateResponseBodyFormat;

                    return string.Format(null, format, hashString, 1, _torrents[hashString]);

                case "torrent-remove":
                    _ = _torrents.Remove(call.Target);
                    return TestData.Transmission.DeleteTorrentResponseBody;

                default:
                    throw new InvalidOperationException($"Unexpected Transmission method '{call.Method}'.");
            }
        }
    }

    private sealed class Pause
    {
        private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Reached => _reached.Task.WaitAsync(_guard);

        public void Release() => _released.TrySetResult();

        public Task HoldAsync(CancellationToken cancellationToken) =>
            _reached.TrySetResult() ? _released.Task.WaitAsync(cancellationToken) : Task.CompletedTask;
    }

    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> answer)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            answer(request, cancellationToken);
    }

    private sealed record TransmissionCall(string Method, string Target, string? DownloadDir = null);
}
