using System.Net;
using Bing.Swashbuckle.Aggregation;
using Xunit;
using static Bing.Extensions.Swashbuckle.Aggregation.Tests.TestDocuments;

namespace Bing.Extensions.Swashbuckle.Aggregation.Tests;

public class ConsulDiscoveryTests
{
    private const string Healthy = """[{"Service":{"Service":"orders-api","Address":"a.internal","Port":8443}}]""";

    [Fact]
    public async Task Host_priority_not_registry_order_selects_a_healthy_document_and_keeps_credentials_separate()
    {
        var registry = new RecordingHandler(() => Response("""
            [
              {"Service":{"Service":"orders-api","Address":"unlisted.internal","Port":8443}},
              {"Service":{"Service":"orders-api","Address":"b.internal","Port":8443}},
              {"Node":{"Address":"a.internal"},"Service":{"Service":"orders-api","Address":"","Port":8443,
                "Meta":{"url":"https://unlisted.internal/private"}},"Checks":[{"Status":"passing"}]}
            ]
            """));
        using var consul = Client(registry);
        var documents = new RecordingHandler(() => Response());
        using var catalog = Catalog(documents);
        var published = await catalog.UpdateFromConsulAsync(consul, Services(), options =>
        {
            options.CacheDuration = TimeSpan.Zero;
            options.Services["orders"].Headers["Authorization"] = "Bearer document-only";
        });
        Assert.Equal(2, published.Revision);
        Assert.Empty(documents.Requests);
        var lookup = Assert.Single(registry.Requests);
        Assert.Equal("https://registry.internal/prefix/v1/health/service/orders-api?passing=true", lookup.Uri.AbsoluteUri);
        Assert.Equal("consul-only", lookup.Headers["X-Consul-Token"]);
        Assert.False(lookup.Headers.ContainsKey("Authorization"));
        await catalog.GetDocumentAsync("orders");
        await catalog.GetDocumentAsync("orders");
        Assert.Equal(2, documents.Requests.Count);
        Assert.All(documents.Requests, request =>
        {
            Assert.Equal("https://a.internal:8443/v1.json?tenant=host", request.Uri.AbsoluteUri);
            Assert.Equal("Bearer document-only", request.Headers["Authorization"]);
            Assert.False(request.Headers.ContainsKey("X-Consul-Token"));
        });
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("""[{"Service":{"Service":"another","Address":"a.internal","Port":8443}}]""")]
    [InlineData("""[{"Service":{"Service":"orders-api","Address":"a.internal","Port":8444}}]""")]
    [InlineData("""[{"Service":{"Service":"orders-api","Address":"unlisted.internal","Port":8443}}]""")]
    [InlineData("""[{"Service":{"Service":"orders-api","Address":"a.internal","Port":8443},"Checks":[{"Status":"critical"}]}]""")]
    public async Task No_approved_healthy_match_preserves_the_warm_version(string json)
    {
        using var consul = Client(new RecordingHandler(() => Response(json)));
        var documents = new RecordingHandler(() => Response());
        using var catalog = Catalog(documents);
        var warm = await catalog.GetDocumentAsync("orders");
        await Assert.ThrowsAsync<InvalidOperationException>(() => catalog.UpdateFromConsulAsync(consul, Services()));
        Assert.Equal(1, catalog.Current.Revision);
        Assert.Same(warm, await catalog.GetDocumentAsync("orders"));
        Assert.Single(documents.Requests);
    }

    [Fact]
    public async Task Failed_second_lookup_does_not_publish_the_first()
    {
        using var consul = Client(new RecordingHandler((request, _) => Task.FromResult(
            request.RequestUri!.AbsolutePath.EndsWith("/orders-api") ? Response(Healthy) : Response("private", HttpStatusCode.Forbidden))));
        using var catalog = Catalog(new RecordingHandler(() => Response()));
        var services = Services();
        services.Add("stock", new SwaggerConsulService("stock", new Uri("https://stock.internal/swagger.json")));
        var error = await Assert.ThrowsAsync<HttpRequestException>(() => catalog.UpdateFromConsulAsync(consul, services));
        Assert.Equal(HttpStatusCode.Forbidden, error.StatusCode);
        Assert.Equal(1, catalog.Current.Revision);
    }

    [Fact]
    public async Task Filtered_service_list_is_not_a_complete_snapshot()
    {
        using var consul = Client(new RecordingHandler(() =>
        {
            var response = Response(Healthy);
            response.Headers.Add("X-Consul-Results-Filtered-By-ACLs", "true");
            return response;
        }));
        using var catalog = Catalog(new RecordingHandler(() => Response()));
        await Assert.ThrowsAsync<InvalidOperationException>(() => catalog.UpdateFromConsulAsync(consul, Services()));
        Assert.Equal(1, catalog.Current.Revision);
    }

    [Fact]
    public async Task Cancelling_during_the_registry_body_read_keeps_the_previous_snapshot()
    {
        var body = new BlockingReadStream();
        using var consul = Client(new RecordingHandler(() => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(body)
        }));
        using var catalog = Catalog(new RecordingHandler(() => Response()));
        using var cancellation = new CancellationTokenSource();
        var discovery = catalog.UpdateFromConsulAsync(consul, Services(), cancellationToken: cancellation.Token);
        await body.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => discovery.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.True(body.WasDisposed);
        Assert.Equal(1, catalog.Current.Revision);
    }

    [Fact]
    public async Task Exactly_one_mebibyte_of_registry_data_is_accepted()
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(Healthy.PadRight(1024 * 1024));
        using var consul = Client(new RecordingHandler(() => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(new NonSeekableStream(bytes))
        }));
        using var catalog = Catalog(new RecordingHandler(() => Response()));
        Assert.Equal(2, (await catalog.UpdateFromConsulAsync(consul, Services())).Revision);
    }

    [Fact]
    public async Task Unbounded_stream_cannot_publish_a_snapshot()
    {
        using var consul = Client(new RecordingHandler(() => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(new NonSeekableStream(System.Text.Encoding.UTF8.GetBytes(Healthy + new string(' ', 1024 * 1024))))
        }));
        using var catalog = Catalog(new RecordingHandler(() => Response()));
        await Assert.ThrowsAnyAsync<HttpRequestException>(() => catalog.UpdateFromConsulAsync(consul, Services()));
        Assert.Equal(1, catalog.Current.Revision);
    }

    [Fact]
    public async Task Invalid_host_rules_do_not_start_discovery()
    {
        var registry = new RecordingHandler(() => Response(Healthy));
        using var consul = Client(registry);
        using var catalog = Catalog(new RecordingHandler(() => Response()));
        Assert.Throws<ArgumentException>(() => new SwaggerConsulService("..", new Uri("https://a.internal/doc")));
        Assert.Throws<ArgumentException>(() => new SwaggerConsulService("orders", new Uri("https://user@a.internal/doc")));
        var services = Enumerable.Range(0, 33).ToDictionary(i => $"id{i}", _ => Services()["orders"]);
        await Assert.ThrowsAsync<ArgumentException>(() => catalog.UpdateFromConsulAsync(consul, services));
        Assert.Empty(registry.Requests);
    }

    [Fact]
    public async Task Late_discovery_does_not_overwrite_a_concurrent_revocation()
    {
        using var catalog = Catalog(new RecordingHandler(() => Response()));
        using var consul = Client(new RecordingHandler(() =>
        {
            catalog.Update(_ => { });
            return Response(Healthy);
        }));
        var conflict = await Assert.ThrowsAsync<SwaggerAggregationConfigurationConflictException>(
            () => catalog.UpdateFromConsulAsync(consul, Services()));
        Assert.Equal(1, conflict.ExpectedRevision);
        Assert.Equal(2, conflict.ActualRevision);
        Assert.Empty(catalog.Current.ServiceIds);
    }

    [Fact]
    public async Task Cancellation_in_a_host_callback_does_not_retire_the_warm_snapshot()
    {
        using var cts = new CancellationTokenSource();
        using var consul = Client(new RecordingHandler(() => Response(Healthy)));
        using var catalog = Catalog(new RecordingHandler(() => Response()));
        var warm = await catalog.GetDocumentAsync("orders");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            catalog.UpdateFromConsulAsync(consul, Services(), configureMerge: merge =>
            {
                merge.GatewayServer = new Uri("https://gateway.example.com/");
                merge.Services.Add("orders", new SwaggerMergeRoute { Namespace = "orders" });
                cts.Cancel();
            }, cancellationToken: cts.Token));
        Assert.Equal(1, catalog.Current.Revision);
        Assert.Same(warm, await catalog.GetDocumentAsync("orders"));
    }

    [Fact]
    public async Task Cancellation_during_discovery_keeps_the_published_snapshot()
    {
        using var cts = new CancellationTokenSource();
        using var consul = Client(new RecordingHandler((_, token) =>
        {
            cts.Cancel();
            token.ThrowIfCancellationRequested();
            return Task.FromResult(Response(Healthy));
        }));
        using var catalog = Catalog(new RecordingHandler(() => Response()));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => catalog.UpdateFromConsulAsync(consul, Services(), cancellationToken: cts.Token));
        Assert.Equal(1, catalog.Current.Revision);
    }

    private static Dictionary<string, SwaggerConsulService> Services() => new()
    {
        ["orders"] = new SwaggerConsulService("orders-api",
            new Uri("https://a.internal:8443/v1.json?tenant=host"), new Uri("https://b.internal:8443/v1.json"))
    };

    private static HttpClient Client(RecordingHandler handler) => new(handler)
    {
        BaseAddress = new Uri("https://registry.internal/prefix/"),
        DefaultRequestHeaders = { { "X-Consul-Token", "consul-only" } }
    };

    private static SwaggerAggregationCatalog Catalog(RecordingHandler documents)
    {
        var options = new SwaggerAggregationOptions();
        options.Services.Add("orders", new SwaggerAggregationService { DocumentUri = new Uri("https://old.internal/doc") });
        return new SwaggerAggregationCatalog(new AggregationConfiguration(options), null, new HttpClient(documents));
    }
}
