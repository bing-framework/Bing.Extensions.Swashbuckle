using System.Net;
using System.Text;
using Bing.Swashbuckle.Aggregation;
using Xunit;
using static Bing.Extensions.Swashbuckle.Aggregation.Tests.TestDocuments;

namespace Bing.Extensions.Swashbuckle.Aggregation.Tests;

public class DocumentAggregatorTests
{
    [Theory]
    [InlineData(OpenApi, "3.0", "application/json; charset=utf-8")]
    [InlineData(Swagger2, "2.0", "application/json; charset=utf-8")]
    [InlineData(Yaml, "3.0", "application/yaml; charset=utf-8")]
    public async Task Returns_only_parseable_supported_documents_without_rewriting_them(string source, string version, string contentType)
    {
        var handler = new RecordingHandler(() => Response(source));
        using var aggregator = Create(handler);

        var document = await aggregator.GetDocumentAsync("orders");

        Assert.Equal(source, Encoding.UTF8.GetString(document.GetContent()));
        Assert.Equal(version, document.SpecificationVersion);
        Assert.Equal(contentType, document.ContentType);
        Assert.Equal(new Uri("https://orders.internal/swagger.json?version=host"), Assert.Single(handler.Requests).Uri);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("https://attacker.invalid/openapi.json")]
    [InlineData("../orders")]
    public async Task Unknown_service_is_rejected_without_any_request(string serviceId)
    {
        var handler = new RecordingHandler(() => Response());
        using var aggregator = Create(handler);

        var error = await Assert.ThrowsAsync<SwaggerDocumentAggregationException>(() => aggregator.GetDocumentAsync(serviceId));

        Assert.Equal(SwaggerAggregationFailure.UnknownService, error.Failure);
        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData(HttpStatusCode.Redirect)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task Redirect_and_upstream_failures_are_not_followed_or_cached(HttpStatusCode status)
    {
        var handler = new RecordingHandler(() =>
        {
            var response = Response("private upstream error", status);
            response.Headers.Location = new Uri("https://attacker.invalid/redirect");
            return response;
        });
        using var aggregator = Create(handler);

        for (var attempt = 0; attempt < 2; attempt++)
        {
            var error = await Assert.ThrowsAsync<SwaggerDocumentAggregationException>(() => aggregator.GetDocumentAsync("orders"));
            Assert.Equal(SwaggerAggregationFailure.UpstreamStatus, error.Failure);
            Assert.Equal((int)status, error.UpstreamStatusCode);
            Assert.DoesNotContain("private upstream", error.Message);
        }

        Assert.Equal(2, handler.Requests.Count);
        Assert.All(handler.Requests, request => Assert.Equal("orders.internal", request.Uri.Host));
    }

    [Theory]
    [InlineData("<html>login</html>")]
    [InlineData("{}")]
    [InlineData("{\"openapi\":\"3.0.1\",\"paths\":{}}")]
    [InlineData("{\"swagger\":\"1.2\",\"info\":{\"title\":\"Old\",\"version\":\"1\"},\"paths\":{}}")]
    public async Task Invalid_documents_are_rejected_and_not_cached(string source)
    {
        var handler = new RecordingHandler(() => Response(source));
        using var aggregator = Create(handler);

        for (var attempt = 0; attempt < 2; attempt++)
            Assert.Equal(SwaggerAggregationFailure.InvalidDocument,
                (await Assert.ThrowsAsync<SwaggerDocumentAggregationException>(() => aggregator.GetDocumentAsync("orders"))).Failure);

        Assert.Equal(2, handler.Requests.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Advertised_and_streamed_response_bodies_are_bounded_and_disposed(bool unknownLength)
    {
        var body = new NonSeekableStream(Encoding.UTF8.GetBytes(new string('x', 65)));
        var handler = new RecordingHandler(() => unknownLength
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(body) }
            : Response(new string('x', 65)));
        using var aggregator = Create(handler, options => options.MaxResponseBytes = 64);

        var error = await Assert.ThrowsAsync<SwaggerDocumentAggregationException>(() => aggregator.GetDocumentAsync("orders"));

        Assert.Equal(SwaggerAggregationFailure.ResponseTooLarge, error.Failure);
        if (unknownLength) Assert.True(body.WasDisposed);
        else body.Dispose();
    }

    [Fact]
    public async Task Host_headers_and_caches_are_isolated_by_service_and_results_cannot_poison_cache()
    {
        var handler = new RecordingHandler(() => Response());
        using var aggregator = Create(handler, options =>
        {
            options.Services["orders"].Headers["Authorization"] = "Bearer orders-secret";
            options.Services.Add("inventory", new SwaggerAggregationService { DocumentUri = new Uri("https://inventory.internal/spec") });
            options.Services["inventory"].Headers["X-Api-Key"] = "inventory-secret";
        });

        var first = await aggregator.GetDocumentAsync("orders");
        first.GetContent()[0] = (byte)'x';
        await aggregator.GetDocumentAsync("inventory");
        Assert.Equal(OpenApi, Encoding.UTF8.GetString((await aggregator.GetDocumentAsync("orders")).GetContent()));
        await aggregator.GetDocumentAsync("inventory");

        Assert.Equal(2, handler.Requests.Count);
        var requests = handler.Requests.ToArray();
        Assert.Equal("Bearer orders-secret", requests[0].Headers["Authorization"]);
        Assert.DoesNotContain("X-Api-Key", requests[0].Headers.Keys);
        Assert.Equal("inventory-secret", requests[1].Headers["X-Api-Key"]);
        Assert.DoesNotContain("Authorization", requests[1].Headers.Keys);
    }

    [Fact]
    public async Task Concurrent_successful_reads_share_one_fetch_per_service()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new RecordingHandler(async (_, token) =>
        {
            started.TrySetResult();
            await release.Task.WaitAsync(token);
            return Response();
        });
        using var aggregator = Create(handler);
        var first = aggregator.GetDocumentAsync("orders");
        await started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var pending = Enumerable.Range(0, 11).Select(_ => aggregator.GetDocumentAsync("orders")).Append(first).ToArray();

        release.TrySetResult();
        var results = await Task.WhenAll(pending).WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(12, results.Length);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Expired_cache_does_not_hide_upstream_failure_and_failure_can_be_retried()
    {
        var clock = new ManualClock();
        var count = 0;
        var handler = new RecordingHandler(() => ++count == 2 ? Response("unavailable", HttpStatusCode.ServiceUnavailable) : Response());
        using var aggregator = Create(handler, options => options.CacheDuration = TimeSpan.FromSeconds(1), clock);
        await aggregator.GetDocumentAsync("orders");
        clock.Advance(TimeSpan.FromSeconds(2));

        Assert.Equal(SwaggerAggregationFailure.UpstreamStatus,
            (await Assert.ThrowsAsync<SwaggerDocumentAggregationException>(() => aggregator.GetDocumentAsync("orders"))).Failure);
        Assert.Equal(OpenApi, Encoding.UTF8.GetString((await aggregator.GetDocumentAsync("orders")).GetContent()));
        Assert.Equal(3, handler.Requests.Count);
    }

    [Fact]
    public async Task Zero_cache_duration_fetches_again_and_registration_values_are_snapshotted()
    {
        var handler = new RecordingHandler(() => Response());
        SwaggerAggregationOptions? original = null;
        using var aggregator = Create(handler, options => { options.CacheDuration = TimeSpan.Zero; original = options; });
        original!.Services["orders"].DocumentUri = new Uri("https://attacker.invalid/changed");

        await aggregator.GetDocumentAsync("orders");
        await aggregator.GetDocumentAsync("orders");

        Assert.Equal(2, handler.Requests.Count);
        Assert.All(handler.Requests, request => Assert.Equal("orders.internal", request.Uri.Host));
    }

    [Fact]
    public async Task Deadline_cancels_the_upstream_request_and_reports_timeout()
    {
        var canceled = false;
        var handler = new RecordingHandler(async (_, token) =>
        {
            try { await Task.Delay(Timeout.InfiniteTimeSpan, token); }
            catch (OperationCanceledException) { canceled = true; throw; }
            return Response();
        });
        using var aggregator = Create(handler, options => options.Timeout = TimeSpan.FromMilliseconds(40));

        var error = await Assert.ThrowsAsync<SwaggerDocumentAggregationException>(() => aggregator.GetDocumentAsync("orders").WaitAsync(TimeSpan.FromSeconds(3)));

        Assert.Equal(SwaggerAggregationFailure.Timeout, error.Failure);
        Assert.True(canceled);
    }

    [Fact]
    public async Task Caller_cancellation_is_preserved_and_cancels_waiting_for_same_service()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new RecordingHandler(async (_, token) =>
        {
            started.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return Response();
        });
        using var aggregator = Create(handler);
        using var active = new CancellationTokenSource();
        var first = aggregator.GetDocumentAsync("orders", active.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        using var waiting = new CancellationTokenSource();
        var second = aggregator.GetDocumentAsync("orders", waiting.Token);

        waiting.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second);
        active.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Connection_failures_have_an_explicit_transport_result()
    {
        var handler = new RecordingHandler((_, _) => throw new HttpRequestException("secret internal URI"));
        using var aggregator = Create(handler);

        var error = await Assert.ThrowsAsync<SwaggerDocumentAggregationException>(() => aggregator.GetDocumentAsync("orders"));

        Assert.Equal(SwaggerAggregationFailure.Transport, error.Failure);
        Assert.DoesNotContain("secret internal URI", error.Message);
    }
}
