using Bing.Swashbuckle.Aggregation;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Bing.Extensions.Swashbuckle.Aggregation.Tests;

public class RegistrationTests
{
    [Theory]
    [InlineData("file:///private/openapi.json")]
    [InlineData("/relative/openapi.json")]
    [InlineData("https://user:password@service.internal/spec")]
    [InlineData("https://service.internal/spec#fragment")]
    public void Invalid_remote_uri_fails_at_registration_without_creating_a_client(string uri)
    {
        var services = new ServiceCollection();

        Assert.Throws<ArgumentException>(() => services.AddSwaggerDocumentAggregation(options =>
            options.Services.Add("orders", new SwaggerAggregationService { DocumentUri = new Uri(uri, UriKind.RelativeOrAbsolute) })));
    }

    [Theory]
    [InlineData("../orders")]
    [InlineData("orders/path")]
    [InlineData("orders?url=other")]
    [InlineData("订单")]
    public void Service_ids_cannot_be_paths_or_urls(string id)
    {
        var services = new ServiceCollection();

        Assert.Throws<ArgumentException>(() => services.AddSwaggerDocumentAggregation(options =>
            options.Services.Add(id, new SwaggerAggregationService { DocumentUri = new Uri("https://service.internal/spec") })));
    }

    [Fact]
    public void Invalid_header_does_not_echo_a_secret_in_configuration_error()
    {
        var services = new ServiceCollection();
        var error = Assert.Throws<ArgumentException>(() => services.AddSwaggerDocumentAggregation(options =>
        {
            var service = new SwaggerAggregationService { DocumentUri = new Uri("https://service.internal/spec") };
            service.Headers["Authorization"] = "Bearer credential-791f4000\r\nInjected: value";
            options.Services.Add("orders", service);
        }));

        Assert.DoesNotContain("credential-791f4000", error.ToString());
    }

    [Fact]
    public async Task Empty_allowlist_registration_and_resolution_make_no_request()
    {
        var services = new ServiceCollection();
        services.AddSwaggerDocumentAggregation(_ => { });
        await using var provider = services.BuildServiceProvider();
        var aggregator = provider.GetRequiredService<ISwaggerDocumentAggregator>();

        var error = await Assert.ThrowsAsync<SwaggerDocumentAggregationException>(() => aggregator.GetDocumentAsync("orders"));

        Assert.Equal(SwaggerAggregationFailure.UnknownService, error.Failure);
    }

    [Fact]
    public void Invalid_budgets_fail_before_registering_the_service()
    {
        foreach (var configure in new Action<SwaggerAggregationOptions>[]
        {
            options => options.Timeout = TimeSpan.Zero,
            options => options.Timeout = TimeSpan.FromMilliseconds(-1),
            options => options.MaxResponseBytes = 0,
            options => options.CacheDuration = TimeSpan.FromSeconds(-1)
        })
        {
            var services = new ServiceCollection();
            Assert.Throws<ArgumentException>(() => services.AddSwaggerDocumentAggregation(configure));
            Assert.DoesNotContain(services, descriptor => descriptor.ServiceType == typeof(ISwaggerDocumentAggregator));
        }
    }
}
