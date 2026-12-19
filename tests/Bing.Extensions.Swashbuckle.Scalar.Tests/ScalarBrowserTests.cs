using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.Extensions.Hosting;
using System.Diagnostics;
using Bing.Swashbuckle;
using Bing.Swashbuckle.Core.Authorization;
using Bing.Swashbuckle.Scalar;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi.Models;
using Xunit;

public sealed class ScalarBrowserTests
{
    private sealed class ScalarBrowserTheoryAttribute : TheoryAttribute
    {
        public ScalarBrowserTheoryAttribute()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("BING_SCALAR_BROWSER")))
                Skip = "Set BING_SCALAR_BROWSER to run the local standalone UI in Chromium.";
        }
    }

    [ScalarBrowserTheory]
    [InlineData(null)]
    [InlineData(SwaggerContentSecurityPolicyMode.Nonce)]
    [InlineData(SwaggerContentSecurityPolicyMode.Hash)]
    public async Task Standalone_ui_can_read_debug_and_log_out_under_pathbase(SwaggerContentSecurityPolicyMode? mode)
    {
        var script = Environment.GetEnvironmentVariable("BING_SCALAR_BROWSER");
        var asset = Environment.GetEnvironmentVariable("BING_SCALAR_SCRIPT");
        var evidence = Path.Combine(Environment.GetEnvironmentVariable("BING_SCALAR_EVIDENCE"), Environment.Version.ToString());
        if (mode.HasValue) evidence = Path.Combine(evidence, mode.Value.ToString());
        using var host = new HostBuilder().ConfigureWebHost(web => web.UseKestrel().UseUrls("http://127.0.0.1:0")
            .ConfigureServices(services =>
            {
                services.AddControllers().AddApplicationPart(typeof(OrdersController).Assembly);
                services.AddSwaggerEx(options =>
                {
                    options.RoutePrefix = "docs";
                    if (mode.HasValue)
                        options.ContentSecurityPolicy = new SwaggerContentSecurityPolicyOptions
                        {
                            Mode = mode.Value,
                            PolicyFactory = context => context.Page == SwaggerContentSecurityPolicyPage.Scalar
                                ? context.DefaultPolicy.Replace("style-src-attr 'none'",
                                    "style-src-elem 'self' 'unsafe-inline'; style-src-attr 'unsafe-inline'")
                                : context.DefaultPolicy
                        };
                    options.SwaggerAuthorizations.Add(new SwaggerAuthorizationUser("test", "test"));
                    options.UseSwaggerAction = swagger => swagger.RouteTemplate = "openapi/{documentName}.json";
                    options.AddSwaggerGenAction = gen => gen.SwaggerDoc("v1", new OpenApiInfo { Title = "Orders", Version = "1" });
                });
            })
            .Configure(app =>
            {
                app.UsePathBase("/tenant");
                app.UseSwaggerExWithScalar(asset, "/openapi/v1.json");
                app.UseRouting();
                app.UseEndpoints(routes => routes.MapControllers());
            })).Build();
        await host.StartAsync();
        var address = host.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>().Addresses.Single();
        using var process = Process.Start(new ProcessStartInfo("node")
        {
            ArgumentList = { script, address + "/tenant/docs", evidence, mode?.ToString() ?? "Off" },
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
        });
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await Task.WhenAll(stdout, stderr);
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, await stderr);
        Assert.Contains("SCALAR_COMPAT_PASS", await stdout);
    }
}

[ApiController]
[Route("api/orders")]
public sealed class OrdersController : ControllerBase
{
    [HttpGet]
    public string[] Get() => Enumerable.Range(1, 80).Select(i => $"order-{i}").ToArray();
}
