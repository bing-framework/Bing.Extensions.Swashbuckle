using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Bing.Swashbuckle;
using Bing.Swashbuckle.FluentValidation;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.Swagger;
using Swashbuckle.AspNetCore.SwaggerGen;
using Xunit;

namespace Bing.Extensions.Swashbuckle.FluentValidation.Tests;

public class ProjectionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Request_is_isolated_from_response_and_runtime_validation_remains_host_owned(bool extended)
    {
        await using var app = await Start(extended);
        var document = app.Services.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");
        var operation = document.Paths["/fv/minimal"].Operations[OperationType.Post];
        var request = Resolve(operation.RequestBody.Content["application/json"].Schema, document);
        var response = Resolve(operation.Responses["200"].Content["application/json"].Schema, document);
        Assert.Equal(2, Resolve(request.Properties["display_name"], document).MinLength);
        Assert.Equal(20, Resolve(request.Properties["display_name"], document).MaxLength);
        Assert.False(Resolve(request.Properties["display_name"], document).Nullable);
        Assert.DoesNotContain("display_name", request.Required);
        Assert.Null(response.Properties["display_name"].MinLength);
        Assert.Equal(-5m, request.Properties["quantity"].Minimum);
        Assert.Equal(8m, request.Properties["quantity"].Maximum);
        Assert.Contains("code", request.Required);
        Assert.Equal(0, app.Services.GetRequiredService<Calls>().Predicates);
        Assert.Equal(app.Services.GetRequiredService<Calls>().Constructed, app.Services.GetRequiredService<Calls>().Disposed);
        Assert.DoesNotContain(operation.Extensions.Keys, x => x.Contains("internal-validation"));
        var client = app.GetTestClient();
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/fv/minimal", new Request { Name = "x", Code = "a" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/fv/minimal", new Request { Name = "valid", Code = "a" })).StatusCode);
    }

    [Fact]
    public async Task Operation_selection_and_required_opt_in_do_not_change_other_operations()
    {
        await using var app = await Start(configure: options =>
        {
            options.InferRequiredFor<Request>(x => x.Name);
            options.SelectOperation = context => context.OperationId == "Update"
                ? SwaggerValidationSelection.For<RequestValidator>("Update")
                : context.OperationId == "Skip" ? SwaggerValidationSelection.Skip : null;
        });
        var document = app.Services.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");
        OpenApiSchema Body(string path) => Resolve(document.Paths[path].Operations[OperationType.Post].RequestBody.Content["application/json"].Schema, document);
        Assert.Contains("display_name", Body("/fv/minimal").Required);
        Assert.Equal(3, Body("/fv/update").Properties["display_name"].MaxLength);
        Assert.Null(Body("/fv/update").Properties["display_name"].MinLength);
        Assert.Null(Body("/fv/skip").Properties["display_name"].MaxLength);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Path_conversion_and_registration_order_do_not_break_identity(bool adapterFirst)
    {
        await using var app = await Start(adapterFirst: adapterFirst, swagger: options => options.ShowUrlMode(Bing.Swashbuckle.Core.UrlShowMode.AllUppercase));
        var document = app.Services.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");
        var body = Resolve(document.Paths["/FV/MINIMAL"].Operations[OperationType.Post].RequestBody.Content["application/json"].Schema, document);
        Assert.Equal(2, body.Properties["display_name"].MinLength);
    }

    [Fact]
    public async Task Cache_returns_independent_documents_without_reconstructing_validators()
    {
        await using var app = await Start(cache: true);
        var provider = app.Services.GetRequiredService<ISwaggerProvider>();
        var first = provider.GetSwagger("v1");
        var calls = app.Services.GetRequiredService<Calls>();
        var count = calls.Constructed;
        var firstBody = Resolve(first.Paths["/fv/minimal"].Operations[OperationType.Post].RequestBody.Content["application/json"].Schema, first);
        firstBody.Properties["display_name"].MinLength = 999;
        var second = await app.Services.GetRequiredService<IAsyncSwaggerProvider>().GetSwaggerAsync("v1");
        Assert.Equal(count, calls.Constructed);
        Assert.Equal(2, Resolve(second.Paths["/fv/minimal"].Operations[OperationType.Post].RequestBody.Content["application/json"].Schema, second).Properties["display_name"].MinLength);
    }

    [Fact]
    public void Identical_registration_is_idempotent_but_conflicting_mapping_fails()
    {
        var services = new ServiceCollection();
        services.AddSwaggerFluentValidation(x => x.AddModel<Request, RequestValidator>());
        services.AddSwaggerFluentValidation(x => x.AddModel<Request, RequestValidator>());
        Assert.Single(services, x => x.ServiceType == typeof(SwaggerFluentValidationOptions));
        Assert.Throws<InvalidOperationException>(() => services.AddSwaggerFluentValidation(x => x.AddModel<Request, OtherValidator>()));
    }

    internal static OpenApiSchema Resolve(OpenApiSchema schema, OpenApiDocument document)
        => schema.Reference == null ? schema : document.Components.Schemas[schema.Reference.Id];

    internal static async Task<WebApplication> Start(bool extended = false, bool adapterFirst = false, bool cache = false,
        Action<SwaggerFluentValidationOptions> configure = null, Action<SwaggerGenOptions> swagger = null,
        Action<IServiceCollection> services = null, Action<WebApplication> endpoints = null)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Host.UseDefaultServiceProvider(x => x.ValidateScopes = true);
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton<Calls>();
        builder.Services.AddScoped<IValidator<Request>, RequestValidator>();
        builder.Services.AddControllers().AddApplicationPart(typeof(ValidationController).Assembly);
        builder.Services.AddEndpointsApiExplorer();
        void Register() => builder.Services.AddSwaggerFluentValidation(options => { options.AddModel<Request, RequestValidator>(); configure?.Invoke(options); });
        if (adapterFirst) Register();
        if (extended) builder.Services.AddSwaggerEx(options => options.AddSwaggerGenAction = gen => gen.SwaggerDoc("v1", new OpenApiInfo { Title = "FV", Version = "v1" }));
        else builder.Services.AddSwaggerGen(options => options.SwaggerDoc("v1", new OpenApiInfo { Title = "FV", Version = "v1" }));
        if (swagger != null) builder.Services.Configure(swagger);
        if (!adapterFirst) Register();
        if (cache) builder.Services.AddSwaggerCaching();
        services?.Invoke(builder.Services);
        var app = builder.Build();
        app.UseSwagger();
        app.MapControllers();
        app.MapPost("/fv/minimal", async (Request request, IValidator<Request> validator) =>
        {
            var result = await validator.ValidateAsync(request);
            return result.IsValid ? Results.Ok(request) : Results.ValidationProblem(result.Errors.GroupBy(x => x.PropertyName).ToDictionary(x => x.Key, x => x.Select(e => e.ErrorMessage).ToArray()));
        }).WithName("Create").Produces<Request>().ProducesValidationProblem();
        app.MapPost("/fv/update", (Request request) => request).WithName("Update");
        app.MapPost("/fv/skip", (Request request) => request).WithName("Skip");
        endpoints?.Invoke(app);
        await app.StartAsync();
        return app;
    }

    public class Request
    {
        [JsonPropertyName("display_name")] public string Name { get; set; }
        public int Quantity { get; set; }
        [Required] public string Code { get; set; }
    }
    public class Calls { public int Constructed; public int Disposed; public int Predicates; }
    public class RequestValidator : AbstractValidator<Request>, IDisposable
    {
        private readonly Calls _calls;
        public RequestValidator(Calls calls)
        {
            _calls = calls;
            Interlocked.Increment(ref calls.Constructed);
            RuleFor(x => x.Name).NotNull().Length(2, 20);
            RuleFor(x => x.Quantity).InclusiveBetween(-5, 8);
            RuleFor(x => x.Code).Must(_ => { Interlocked.Increment(ref calls.Predicates); return true; });
            RuleSet("Update", () => RuleFor(x => x.Name).MaximumLength(3));
        }
        public void Dispose() => Interlocked.Increment(ref _calls.Disposed);
    }
    public class OtherValidator : AbstractValidator<Request> { }
}

[ApiController]
[Route("fv/controller")]
public class ValidationController : ControllerBase
{
    [HttpPost]
    public async Task<ActionResult<ProjectionTests.Request>> Post(ProjectionTests.Request request, [FromServices] IValidator<ProjectionTests.Request> validator)
    {
        var result = await validator.ValidateAsync(request);
        if (!result.IsValid) return BadRequest(new ValidationProblemDetails(result.Errors.GroupBy(x => x.PropertyName).ToDictionary(x => x.Key, x => x.Select(e => e.ErrorMessage).ToArray())));
        return request;
    }
}
