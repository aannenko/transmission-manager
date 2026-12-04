using Coravel;
using Microsoft.AspNetCore.ResponseCompression;
using TransmissionManager.Api.Actions.AppVersion;
using TransmissionManager.Api.Actions.Torrents;
using TransmissionManager.Api.Common.Serialization;
using TransmissionManager.Api.Extensions;
using TransmissionManager.Api.Middleware;
using TransmissionManager.Api.Serialization;
using TransmissionManager.Api.Services.Background;
using TransmissionManager.Api.Services.Concurrency;
using TransmissionManager.Api.Services.Development;
using TransmissionManager.Api.Services.Logging;
using TransmissionManager.Api.Services.Scheduling;
using TransmissionManager.Api.Services.Transmission;
using TransmissionManager.Database.Services;

var builder = WebApplication.CreateSlimBuilder(args);

builder.Services.ConfigureHttpJsonOptions(static options =>
{
    options.SerializerOptions.TypeInfoResolverChain.Insert(0, DtoJsonSerializerContext.Default);
    options.SerializerOptions.TypeInfoResolverChain.Insert(1, ApiJsonSerializerContext.Default);
});

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(typeof(Log<>));
builder.Services.AddSingleton<CacheControlHeaderMiddleware>();
builder.Services.AddSingleton<XContentTypeOptionsHeaderMiddleware>();
builder.Services.AddSingleton<AllowPrivateNetworkHeaderMiddleware>();
builder.Services.AddCorsFromConfiguration(builder.Configuration);
builder.Services.AddResponseCompression(static options => options.EnableForHttps = true);
builder.Services.Configure<BrotliCompressionProviderOptions>(
    static options => options.Level = System.IO.Compression.CompressionLevel.Optimal);
builder.Services.Configure<GzipCompressionProviderOptions>(
    static options => options.Level = System.IO.Compression.CompressionLevel.Optimal);
builder.Services.AddProblemDetails();
builder.Services.AddValidation();

builder.Services.AddScheduler();

builder.Services.AddDatabaseServices();
builder.Services.AddTorrentSourcesServices(builder.Configuration);
builder.Services.AddTransmissionServices(builder.Configuration);

builder.Services.AddSingleton<TorrentSchedulerService>();
builder.Services.AddTransient<StartupTorrentSchedulerService>();

builder.Services.AddSingleton<ITorrentMutationLock, TorrentMutationLock>();
builder.Services.AddTransient<TransmissionClientWrapper>();
builder.Services.AddSingleton<BackgroundTorrentUpdateService>();

builder.Services.AddTorrentEndpointHandlers();

var app = builder.Build();

app.Services.GetRequiredService<Log<Program>>().LogStartup();

using (var scope = app.Services.CreateScope())
{
    var provider = scope.ServiceProvider;

    var lifetime = provider.GetRequiredService<IHostApplicationLifetime>();

    var dbContext = provider.GetRequiredService<AppDbContext>();

    // Creates the schema only when the database has no tables - there are no migrations, and
    // against an existing file this no-ops, so a Torrent property added since deployment will
    // not appear until the database is migrated by hand.
    var dbCreated = await dbContext
        .Database.EnsureCreatedAsync(lifetime.ApplicationStopping)
        .ConfigureAwait(false);

    if (dbCreated && app.Environment.IsDevelopment())
    {
        await DevDatabaseSeeder.SeedAsync(dbContext, lifetime.ApplicationStopping)
            .ConfigureAwait(false);

        provider.GetRequiredService<Log<Program>>().DevelopmentDatabaseSeeded(DevDatabaseSeeder.TorrentCount);
    }

    await provider.GetRequiredService<StartupTorrentSchedulerService>()
        .ScheduleUpdatesForAllTorrentsAsync(lifetime.ApplicationStopping)
        .ConfigureAwait(false);
}

app.UseResponseCompression();
app.UseMiddleware<CacheControlHeaderMiddleware>();
app.UseMiddleware<XContentTypeOptionsHeaderMiddleware>();
app.UseMiddleware<AllowPrivateNetworkHeaderMiddleware>();
app.UseCors();

if (!app.Environment.IsDevelopment())
    _ = app.UseExceptionHandler();

app.UseStatusCodePages();

app.MapTorrentEndpoints();
app.MapAppVersionEndpoints();

await app.RunAsync().ConfigureAwait(false);
