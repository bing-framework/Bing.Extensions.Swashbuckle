using System.Collections.Concurrent;
using System.Net;
using System.Text;
using Bing.Swashbuckle.Aggregation;

namespace Bing.Extensions.Swashbuckle.Aggregation.Tests;

internal static class TestDocuments
{
    internal const string OpenApi = """{"openapi":"3.0.1","info":{"title":"Orders","version":"1"},"paths":{}}""";
    internal const string Swagger2 = """{"swagger":"2.0","info":{"title":"Orders","version":"1"},"paths":{}}""";
    internal const string Yaml = "openapi: 3.0.1\ninfo:\n  title: Orders\n  version: '1'\npaths: {}\n";

    internal static HttpResponseMessage Response(string document = OpenApi, HttpStatusCode status = HttpStatusCode.OK)
        => new(status) { Content = new StringContent(document, Encoding.UTF8, "application/json") };

    internal static SwaggerDocumentAggregator Create(RecordingHandler handler, Action<SwaggerAggregationOptions>? configure = null, TimeProvider? clock = null)
    {
        var options = new SwaggerAggregationOptions();
        options.Services.Add("orders", new SwaggerAggregationService { DocumentUri = new Uri("https://orders.internal/swagger.json?version=host") });
        configure?.Invoke(options);
        return new SwaggerDocumentAggregator(options, new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan }, clock);
    }
}

internal sealed record RecordedRequest(Uri Uri, IReadOnlyDictionary<string, string> Headers);

internal sealed class RecordingHandler : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _send;
    internal ConcurrentQueue<RecordedRequest> Requests { get; } = new();

    internal RecordingHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) => _send = send;
    internal RecordingHandler(Func<HttpResponseMessage> response) : this((_, _) => Task.FromResult(response())) { }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Enqueue(new RecordedRequest(request.RequestUri!, request.Headers.ToDictionary(x => x.Key, x => string.Join(",", x.Value), StringComparer.OrdinalIgnoreCase)));
        return _send(request, cancellationToken);
    }
}

internal sealed class ManualClock : TimeProvider
{
    private long _timestamp;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => _timestamp;
    internal void Advance(TimeSpan duration) => _timestamp += duration.Ticks;
}

internal sealed class NonSeekableStream : Stream
{
    private readonly MemoryStream _inner;
    internal bool WasDisposed { get; private set; }
    internal NonSeekableStream(byte[] bytes) => _inner = new MemoryStream(bytes);
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => _inner.ReadAsync(buffer, cancellationToken);
    public override void Flush() => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    protected override void Dispose(bool disposing) { WasDisposed = true; if (disposing) _inner.Dispose(); base.Dispose(disposing); }
}

internal sealed class BlockingReadStream : Stream
{
    internal TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal bool WasDisposed { get; private set; }
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        Started.TrySetResult();
        await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        return 0;
    }
    public override void Flush() => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    protected override void Dispose(bool disposing) { WasDisposed = true; base.Dispose(disposing); }
}
