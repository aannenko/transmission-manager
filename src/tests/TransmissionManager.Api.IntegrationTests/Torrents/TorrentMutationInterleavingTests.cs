using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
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
using DbSourceKind = TransmissionManager.Database.Dto.TorrentSourceKind;

namespace TransmissionManager.Api.IntegrationTests.Torrents;

[Parallelizable(ParallelScope.All)]
internal sealed class TorrentMutationInterleavingTests
{
    private const string _hashA = "1f0c9d1e2a3b4c5d6e7f8091a2b3c4d5e6f70812";
    private const string _hashB = "2e1d0c9b8a7f6e5d4c3b2a1908f7e6d5c4b3a291";
    private const string _magnetA = $"magnet:?xt=urn:btih:{_hashA}&dn=Show+A";
    private const string _magnetB = $"magnet:?xt=urn:btih:{_hashB}&dn=Show+B";
    private const string _pageA = "https://torrentTracker.com/forum/viewtopic.php?t=2000001";
    private const string _pageC = "https://torrentTracker.com/forum/viewtopic.php?t=2000003";

    private static readonly string _torrentAddress = $"{EndpointAddresses.Torrents}/1";

    [TestCase(DeleteTorrentByIdType.Local)]
    [TestCase(DeleteTorrentByIdType.LocalAndTransmissionAndData)]
    public async Task RefreshTorrentByIdAsync_WhenTheTorrentIsDeletedDuringTheSourceFetch_ReturnsNotFoundWithoutAddingIt(
        DeleteTorrentByIdType deleteType)
    {
        var host = CreateHostWithTorrentA(_magnetA);
        await using var hostAwaiter = host.ConfigureAwait(false);
        var sourceFetch = host.Sources.PauseOn(_pageA);

        var refresh = host.Start(static client => client.PostAsync(_torrentAddress, null));
        await InterleavingTestHost.WithinGuard(sourceFetch.Reached).ConfigureAwait(false);

        using var deleteResponse = await InterleavingTestHost
            .WithinGuard(host.Start(client => client.DeleteAsync($"{_torrentAddress}?version=1&deleteType={deleteType}")))
            .ConfigureAwait(false);

        sourceFetch.Release();
        using var refreshResponse = await InterleavingTestHost.WithinGuard(refresh).ConfigureAwait(false);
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
        var removal = host.Transmission.PauseOn("torrent-remove", _hashA);

        var delete = host.Start(static client =>
            client.DeleteAsync($"{_torrentAddress}?version=1&deleteType=LocalAndTransmission"));
        await InterleavingTestHost.WithinGuard(removal.Reached).ConfigureAwait(false);

        var refresh = host.Start(static client => client.PostAsync(_torrentAddress, null));
        _ = await InterleavingTestHost
            .WithinGuard(Task.WhenAny(host.MutationLock.Contended, refresh))
            .ConfigureAwait(false);

        removal.Release();
        using var deleteResponse = await InterleavingTestHost.WithinGuard(delete).ConfigureAwait(false);
        using var refreshResponse = await InterleavingTestHost.WithinGuard(refresh).ConfigureAwait(false);
        var problem = await ReadProblemAsync(refreshResponse).ConfigureAwait(false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(host.MutationLock.Contended.IsCompleted, Is.True);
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
        var add = host.Transmission.PauseOn("torrent-add", _magnetB);

        var refresh = host.Start(static client => client.PostAsync(_torrentAddress, null));
        await InterleavingTestHost.WithinGuard(add.Reached).ConfigureAwait(false);

        var delete = host.Start(client => client.DeleteAsync($"{_torrentAddress}?version=1&deleteType={deleteType}"));
        _ = await InterleavingTestHost
            .WithinGuard(Task.WhenAny(host.MutationLock.Contended, delete))
            .ConfigureAwait(false);

        add.Release();
        using var refreshResponse = await InterleavingTestHost.WithinGuard(refresh).ConfigureAwait(false);
        using var deleteResponse = await InterleavingTestHost.WithinGuard(delete).ConfigureAwait(false);
        var refreshed = await refreshResponse.Content
            .ReadFromJsonAsync<RefreshTorrentByIdResponse>()
            .ConfigureAwait(false);

        var problem = await ReadProblemAsync(deleteResponse).ConfigureAwait(false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(host.MutationLock.Contended.IsCompleted, Is.True);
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
        host.Sources.Serve(_pageC, _magnetA);
        var removal = host.Transmission.PauseOn("torrent-remove", _hashA);

        var refresh = host.Start(static client => client.PostAsync(_torrentAddress, null));
        await InterleavingTestHost.WithinGuard(removal.Reached).ConfigureAwait(false);

        var add = host.Start(static client => client.PostAsJsonAsync(EndpointAddresses.Torrents, CreateAddRequest()));
        _ = await InterleavingTestHost
            .WithinGuard(Task.WhenAny(host.MutationLock.Contended, add))
            .ConfigureAwait(false);

        removal.Release();
        using var refreshResponse = await InterleavingTestHost.WithinGuard(refresh).ConfigureAwait(false);
        using var addResponse = await InterleavingTestHost.WithinGuard(add).ConfigureAwait(false);
        var added = await addResponse.Content.ReadFromJsonAsync<AddTorrentResponse>().ConfigureAwait(false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(host.MutationLock.Contended.IsCompleted, Is.True);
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
        host.Sources.Serve(_pageC, _magnetA);
        var sourceFetch = host.Sources.PauseOn(_pageA);
        var insert = host.Sql.PauseOn("INSERT");

        var refresh = host.Start(static client => client.PostAsync(_torrentAddress, null));
        await InterleavingTestHost.WithinGuard(sourceFetch.Reached).ConfigureAwait(false);

        var add = host.Start(static client => client.PostAsJsonAsync(EndpointAddresses.Torrents, CreateAddRequest()));
        await InterleavingTestHost.WithinGuard(insert.Reached).ConfigureAwait(false);

        sourceFetch.Release();
        _ = await InterleavingTestHost
            .WithinGuard(Task.WhenAny(host.MutationLock.Contended, refresh))
            .ConfigureAwait(false);

        insert.Release();
        using var addResponse = await InterleavingTestHost.WithinGuard(add).ConfigureAwait(false);
        using var refreshResponse = await InterleavingTestHost.WithinGuard(refresh).ConfigureAwait(false);
        var problem = await ReadProblemAsync(addResponse).ConfigureAwait(false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(host.MutationLock.Contended.IsCompleted, Is.True);
            Assert.That(addResponse.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(problem.Errors["torrent"], Is.EqualTo(["A torrent with the same URI or hash already exists."]));
            Assert.That(refreshResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(host.Transmission.Holds(_hashA), Is.False);
            Assert.That(host.Transmission.Holds(_hashB), Is.True);
        }
    }

    [Test]
    public async Task UpdateTorrentByIdAsync_WhenTheTorrentIsBeingDeleted_WaitsAndReturnsNotFound()
    {
        var host = CreateHostWithTorrentA(_magnetA);
        await using var hostAwaiter = host.ConfigureAwait(false);
        var rowDelete = host.Sql.PauseOn("DELETE");

        var delete = host.Start(static client =>
            client.DeleteAsync($"{_torrentAddress}?version=1&deleteType=LocalAndTransmission"));
        await InterleavingTestHost.WithinGuard(rowDelete.Reached).ConfigureAwait(false);

        var update = host.Start(static client => client.PatchAsJsonAsync(
            $"{_torrentAddress}?version=1",
            new UpdateTorrentByIdRequest { DownloadDir = "/movies" }));

        _ = await InterleavingTestHost
            .WithinGuard(Task.WhenAny(host.MutationLock.Contended, update))
            .ConfigureAwait(false);

        rowDelete.Release();
        using var deleteResponse = await InterleavingTestHost.WithinGuard(delete).ConfigureAwait(false);
        using var updateResponse = await InterleavingTestHost.WithinGuard(update).ConfigureAwait(false);
        var problem = await ReadProblemAsync(updateResponse).ConfigureAwait(false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(host.MutationLock.Contended.IsCompleted, Is.True);
            Assert.That(deleteResponse.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            Assert.That(updateResponse.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(problem.Errors["id"], Is.EqualTo(["No such torrent."]));
            Assert.That(host.Transmission.Holds(_hashA), Is.False);
        }
    }

    [Test]
    public async Task UpdateTorrentNameAsync_WhenTheTorrentIsBeingDeleted_WaitsAndLetsTheDeleteSucceed()
    {
        var host = new InterleavingTestHost([CreateTorrent(_hashA, _hashA)], (_hashA, "Show A"));
        await using var hostAwaiter = host.ConfigureAwait(false);
        var removal = host.Transmission.PauseOn("torrent-remove", _hashA);

        var delete = host.Start(static client =>
            client.DeleteAsync($"{_torrentAddress}?version=1&deleteType=LocalAndTransmission"));
        await InterleavingTestHost.WithinGuard(removal.Reached).ConfigureAwait(false);

        var nameUpdate = host.Track(host.Services
            .GetRequiredService<BackgroundTorrentUpdateService>()
            .UpdateTorrentNameAsync(1, _hashA, _hashA, 1));

        host.Time.Advance(TimeSpan.FromSeconds(1));
        _ = await InterleavingTestHost
            .WithinGuard(Task.WhenAny(host.MutationLock.Contended, nameUpdate))
            .ConfigureAwait(false);

        removal.Release();
        using var deleteResponse = await InterleavingTestHost.WithinGuard(delete).ConfigureAwait(false);
        await InterleavingTestHost.WithinGuard(nameUpdate).ConfigureAwait(false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(host.MutationLock.Contended.IsCompleted, Is.True);
            Assert.That(deleteResponse.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            Assert.That(host.Transmission.Calls, Has.One.EqualTo(new TransmissionCall("torrent-get", _hashA)));
            Assert.That(host.Transmission.Holds(_hashA), Is.False);
        }
    }

    [Test]
    public async Task DeleteTorrentByIdAsync_WhenCancelledAfterRemovingTheTorrentFromTransmission_LeavesTheRowAndLetsTheNextWriterIn()
    {
        var host = CreateHostWithTorrentA(_magnetA);
        await using var hostAwaiter = host.ConfigureAwait(false);
        var rowDelete = host.Sql.PauseOn("DELETE");
        using var cancellation = new CancellationTokenSource();

        var delete = host.Start(client => client.DeleteAsync(
            $"{_torrentAddress}?version=1&deleteType=LocalAndTransmission",
            cancellation.Token));

        await InterleavingTestHost.WithinGuard(rowDelete.Reached).ConfigureAwait(false);

        var update = host.Start(static client => client.PatchAsJsonAsync(
            $"{_torrentAddress}?version=1",
            new UpdateTorrentByIdRequest { DownloadDir = "/movies" }));

        _ = await InterleavingTestHost
            .WithinGuard(Task.WhenAny(host.MutationLock.Contended, update))
            .ConfigureAwait(false);

        await cancellation.CancelAsync().ConfigureAwait(false);
        await Assert.ThatAsync(
                () => InterleavingTestHost.WithinGuard(delete),
                Throws.InstanceOf<OperationCanceledException>())
            .ConfigureAwait(false);

        using var updateResponse = await InterleavingTestHost.WithinGuard(update).ConfigureAwait(false);
        var torrent = await host.Client.GetFromJsonAsync<TorrentDto>(_torrentAddress).ConfigureAwait(false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(host.MutationLock.Contended.IsCompleted, Is.True);
            Assert.That(updateResponse.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            Assert.That(torrent?.DownloadDir, Is.EqualTo("/movies"));
            Assert.That(host.Transmission.Holds(_hashA), Is.False);
            Assert.That(host.Transmission.Calls, Has.None.Matches<TransmissionCall>(static call => call.Method == "torrent-add"));
        }
    }

    [Test]
    public async Task RefreshTorrentByIdAsync_WhenTheMagnetPatternChangesDuringTheSourceFetch_ReturnsConflictWithoutAdding()
    {
        var host = CreateHostWithTorrentA(_magnetA);
        await using var hostAwaiter = host.ConfigureAwait(false);
        var sourceFetch = host.Sources.PauseOn(_pageA);

        var refresh = host.Start(static client => client.PostAsync(_torrentAddress, null));
        await InterleavingTestHost.WithinGuard(sourceFetch.Reached).ConfigureAwait(false);

        using var updateResponse = await InterleavingTestHost
            .WithinGuard(host.Start(static client => client.PatchAsJsonAsync(
                $"{_torrentAddress}?version=1",
                new UpdateTorrentByIdRequest { MagnetRegexPattern = @"magnet:\?xt=urn:btih:[0-9a-f]+" })))
            .ConfigureAwait(false);

        sourceFetch.Release();
        using var refreshResponse = await InterleavingTestHost.WithinGuard(refresh).ConfigureAwait(false);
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
        var sourceFetch = host.Sources.PauseOn(_pageA);

        var refresh = host.Start(static client => client.PostAsync(_torrentAddress, null));
        await InterleavingTestHost.WithinGuard(sourceFetch.Reached).ConfigureAwait(false);

        host.Sources.Serve(_pageA, _magnetB);
        using var awayResponse = await InterleavingTestHost
            .WithinGuard(host.Start(static client => client.PostAsync(_torrentAddress, null)))
            .ConfigureAwait(false);

        host.Sources.Serve(_pageA, _magnetA);
        using var backResponse = await InterleavingTestHost
            .WithinGuard(host.Start(static client => client.PostAsync(_torrentAddress, null)))
            .ConfigureAwait(false);

        sourceFetch.Release();
        using var refreshResponse = await InterleavingTestHost.WithinGuard(refresh).ConfigureAwait(false);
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
        var sourceFetch = host.Sources.PauseOn(_pageA);

        var refresh = host.Start(static client => client.PostAsync(_torrentAddress, null));
        await InterleavingTestHost.WithinGuard(sourceFetch.Reached).ConfigureAwait(false);

        using var updateResponse = await InterleavingTestHost
            .WithinGuard(host.Start(static client => client.PatchAsJsonAsync(
                $"{_torrentAddress}?version=1",
                new UpdateTorrentByIdRequest { DownloadDir = "/movies" })))
            .ConfigureAwait(false);

        sourceFetch.Release();
        using var refreshResponse = await InterleavingTestHost.WithinGuard(refresh).ConfigureAwait(false);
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
        var lookup = host.Transmission.PauseOn("torrent-get", _hashA);
        var sourceFetch = host.Sources.PauseOn(_pageA);

        var refresh = host.Start(static client => client.PostAsync(_torrentAddress, null));

        await InterleavingTestHost.WithinGuard(lookup.Reached).ConfigureAwait(false);
        var isFreeDuringLookup = await host.MutationLock.IsFreeAsync().ConfigureAwait(false);
        lookup.Release();

        await InterleavingTestHost.WithinGuard(sourceFetch.Reached).ConfigureAwait(false);
        var isFreeDuringFetch = await host.MutationLock.IsFreeAsync().ConfigureAwait(false);
        sourceFetch.Release();

        using var refreshResponse = await InterleavingTestHost.WithinGuard(refresh).ConfigureAwait(false);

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
        host.Sources.Serve(_pageC, _magnetA);
        var sourceFetch = host.Sources.PauseOn(_pageC);

        var add = host.Start(static client => client.PostAsJsonAsync(EndpointAddresses.Torrents, CreateAddRequest()));
        await InterleavingTestHost.WithinGuard(sourceFetch.Reached).ConfigureAwait(false);
        var isFree = await host.MutationLock.IsFreeAsync().ConfigureAwait(false);
        sourceFetch.Release();

        using var addResponse = await InterleavingTestHost.WithinGuard(add).ConfigureAwait(false);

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
        var poll = host.Transmission.PauseOn("torrent-get", _hashA);

        var nameUpdate = host.Track(host.Services
            .GetRequiredService<BackgroundTorrentUpdateService>()
            .UpdateTorrentNameAsync(1, _hashA, _hashA, 1));

        host.Time.Advance(TimeSpan.FromSeconds(1));
        await InterleavingTestHost.WithinGuard(poll.Reached).ConfigureAwait(false);
        var isFree = await host.MutationLock.IsFreeAsync().ConfigureAwait(false);
        poll.Release();

        await InterleavingTestHost.WithinGuard(nameUpdate).ConfigureAwait(false);
        var torrent = await host.Client.GetFromJsonAsync<TorrentDto>(_torrentAddress).ConfigureAwait(false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(isFree, Is.True);
            Assert.That(torrent?.Name, Is.EqualTo("Show A"));
        }
    }

    [Test]
    public async Task UpdateTorrentByIdAsync_WhileWritingTheRow_HoldsTheLock()
    {
        var host = CreateHostWithTorrentA(_magnetA);
        await using var hostAwaiter = host.ConfigureAwait(false);
        var rowUpdate = host.Sql.PauseOn("UPDATE");

        var update = host.Start(static client => client.PatchAsJsonAsync(
            $"{_torrentAddress}?version=1",
            new UpdateTorrentByIdRequest { DownloadDir = "/movies" }));

        await InterleavingTestHost.WithinGuard(rowUpdate.Reached).ConfigureAwait(false);
        var isFree = await host.MutationLock.IsFreeAsync().ConfigureAwait(false);
        rowUpdate.Release();

        using var updateResponse = await InterleavingTestHost.WithinGuard(update).ConfigureAwait(false);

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
        var rowUpdate = host.Sql.PauseOn("UPDATE");

        var nameUpdate = host.Track(host.Services
            .GetRequiredService<BackgroundTorrentUpdateService>()
            .UpdateTorrentNameAsync(1, _hashA, _hashA, 1));

        host.Time.Advance(TimeSpan.FromSeconds(1));
        await InterleavingTestHost.WithinGuard(rowUpdate.Reached).ConfigureAwait(false);
        var isFree = await host.MutationLock.IsFreeAsync().ConfigureAwait(false);
        rowUpdate.Release();

        await InterleavingTestHost.WithinGuard(nameUpdate).ConfigureAwait(false);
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
        host.Sources.Serve(_pageA, servedMagnet);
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

    private static AddTorrentRequest CreateAddRequest() => new() { SourceUri = new(_pageC), DownloadDir = "/tvshows" };

    private static async Task<HttpValidationProblemDetails> ReadProblemAsync(HttpResponseMessage response)
    {
        var problem = await response.Content.ReadFromJsonAsync<HttpValidationProblemDetails>().ConfigureAwait(false);
        Assert.That(problem, Is.Not.Null);
        return problem!;
    }

    private static long ReadCurrentVersion(HttpValidationProblemDetails problem) =>
        ((JsonElement)problem.Extensions["currentVersion"]!).GetInt64();
}
