using System.Reflection;
using System.Text.Json;
using Bing.Swashbuckle;
using Bing.Swashbuckle.Attributes;
using Bing.Swashbuckle.Examples;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi.Models;
using Xunit;

namespace Bing.Extensions.Swashbuckle.Tests;

public class ExamplesRootIntegrationTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Actual_ApiExplorer_root_gets_multi_model_provider_examples(bool mvc)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddControllers().ConfigureApplicationPartManager(manager =>
        {
            manager.FeatureProviders.Clear();
            if (mvc) manager.FeatureProviders.Add(new RootControllerProvider());
        });
        builder.Services.AddSwaggerExamples(options => options
            .AddProvider<ExamplesTests.OrderDto, ExamplesTests.MultiModelExamples>()
            .AddProvider<string, ExamplesTests.MultiModelExamples>());
        builder.Services.AddSwaggerEx(options => options.AddSwaggerGenAction = swagger =>
        {
            swagger.SwaggerDoc("v1", new OpenApiInfo { Title = "Root examples", Version = "v1" });
            swagger.EnableExamples();
        });
        await using var app = builder.Build();
        app.UseSwaggerEx();
        if (mvc) app.MapControllers();
        else app.MapPost("/", (ExamplesTests.OrderDto order) => order.Value)
            .Produces<string>(200, "application/json")
            .WithMetadata(new SwaggerRequestExampleAttribute(typeof(ExamplesTests.MultiModelExamples)) { ParameterName = "order" },
                new SwaggerResponseExampleAttribute(200, typeof(ExamplesTests.MultiModelExamples)));
        await app.StartAsync();
        using var json = JsonDocument.Parse(await app.GetTestClient().GetStringAsync("/swagger/v1/swagger.json"));
        var operation = json.RootElement.GetProperty("paths").GetProperty("/").GetProperty("post");
        Assert.NotEmpty(operation.GetProperty("requestBody").GetProperty("content").GetProperty("application/json").GetProperty("examples").EnumerateObject());
        Assert.NotEmpty(operation.GetProperty("responses").GetProperty("200").GetProperty("content").GetProperty("application/json").GetProperty("examples").EnumerateObject());
    }

    private sealed class RootControllerProvider : IApplicationFeatureProvider<ControllerFeature>
    {
        public void PopulateFeature(IEnumerable<ApplicationPart> parts, ControllerFeature feature) => feature.Controllers.Add(typeof(ExampleRootController).GetTypeInfo());
    }
}

[ApiController, Route("")]
internal sealed class ExampleRootController : ControllerBase
{
    [HttpPost, Produces("application/json")]
    [SwaggerRequestExample(typeof(ExamplesTests.MultiModelExamples), ParameterName = "order")]
    [SwaggerResponseExample(200, typeof(ExamplesTests.MultiModelExamples))]
    public string Create([FromBody] ExamplesTests.OrderDto order) => order.Value;
}
