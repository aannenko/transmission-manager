using System.Collections.Concurrent;
using System.Net;

namespace TransmissionManager.Api.IntegrationTests.Helpers;

internal sealed class FakeTorrentSources
{
    private readonly ConcurrentDictionary<Uri, string> _magnets = new();
    private readonly ConcurrentDictionary<Uri, RequestPause> _pending = new();
    private readonly ConcurrentQueue<RequestPause> _pauses = new();

    public void Serve(string pageAddress, string magnet) => _magnets[new(pageAddress)] = magnet;

    /// <summary>Holds the next request for <paramref name="pageAddress"/> before it is answered.</summary>
    public RequestPause PauseOn(string pageAddress)
    {
        var pause = new RequestPause();
        _pending[new(pageAddress)] = pause;
        _pauses.Enqueue(pause);
        return pause;
    }

    public void ReleaseAll()
    {
        foreach (var pause in _pauses)
            pause.Release();
    }

    public HttpMessageHandler CreateHandler() => new Handler(this);

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var pageAddress = request.RequestUri!;
        if (_pending.TryRemove(pageAddress, out var pause))
            await pause.HoldAsync(cancellationToken).ConfigureAwait(false);

        return _magnets.TryGetValue(pageAddress, out var magnet)
            ? new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(string.Format(null, TestData.WebPages.WebPageHtmlFormat, magnet)),
            }
            : new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    private sealed class Handler(FakeTorrentSources sources) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            sources.SendAsync(request, cancellationToken);
    }
}
