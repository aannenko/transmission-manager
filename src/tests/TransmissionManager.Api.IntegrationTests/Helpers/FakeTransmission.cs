using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace TransmissionManager.Api.IntegrationTests.Helpers;

internal sealed class FakeTransmission
{
    private readonly Lock _lock = new();
    private readonly Dictionary<string, string> _torrents = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<TransmissionCall> _calls = [];
    private readonly List<(string Method, string Target, RequestPause Pause)> _pending = [];
    private readonly List<RequestPause> _pauses = [];

    public FakeTransmission(params (string HashString, string Name)[] torrents)
    {
        foreach (var (hashString, name) in torrents)
            _torrents.Add(hashString, name);
    }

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

    /// <summary>
    /// Holds the next call matching <paramref name="method"/> and <paramref name="target"/>, a
    /// <see cref="TransmissionCall.Target"/>, after recording it and before it changes anything.
    /// </summary>
    public RequestPause PauseOn(string method, string target)
    {
        var pause = new RequestPause();
        lock (_lock)
        {
            _pending.Add((method, target, pause));
            _pauses.Add(pause);
        }

        return pause;
    }

    public void ReleaseAll()
    {
        lock (_lock)
        {
            foreach (var pause in _pauses)
                pause.Release();
        }
    }

    public HttpMessageHandler CreateHandler() => new Handler(this);

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = await request.Content!.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        var call = ParseCall(body);

        RequestPause? pause;
        lock (_lock)
        {
            _calls.Add(call);
            pause = TakePause(call);
        }

        if (pause is not null)
            await pause.HoldAsync(cancellationToken).ConfigureAwait(false);

        string response;
        lock (_lock)
            response = Apply(call);

        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(response) };
    }

    private RequestPause? TakePause(TransmissionCall call)
    {
        var index = _pending.FindIndex(pending =>
            pending.Method == call.Method && string.Equals(pending.Target, call.Target, StringComparison.OrdinalIgnoreCase));

        if (index < 0)
            return null;

        var pause = _pending[index].Pause;
        _pending.RemoveAt(index);
        return pause;
    }

    private string Apply(TransmissionCall call)
    {
        switch (call.Method)
        {
            case "torrent-get":
                var torrents = new JsonArray();
                if (_torrents.TryGetValue(call.Target, out var name))
                    torrents.Add(Describe(call.Target, name));

                return Success(new JsonObject { ["torrents"] = torrents });

            case "torrent-add":
                var (hashString, magnetName) = ParseMagnet(call.Target);
                if (_torrents.TryGetValue(hashString, out var heldName))
                    return Success(new JsonObject { ["torrent-duplicate"] = Describe(hashString, heldName) });

                _torrents.Add(hashString, magnetName);
                return Success(new JsonObject { ["torrent-added"] = Describe(hashString, magnetName) });

            case "torrent-remove":
                _ = _torrents.Remove(call.Target);
                return Success(new JsonObject());

            default:
                throw new InvalidOperationException($"Unexpected Transmission method '{call.Method}'.");
        }
    }

    private static TransmissionCall ParseCall(string body)
    {
        using var document = JsonDocument.Parse(body);
        var method = document.RootElement.GetProperty("method").GetString()!;
        var arguments = document.RootElement.GetProperty("arguments");

        return method == "torrent-add"
            ? new(method, arguments.GetProperty("filename").GetString()!, arguments.GetProperty("download-dir").GetString())
            : new(method, arguments.GetProperty("ids")[0].GetString()!);
    }

    private static (string HashString, string Name) ParseMagnet(string magnet)
    {
        string? hashString = null;
        string? name = null;
        foreach (var parameter in magnet[(magnet.IndexOf('?', StringComparison.Ordinal) + 1)..].Split('&'))
        {
            if (parameter.StartsWith("xt=urn:btih:", StringComparison.Ordinal))
                hashString = parameter["xt=urn:btih:".Length..];
            else if (parameter.StartsWith("dn=", StringComparison.Ordinal))
                name = Uri.UnescapeDataString(parameter["dn=".Length..].Replace('+', ' '));
        }

        return hashString is null
            ? throw new ArgumentException($"No btih hash in '{magnet}'.", nameof(magnet))
            : (hashString, name ?? hashString);
    }

    private static JsonObject Describe(string hashString, string name) =>
        new() { ["hashString"] = hashString, ["name"] = name };

    private static string Success(JsonObject arguments) =>
        new JsonObject { ["arguments"] = arguments, ["result"] = "success" }.ToJsonString();

    private sealed class Handler(FakeTransmission transmission) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            transmission.SendAsync(request, cancellationToken);
    }
}

/// <param name="Method">The RPC method.</param>
/// <param name="Target">The hash a <c>torrent-get</c> or <c>torrent-remove</c> names, or the magnet a
/// <c>torrent-add</c> sends.</param>
/// <param name="DownloadDir">The directory a <c>torrent-add</c> names; <see langword="null"/> otherwise.</param>
internal sealed record TransmissionCall(string Method, string Target, string? DownloadDir = null);
