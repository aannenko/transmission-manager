using System.IO.Compression;
using System.Net;

namespace TransmissionManager.BaseTests.HttpClient;

public sealed class UndecodableBodyHttpMessageHandler(string contentCoding) : HttpMessageHandler
{
    private static readonly byte[] _truncatedZstandardFrame = CreateTruncatedZstandardFrame();
    private static readonly byte[] _corruptBrotliData = [.. Enumerable.Repeat((byte)0xFF, 512)];

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        // The stream SocketsHttpHandler's automatic decompression returns for a body it cannot decode.
        Stream body = contentCoding switch
        {
            "zstd" => new ZstandardStream(
                new MemoryStream(_truncatedZstandardFrame, writable: false),
                CompressionMode.Decompress),
            "br" => new BrotliStream(
                new MemoryStream(_corruptBrotliData, writable: false),
                CompressionMode.Decompress),
            _ => throw new NotSupportedException($"Content coding '{contentCoding}'."),
        };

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
