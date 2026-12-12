using System.Text.Json;
using System.Text.Json.Serialization;
using Bing.Swashbuckle.FluentValidation;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.Swagger;
using Swashbuckle.AspNetCore.SwaggerGen;
using Xunit;
using static Bing.Extensions.Swashbuckle.FluentValidation.Tests.ProjectionTests;

namespace Bing.Extensions.Swashbuckle.FluentValidation.Tests;

public class ContractTests
{
    [Fact]
    public async Task Custom_scalar_converter_is_diagnosed_without_imposing_incompatible_rules()
    {
        var diagnostics = new List<SwaggerValidationDiagnostic>();
        await using var app = await Start(configure: o => { o.AddModel<Converted, ConvertedValidator>(); o.OnDiagnostic = diagnostics.Add; },
            services: s => s.AddScoped<IValidator<Converted>, ConvertedValidator>(),
            swagger: s => s.MapType<Converted>(() => new OpenApiSchema { Type = "string" }),
            endpoints: app => app.MapPost("/converted", (Converted request) => request));
        var document = app.Services.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");
        Assert.Equal("string", Resolve(document.Paths["/converted"].Operations[OperationType.Post].RequestBody.Content["application/json"].Schema, document).Type);
        Assert.Contains(diagnostics, d => d.Code == "UNMAPPED_MEMBER" && d.Member == "Name");
    }

    [Fact]
    public async Task Existing_allof_bounds_cannot_hide_an_empty_constraint_intersection()
    {
        await using var app = await Start(configure: o => o.AddModel<Amount, AmountValidator>(),
            services: s => s.AddScoped<IValidator<Amount>, AmountValidator>(),
            swagger: s => s.SchemaFilter<BoundsFilter>(), endpoints: app => app.MapPost("/bounds", (Amount request) => request));
        var error = Assert.Throws<InvalidOperationException>(() => app.Services.GetRequiredService<ISwaggerProvider>().GetSwagger("v1"));
        Assert.Contains("SCHEMA_CONFLICT", error.ToString());
        Assert.Contains("Value", error.ToString());
    }

    [JsonConverter(typeof(ScalarConverter))]
    public class Converted { public string Name { get; set; } }
    public class ConvertedValidator : AbstractValidator<Converted>
    { public ConvertedValidator() { RuleFor(x => x.Name).MinimumLength(4); } }
    public class ScalarConverter : JsonConverter<Converted>
    {
        public override Converted Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => new() { Name = reader.GetString() };
        public override void Write(Utf8JsonWriter writer, Converted value, JsonSerializerOptions options) => writer.WriteStringValue(value.Name);
    }
    public class Amount { public decimal Value { get; set; } }
    public class AmountValidator : AbstractValidator<Amount>
    { public AmountValidator() { RuleFor(x => x.Value).LessThan(5m); } }
    public class BoundsFilter : ISchemaFilter
    {
        public void Apply(OpenApiSchema schema, SchemaFilterContext context)
        {
            if (context.Type == typeof(Amount)) schema.Properties["value"].AllOf.Add(new OpenApiSchema { Minimum = 10m });
        }
    }
}
