using System.Net;
using System.Text;
using Bing.Swashbuckle.Aggregation;
using Xunit;
using static Bing.Extensions.Swashbuckle.Aggregation.Tests.TestDocuments;

namespace Bing.Extensions.Swashbuckle.Aggregation.Tests;

public class DocumentBoundaryTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Body_read_observes_deadline_and_caller_cancellation_and_disposes_stream(bool cancelCaller)
    {
        var body = new BlockingReadStream();
        var handler = new RecordingHandler(() => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(body) });
        using var aggregator = Create(handler, options => options.Timeout = TimeSpan.FromMilliseconds(250));
        using var caller = new CancellationTokenSource();
        var pending = aggregator.GetDocumentAsync("orders", caller.Token);
        await body.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));

        if (cancelCaller)
        {
            caller.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending.WaitAsync(TimeSpan.FromSeconds(2)));
        }
        else
        {
            var error = await Assert.ThrowsAsync<SwaggerDocumentAggregationException>(() => pending.WaitAsync(TimeSpan.FromSeconds(2)));
            Assert.Equal(SwaggerAggregationFailure.Timeout, error.Failure);
        }

        Assert.True(body.WasDisposed);
    }

    [Fact]
    public async Task One_service_wait_does_not_serialize_another_service()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new RecordingHandler(async (request, token) =>
        {
            if (request.RequestUri!.Host == "orders.internal")
            {
                started.TrySetResult();
                await release.Task.WaitAsync(token);
            }
            return Response();
        });
        using var aggregator = Create(handler, options => options.Services.Add("inventory",
            new SwaggerAggregationService { DocumentUri = new Uri("https://inventory.internal/spec") }));
        var orders = aggregator.GetDocumentAsync("orders");
        await started.Task.WaitAsync(TimeSpan.FromSeconds(2));

        var inventory = await aggregator.GetDocumentAsync("inventory").WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal("3.0", inventory.SpecificationVersion);
        Assert.False(orders.IsCompleted);
        release.TrySetResult();
        await orders;
    }

    [Fact]
    public async Task Exactly_the_byte_limit_is_accepted()
    {
        var handler = new RecordingHandler(() => Response());
        using var aggregator = Create(handler, options => options.MaxResponseBytes = Encoding.UTF8.GetByteCount(OpenApi));

        Assert.Equal(OpenApi, Encoding.UTF8.GetString((await aggregator.GetDocumentAsync("orders")).GetContent()));
    }

    [Fact]
    public async Task External_references_are_preserved_without_an_additional_request()
    {
        const string source = """{"openapi":"3.0.1","info":{"title":"Orders","version":"1"},"paths":{},"components":{"schemas":{"Remote":{"$ref":"http://127.0.0.1:1/private.json#/Model"}}}}""";
        var handler = new RecordingHandler(() => Response(source));
        using var aggregator = Create(handler);

        var result = await aggregator.GetDocumentAsync("orders");

        Assert.Equal(source, Encoding.UTF8.GetString(result.GetContent()));
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Excessive_document_depth_is_rejected()
    {
        var source = OpenApi[..^1] + ",\"x-deep\":" + new string('[', 80) + "0" + new string(']', 80) + "}";
        var handler = new RecordingHandler(() => Response(source));
        using var aggregator = Create(handler);

        Assert.Equal(SwaggerAggregationFailure.InvalidDocument,
            (await Assert.ThrowsAsync<SwaggerDocumentAggregationException>(() => aggregator.GetDocumentAsync("orders"))).Failure);
    }

    [Theory]
    [InlineData("{openapi: '3.0.1', info: {title: Orders, version: '1'}, paths: {}}", "3.0")]
    [InlineData("{swagger: '2.0', info: {title: Orders, version: '1'}, paths: {}}", "2.0")]
    public async Task Flow_style_yaml_still_uses_the_legacy_reader(string source, string family)
    {
        using var aggregator = Create(new RecordingHandler(() => Response(source)));
        var result = await aggregator.GetDocumentAsync("orders");
        Assert.Equal(family, result.SpecificationVersion);
        Assert.Equal(source, Encoding.UTF8.GetString(result.GetContent()));
    }

    [Fact]
    public async Task OpenApi_31_json_preserves_the_original_bytes_and_cache_entry()
    {
        var handler = new RecordingHandler(() => Response(OpenApi31Tests.Document));
        using var aggregator = Create(handler);

        var document = await aggregator.GetDocumentAsync("orders");
        Assert.Equal("3.1", document.SpecificationVersion);
        Assert.StartsWith("application/json", document.ContentType);
        Assert.Equal(OpenApi31Tests.Document, Encoding.UTF8.GetString(document.GetContent()));
        Assert.Equal(document.GetContent(), (await aggregator.GetDocumentAsync("orders")).GetContent());
        Assert.Single(handler.Requests);
    }

    private sealed class BlockingReadStream : Stream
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
}
