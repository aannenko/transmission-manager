using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Time.Testing;
using TransmissionManager.Api.Services.Concurrency;
using TransmissionManager.Database.Models;
using TransmissionManager.Database.Services;
using TransmissionManager.TorrentSources.WebPage;
using TransmissionManager.Transmission.Services;

namespace TransmissionManager.Api.IntegrationTests.Helpers;

/// <remarks>
/// The clock is fake, so no resilience timeout can fire while a request is paused. That same clock
/// would make the host's resilience pipelines wait forever on disposal for anything still in
/// flight, so disposing this releases every pause and waits for the operations it started first,
/// and warns, rather than hangs or masks the test's own failure, when they or the host do not finish.
/// </remarks>
internal sealed class InterleavingTestHost : IAsyncDisposable
{
    private static readonly TimeSpan _guard = TimeSpan.FromSeconds(30);

    private readonly TestWebApplicationFactory<Program> _factory;
    private readonly List<Task> _operations = [];

    public InterleavingTestHost(Torrent[] torrents, params (string HashString, string Name)[] transmissionTorrents)
    {
        Transmission = new(transmissionTorrents);
        _factory = new(torrents, null, null, configureServices: ConfigureServices);
        Client = _factory.CreateClient();
    }

    public FakeTransmission Transmission { get; }

    public FakeTorrentSources Sources { get; } = new();

    public SqlCommandPauses Sql { get; } = new();

    public ObservedTorrentMutationLock MutationLock { get; } = new();

    public FakeTimeProvider Time { get; } = new();

    public HttpClient Client { get; }

    public IServiceProvider Services => _factory.Services;

    public static Task WithinGuard(Task task) => task.WaitAsync(_guard);

    public static Task<T> WithinGuard<T>(Task<T> task) => task.WaitAsync(_guard);

    public Task<HttpResponseMessage> Start(Func<HttpClient, Task<HttpResponseMessage>> request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var operation = request(Client);
        _operations.Add(operation);
        return operation;
    }

    public Task Track(Task operation)
    {
        _operations.Add(operation);
        return operation;
    }

    public async ValueTask DisposeAsync()
    {
        Transmission.ReleaseAll();
        Sources.ReleaseAll();
        Sql.ReleaseAll();

        if (!await CompletesWithinGuardAsync(Task.WhenAll(_operations)).ConfigureAwait(false))
            Assert.Warn("An operation the test started was still running when its host was disposed.");

        Client.Dispose();
        var disposal = _factory.DisposeAsync().AsTask();
        if (!await CompletesWithinGuardAsync(disposal).ConfigureAwait(false))
            Assert.Warn("The test host did not finish disposing.");
        else if (disposal.Exception is { } exception)
            Assert.Warn($"The test host failed to dispose: {exception.GetBaseException().Message}");
    }

    private static async Task<bool> CompletesWithinGuardAsync(Task task)
    {
        await task.WaitAsync(_guard).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        return task.IsCompleted;
    }

    private void ConfigureServices(IServiceCollection services)
    {
        _ = services.PostConfigure(nameof(TransmissionClient), (HttpClientFactoryOptions options) =>
            options.HttpMessageHandlerBuilderActions.Add(builder =>
                builder.PrimaryHandler = Transmission.CreateHandler()));

        _ = services.PostConfigure(nameof(TorrentWebPageClient), (HttpClientFactoryOptions options) =>
            options.HttpMessageHandlerBuilderActions.Add(builder =>
                builder.PrimaryHandler = Sources.CreateHandler()));

        _ = services.ConfigureDbContext<AppDbContext>(options => options.AddInterceptors(Sql));
        _ = services.Replace(ServiceDescriptor.Singleton<ITorrentMutationLock>(MutationLock));
        _ = services.Replace(ServiceDescriptor.Singleton<TimeProvider>(Time));
    }
}
