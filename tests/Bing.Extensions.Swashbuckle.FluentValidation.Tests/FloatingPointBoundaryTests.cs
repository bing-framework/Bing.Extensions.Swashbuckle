using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using Bing.Swashbuckle.FluentValidation.Internal;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.Swagger;
using Xunit;
using static Bing.Extensions.Swashbuckle.FluentValidation.Tests.ProjectionTests;

namespace Bing.Extensions.Swashbuckle.FluentValidation.Tests;

public class FloatingPointBoundaryTests
{
    [Theory]
    [InlineData(0.10000000000000002d, "0.10000000000000002")]
    [InlineData(1.0000000000000004d, "1.0000000000000004")]
    [InlineData(-0.10000000000000002d, "-0.10000000000000002")]
    [InlineData(1e-28d, "0.0000000000000000000000000001")]
    public void Double_comparisons_preserve_roundtrip_boundaries(double boundary, string expected)
    {
        var validator = new InlineValidator<FloatingPointRequest>();
        validator.RuleFor(x => x.Amount).LessThan(boundary);
        var diagnostics = new List<string>();

        var constraint = Assert.Single(Read(validator, diagnostics));

        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), constraint.Maximum);
        Assert.True(constraint.ExclusiveMaximum);
        Assert.Empty(diagnostics);
    }

    [Fact]
    public void Single_comparisons_preserve_roundtrip_boundaries()
    {
        var validator = new InlineValidator<FloatingPointRequest>();
        validator.RuleFor(x => x.SingleAmount).GreaterThanOrEqualTo(1.2345678f);
        var diagnostics = new List<string>();

        var constraint = Assert.Single(Read(validator, diagnostics));

        Assert.Equal(1.2345678m, constraint.Minimum);
        Assert.False(constraint.ExclusiveMinimum);
        Assert.Empty(diagnostics);
    }

    [Theory]
    [InlineData(1e-29d)]
    [InlineData(-1e-29d)]
    [InlineData(1e29d)]
    [InlineData(double.Epsilon)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    [InlineData(1.2345678901234567e-20d)]
    public void Double_boundaries_that_decimal_cannot_roundtrip_are_diagnosed_and_skipped(double boundary)
    {
        var validator = new InlineValidator<FloatingPointRequest>();
        validator.RuleFor(x => x.Amount).GreaterThan(boundary);
        var diagnostics = new List<string>();

        Assert.Empty(Read(validator, diagnostics));

        Assert.Equal(new[] { "NUMERIC_PRECISION:Amount" }, diagnostics);
    }

    [Fact]
    public void Single_underflow_is_diagnosed_instead_of_becoming_a_zero_boundary()
    {
        var validator = new InlineValidator<FloatingPointRequest>();
        validator.RuleFor(x => x.SingleAmount).GreaterThan(1e-29f);
        var diagnostics = new List<string>();

        Assert.Empty(Read(validator, diagnostics));

        Assert.Equal(new[] { "NUMERIC_PRECISION:SingleAmount" }, diagnostics);
    }

    [Fact]
    public void Between_does_not_publish_a_partial_range_when_one_boundary_cannot_roundtrip()
    {
        var validator = new InlineValidator<FloatingPointRequest>();
        validator.RuleFor(x => x.Amount).InclusiveBetween(1e-29d, 1d);
        var diagnostics = new List<string>();

        Assert.Empty(Read(validator, diagnostics));

        Assert.Equal(new[] { "NUMERIC_PRECISION:Amount" }, diagnostics);
    }

    [Fact]
    public async Task Narrow_floating_point_interval_remains_valid_in_document_and_runtime_request()
    {
        await using var app = await Start(configure: options => options.AddModel<FloatingPointRequest, NarrowIntervalValidator>(),
            services: services => services.AddScoped<IValidator<FloatingPointRequest>, NarrowIntervalValidator>(),
            endpoints: app => app.MapPost("/floating-point", (FloatingPointRequest request, IValidator<FloatingPointRequest> validator) =>
                validator.Validate(request).IsValid ? Results.Ok(request) : Results.BadRequest()));

        var document = app.Services.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");
        var amount = Resolve(document.Paths["/floating-point"].Operations[OperationType.Post]
            .RequestBody.Content["application/json"].Schema, document).Properties["amount"];

        Assert.Equal(1m, amount.Minimum);
        Assert.Equal(1.0000000000000004m, amount.Maximum);
        Assert.True(amount.ExclusiveMinimum);
        Assert.True(amount.ExclusiveMaximum);
        Assert.Equal(HttpStatusCode.OK, (await app.GetTestClient().PostAsJsonAsync("/floating-point",
            new FloatingPointRequest { Amount = 1.0000000000000002d })).StatusCode);
    }

    [Fact]
    public async Task Numeric_precision_diagnostic_can_fail_generation_with_operation_and_member_context()
    {
        await using var app = await Start(configure: options =>
        {
            options.AddModel<FloatingPointRequest, UnderflowValidator>();
            options.Errors.Add("NUMERIC_PRECISION");
        }, services: services => services.AddScoped<IValidator<FloatingPointRequest>, UnderflowValidator>(),
            endpoints: app => app.MapPost("/underflow", (FloatingPointRequest request) => request));

        var error = Assert.Throws<InvalidOperationException>(() => app.Services.GetRequiredService<ISwaggerProvider>().GetSwagger("v1"));

        Assert.Contains("NUMERIC_PRECISION", error.Message);
        Assert.Contains("POST /underflow", error.Message);
        Assert.Contains("UnderflowValidator Amount", error.Message);
        Assert.Contains("roundtrip precision", error.Message);
    }

    private static IReadOnlyList<RuleConstraint> Read(IValidator validator, ICollection<string> diagnostics)
        => RuleReader.Read(validator, Array.Empty<string>(), true, false,
            (code, member) => diagnostics.Add(code + ":" + member));

    public sealed class FloatingPointRequest
    {
        public double Amount { get; set; }
        public float SingleAmount { get; set; }
    }

    public sealed class NarrowIntervalValidator : AbstractValidator<FloatingPointRequest>
    {
        public NarrowIntervalValidator() => RuleFor(x => x.Amount).ExclusiveBetween(1d, 1.0000000000000004d);
    }

    public sealed class UnderflowValidator : AbstractValidator<FloatingPointRequest>
    {
        public UnderflowValidator() => RuleFor(x => x.Amount).GreaterThan(1e-29d);
    }
}
