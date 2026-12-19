using System.IO.Compression;
using System.Net;

namespace TransmissionManager.BaseTests.HttpClient;

public sealed class UndecodableBodyHttpMessageHandler : HttpMessageHandler
{
    private static readonly byte[] _truncatedZstandardFrame = CreateTruncatedZstandardFrame();

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        // The stream SocketsHttpHandler's automatic decompression returns for a zstd body that ends mid-frame.
        var body = new ZstandardStream(
            new MemoryStream(_truncatedZstandardFrame, writable: false),
            CompressionMode.Decompress);

        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(body),
        });
    }

    private static byte[] CreateTruncatedZstandardFrame()
    {
        // A JSON prefix, so a reader fails on the truncated frame rather than on what it decodes.
        var start = "{\"value\":\""u8;
        var payload = new byte[4096];
        start.CopyTo(payload);
        payload.AsSpan(start.Length).Fill((byte)'a');

        using var compressed = new MemoryStream();
        using (var zstd = new ZstandardStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
            zstd.Write(payload);

        compressed.SetLength(compressed.Length / 2);
        return compressed.ToArray();
    }
}
