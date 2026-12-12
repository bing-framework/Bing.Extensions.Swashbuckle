using System.Collections.Concurrent;
using System.IO.Compression;
using System.Net;
using System.Text;
using Bing.Swashbuckle.Aggregation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;
using static Bing.Extensions.Swashbuckle.Aggregation.Tests.TestDocuments;

namespace Bing.Extensions.Swashbuckle.Aggregation.Tests;

public class HttpTransportTests
{
    [Fact]
    public async Task Built_in_transport_does_not_follow_redirects_or_send_host_credentials_to_the_target()
    {
        var requests = new ConcurrentQueue<string>();
        await using var upstream = await StartUpstream(async context =>
        {
            requests.Enqueue(context.Request.Path);
            if (context.Request.Path == "/start")
            {
                context.Response.Redirect("/target");
                return;
            }
            await context.Response.WriteAsync(OpenApi);
        });
        using var provider = Services(upstream, options => options.Services["orders"].Headers["Authorization"] = "Bearer host-only");

        var error = await Assert.ThrowsAsync<SwaggerDocumentAggregationException>(() =>
            provider.GetRequiredService<ISwaggerDocumentAggregator>().GetDocumentAsync("orders"));

        Assert.Equal(SwaggerAggregationFailure.UpstreamStatus, error.Failure);
        Assert.Equal(StatusCodes.Status302Found, error.UpstreamStatusCode);
        Assert.Equal(new[] { "/start" }, requests.ToArray());
    }

    [Fact]
    public async Task Built_in_transport_does_not_replay_upstream_cookies()
    {
        var cookies = new ConcurrentQueue<string>();
        await using var upstream = await StartUpstream(async context =>
        {
            cookies.Enqueue(context.Request.Headers.Cookie.ToString());
            context.Response.Headers.SetCookie = "upstream-session=must-not-replay; Path=/";
            await context.Response.WriteAsync(OpenApi);
        });
        using var provider = Services(upstream, options => options.CacheDuration = TimeSpan.Zero);
        var aggregator = provider.GetRequiredService<ISwaggerDocumentAggregator>();

        await aggregator.GetDocumentAsync("orders");
        await aggregator.GetDocumentAsync("orders");

        Assert.Equal(new[] { "", "" }, cookies.ToArray());
    }

    [Fact]
    public async Task Built_in_decompression_cannot_bypass_the_response_body_limit()
    {
        using var compressed = new MemoryStream();
        using (var gzip = new GZipStream(compressed, CompressionMode.Compress, leaveOpen: true))
            gzip.Write(Encoding.UTF8.GetBytes(new string('x', 1024)));
        var bytes = compressed.ToArray();
        Assert.True(bytes.Length < 64);
        await using var upstream = await StartUpstream(async context =>
        {
            context.Response.Headers.ContentEncoding = "gzip";
            context.Response.ContentLength = bytes.Length;
            await context.Response.Body.WriteAsync(bytes);
        });
        using var provider = Services(upstream, options => options.MaxResponseBytes = 64);

        var error = await Assert.ThrowsAsync<SwaggerDocumentAggregationException>(() =>
            provider.GetRequiredService<ISwaggerDocumentAggregator>().GetDocumentAsync("orders"));

        Assert.Equal(SwaggerAggregationFailure.ResponseTooLarge, error.Failure);
    }

    private static ServiceProvider Services(WebApplication upstream, Action<SwaggerAggregationOptions> configure)
    {
        var services = new ServiceCollection();
        services.AddSwaggerDocumentAggregation(options =>
        {
            options.Services.Add("orders", new SwaggerAggregationService { DocumentUri = new Uri(upstream.Urls.Single() + "/start") });
            configure(options);
        });
        return services.BuildServiceProvider();
    }

    private static async Task<WebApplication> StartUpstream(RequestDelegate handler)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseKestrel(options => options.Listen(IPAddress.Loopback, 0));
        var app = builder.Build();
        app.Run(handler);
        await app.StartAsync();
        return app;
    }
}
