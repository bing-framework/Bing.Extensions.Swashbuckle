using System.Text.Json;
using Bing.Swashbuckle;
using Bing.Swashbuckle.Examples;
using Bing.Swashbuckle.FluentValidation;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.Swagger;
using Swashbuckle.AspNetCore.SwaggerGen;
using Xunit;
using static Bing.Extensions.Swashbuckle.FluentValidation.Tests.ProjectionTests;

namespace Bing.Extensions.Swashbuckle.FluentValidation.Tests;

public class LifecycleAndExportTests
{
    [Fact]
    public async Task Failed_generation_is_not_cached_and_concurrent_retry_is_coalesced()
    {
        var state = new FailureState();
        await using var app = await Start(cache: true, configure: o => o.AddModel<Value, FailingValidator>(),
            services: s => { s.AddSingleton(state); s.AddScoped<IValidator<Value>, FailingValidator>(); },
            endpoints: app => app.MapPost("/retry", (Value value) => value));
        var provider = app.Services.GetRequiredService<ISwaggerProvider>();
        var error = Assert.Throws<InvalidOperationException>(() => provider.GetSwagger("v1"));
        Assert.Contains("VALIDATOR_RESOLUTION", error.ToString());
        var documents = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => provider.GetSwagger("v1"))));
        Assert.Equal(2, state.Created);
        Assert.Equal(1, state.Disposed);
        Assert.All(documents, doc => Assert.Equal(1, Resolve(doc.Paths["/retry"].Operations[OperationType.Post].RequestBody.Content["application/json"].Schema, doc).Properties["name"].MinLength));
        Assert.NotSame(documents[0], documents[1]);
    }

    [Fact]
    public async Task Independent_applications_keep_configuration_and_scopes_separate()
    {
        await using var first = await Start(configure: x => x.InferRequiredFor<Request>());
        await using var second = await Start();
        var a = first.Services.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");
        var b = second.Services.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");
        Assert.Contains("display_name", Resolve(a.Paths["/fv/minimal"].Operations[OperationType.Post].RequestBody.Content["application/json"].Schema, a).Required);
        Assert.DoesNotContain("display_name", Resolve(b.Paths["/fv/minimal"].Operations[OperationType.Post].RequestBody.Content["application/json"].Schema, b).Required);
    }

    [Fact]
    public async Task Diagnostics_can_fail_generation_and_identify_the_operation_member_and_validator()
    {
        await using var app = await Start(configure: o => o.Errors.Add("UNSUPPORTED_RULE"));
        var error = Assert.Throws<InvalidOperationException>(() => app.Services.GetRequiredService<ISwaggerProvider>().GetSwagger("v1"));
        Assert.Contains("UNSUPPORTED_RULE", error.ToString());
        Assert.Contains("POST /fv/", error.ToString());
        Assert.Contains("RequestValidator Code", error.ToString());
    }

    [Fact]
    public async Task Pure_async_disposal_dependency_has_a_clear_document_generation_diagnostic()
    {
        await using var app = await Start(configure: o => o.AddModel<Value, AsyncDisposableValidator>(),
            services: s => s.AddScoped<IValidator<Value>, AsyncDisposableValidator>(),
            endpoints: app => app.MapPost("/async-dispose", (Value value) => value));
        var error = Assert.Throws<InvalidOperationException>(() => app.Services.GetRequiredService<ISwaggerProvider>().GetSwagger("v1"));
        Assert.Contains("SCOPE_DISPOSAL", error.ToString());
    }

    [Fact]
    public async Task Async_preparation_snapshot_reaches_examples_and_validation_in_their_own_scopes()
    {
        var state = new PreparedState();
        await using var app = await Start(cache: true, configure: o => o.AddModel<Value, PreparedValidator>(), services: s =>
        {
            s.AddSingleton(state);
            s.AddSwaggerDocumentPreparation<PreparedValues>();
            s.AddScoped<IValidator<Value>, PreparedValidator>();
            s.AddSwaggerExamples(x => x.AddDefaultProvider<Value, PreparedExamples>());
        }, swagger: gen => gen.EnableExamples(), endpoints: app => app.MapPost("/prepared", (Value value) => value));
        for (var expected = 3; expected <= 4; expected++)
        {
            state.Minimum = expected;
            var document = await app.Services.BuildSwaggerAsync("v1");
            var media = document.Paths["/prepared"].Operations[OperationType.Post].RequestBody.Content["application/json"];
            Assert.Equal(expected, Resolve(media.Schema, document).Properties["name"].MinLength);
            var example = Assert.IsType<OpenApiObject>(media.Examples["prepared"].Value);
            Assert.Equal(new string('x', expected), Assert.IsType<OpenApiString>(example["name"]).Value);
        }
        Assert.Equal(2, state.Disposals);
        Assert.Null(app.Services.GetRequiredService<SwaggerDocumentSnapshotAccessor>().Current);
    }

    [Fact]
    public async Task Cache_and_exports_preserve_exact_enum_examples_extensions_and_request_constraints()
    {
        await using var app = await Start(extended: true, cache: true,
            configure: o => o.AddModel<Value, ValueValidator>(), services: s =>
            {
                s.AddScoped<IValidator<Value>, ValueValidator>();
                s.AddSwaggerExamples(x => x.AddDefaultProvider<Value, ValueExamples>());
            }, swagger: gen => { gen.ShowEnumMetadata(); gen.EnableExamples(); gen.SchemaFilter<ExtensionFilter>(); },
            endpoints: app => app.MapPost("/exact", (Value value) => value).WithName("Exact"));
        var provider = app.Services.GetRequiredService<ISwaggerProvider>();
        provider.GetSwagger("v1");
        var cached = provider.GetSwagger("v1");
        var operation = cached.Paths["/exact"].Operations[OperationType.Post];
        Assert.Contains("default", operation.RequestBody.Content["application/json"].Examples.Keys);
        Assert.Contains("x-test", Resolve(operation.RequestBody.Content["application/json"].Schema, cached).Extensions.Keys);
        Assert.Equal("fallback", Assert.IsType<OpenApiString>(Resolve(operation.RequestBody.Content["application/json"].Schema, cached).Properties["name"].Default).Value);
        var directory = Path.Combine(Path.GetTempPath(), "bing-fv-export-" + Guid.NewGuid().ToString("N"));
        try
        {
            foreach (var swagger2 in new[] { false, true })
            {
                var target = Path.Combine(directory, swagger2 ? "v2" : "v3");
                await app.Services.ExportSwaggerAsync(o => { o.OutputDirectory = target; o.DocumentNames.Add("v1"); o.Formats = SwaggerExportFormat.Json | SwaggerExportFormat.Yaml; o.SerializeAsV2 = swagger2; });
                var json = File.ReadAllText(Path.Combine(target, "openapi-v1.json"));
                var yaml = File.ReadAllText(Path.Combine(target, "openapi-v1.yaml"));
                Assert.Contains("18446744073709551615", json);
                Assert.Contains("18446744073709551615", yaml);
                Assert.Contains("x-enumNames", json);
                Assert.Contains("x-test", json);
                Assert.DoesNotContain("internal-validation", json);
                using var parsed = JsonDocument.Parse(json);
                var schemas = parsed.RootElement.GetProperty(swagger2 ? "definitions" : "components");
                if (!swagger2) schemas = schemas.GetProperty("schemas");
                Assert.Contains(schemas.EnumerateObject(), p => p.Name.Contains("__Fv_") && p.Value.TryGetProperty("properties", out var properties) &&
                    properties.TryGetProperty("name", out var name) && name.TryGetProperty("minLength", out var min) && min.GetInt32() == 1);
            }
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Fact]
    public async Task Explicit_portable_pattern_is_applied_only_to_the_selected_unconditional_rule()
    {
        await using var app = await Start(configure: o => o.AddModel<Value, PatternValidator>().UsePortablePatternFor<Value, PatternValidator>(x => x.Name, "^[A-Z]+$"),
            services: s => s.AddScoped<IValidator<Value>, PatternValidator>(), endpoints: app => app.MapPost("/pattern", (Value value) => value));
        var doc = app.Services.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");
        Assert.Equal("^[A-Z]+$", Resolve(doc.Paths["/pattern"].Operations[OperationType.Post].RequestBody.Content["application/json"].Schema, doc).Properties["name"].Pattern);
    }

    public enum Limit : ulong { Maximum = ulong.MaxValue }
    public class Value { public string Name { get; set; } public Limit Limit { get; set; } }
    public class ValueValidator : AbstractValidator<Value>
    { public ValueValidator() { RuleFor(x => x.Name).NotEmpty(); } }
    public class PatternValidator : AbstractValidator<Value>
    { public PatternValidator() { RuleFor(x => x.Name).Matches("^[A-Z]+$"); } }
    public class ValueExamples : ISwaggerExamplesProvider<Value>
    { public IEnumerable<SwaggerExample<Value>> GetExamples() { yield return new("default", new Value { Name = "valid", Limit = Limit.Maximum }); } }
    public class PreparedState { public int Minimum; public int Disposals; }
    public class PreparedValues(PreparedState state) : ISwaggerDocumentPreparation, IAsyncDisposable
    {
        public async Task PrepareAsync(SwaggerDocumentBuildContext context, CancellationToken cancellationToken)
        {
            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();
            context.Add("minimum", state.Minimum.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        public async ValueTask DisposeAsync() { await Task.Yield(); Interlocked.Increment(ref state.Disposals); }
    }
    public class PreparedValidator : AbstractValidator<Value>
    {
        public PreparedValidator(SwaggerDocumentSnapshotAccessor accessor)
        { RuleFor(x => x.Name).MinimumLength(int.Parse(accessor.Current.Values["minimum"], System.Globalization.CultureInfo.InvariantCulture)); }
    }
    public class PreparedExamples(SwaggerDocumentSnapshotAccessor accessor) : ISwaggerExamplesProvider<Value>
    {
        public IEnumerable<SwaggerExample<Value>> GetExamples()
        {
            var minimum = int.Parse(accessor.Current.Values["minimum"], System.Globalization.CultureInfo.InvariantCulture);
            yield return new SwaggerExample<Value>("prepared", new Value { Name = new string('x', minimum), Limit = Limit.Maximum });
        }
    }
    public class ExtensionFilter : ISchemaFilter
    {
        public void Apply(OpenApiSchema schema, SchemaFilterContext context)
        {
            if (context.Type != typeof(Value)) return;
            schema.Extensions["x-test"] = new OpenApiObject { ["enabled"] = new OpenApiBoolean(true) };
            schema.Properties["name"].Default = new OpenApiString("fallback");
        }
    }
    public class FailureState { public int Created; public int Disposed; }
    public class FailingValidator : AbstractValidator<Value>, IDisposable
    {
        private readonly FailureState _state;
        public FailingValidator(FailureState state)
        {
            _state = state;
            if (Interlocked.Increment(ref state.Created) == 1) throw new InvalidOperationException("first attempt");
            RuleFor(x => x.Name).NotEmpty();
        }
        public void Dispose() => Interlocked.Increment(ref _state.Disposed);
    }
    public class AsyncDisposableValidator : AbstractValidator<Value>, IAsyncDisposable
    {
        public AsyncDisposableValidator() { RuleFor(x => x.Name).NotEmpty(); }
        public ValueTask DisposeAsync() => default;
    }
}
