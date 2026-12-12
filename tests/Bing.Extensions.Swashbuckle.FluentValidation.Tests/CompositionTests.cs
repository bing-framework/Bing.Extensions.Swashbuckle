using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Bing.Swashbuckle.FluentValidation;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.Swagger;
using Xunit;
using static Bing.Extensions.Swashbuckle.FluentValidation.Tests.ProjectionTests;

namespace Bing.Extensions.Swashbuckle.FluentValidation.Tests;

public class CompositionTests
{
    [Fact]
    public async Task Explicit_children_and_collection_rules_preserve_optional_parent_and_sibling_isolation()
    {
        await using var app = await Start(configure: o => o.AddModel<Order, OrderValidator>()
            .AddChild<Order, OrderValidator, Address, AddressValidator>(x => x.Address)
            .AddChild<Order, OrderValidator, Address, BillingValidator>(x => x.Billing)
            .AddCollectionChild<Order, OrderValidator, Address, AddressValidator>(x => x.Lines)
            .InferRequiredFor<Address>(), services: s =>
        {
            s.AddScoped<IValidator<Order>, OrderValidator>();
            s.AddScoped<AddressValidator>();
            s.AddScoped<IValidator<Address>, AddressValidator>();
            s.AddScoped<IValidator<Address>, BillingValidator>();
        }, endpoints: app => app.MapPost("/composition", (Order order) => order));
        var doc = app.Services.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");
        var operation = doc.Paths["/composition"].Operations[OperationType.Post];
        var body = Resolve(operation.RequestBody.Content["application/json"].Schema, doc);
        var address = Resolve(body.Properties["address"], doc);
        var billing = Resolve(body.Properties["billing"], doc);
        Assert.DoesNotContain("address", body.Required);
        Assert.Contains("city", address.Required);
        Assert.Equal(2, address.Properties["city"].MinLength);
        Assert.Equal(5, billing.Properties["city"].MinLength);
        Assert.Equal(2, Resolve(body.Properties["lines"].Items, doc).Properties["city"].MinLength);
        Assert.Equal(1, body.Properties["tags"].Items.MinLength);
        Assert.Equal(12, body.Properties["tags"].Items.MaxLength);
        Assert.False(body.Properties["tags"].Items.Nullable);
        var response = Resolve(operation.Responses["200"].Content["application/json"].Schema, doc);
        Assert.Null(Resolve(response.Properties["address"], doc).Properties["city"].MinLength);
    }

    [Fact]
    public async Task Unconnected_DI_child_is_not_projected_and_explicit_invalid_connection_is_diagnosed()
    {
        var diagnostics = new List<SwaggerValidationDiagnostic>();
        await using var app = await Start(configure: o =>
        {
            o.AddModel<Order, UnconnectedValidator>().AddChild<Order, UnconnectedValidator, Address, AddressValidator>(x => x.Address);
            o.OnDiagnostic = diagnostics.Add;
        }, services: s =>
        {
            s.AddScoped<IValidator<Order>, UnconnectedValidator>();
            s.AddScoped<IValidator<Address>, AddressValidator>();
        }, endpoints: app => app.MapPost("/unconnected", (Order order) => order));
        var doc = app.Services.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");
        var body = Resolve(doc.Paths["/unconnected"].Operations[OperationType.Post].RequestBody.Content["application/json"].Schema, doc);
        Assert.Null(Resolve(body.Properties["address"], doc).Properties["city"].MinLength);
        Assert.Contains(diagnostics, x => x.Code == "UNSAFE_COMPOSITION");
    }

    [Fact]
    public async Task Explicit_include_projects_same_model_rules_and_ignored_members_have_diagnostics()
    {
        var diagnostics = new List<SwaggerValidationDiagnostic>();
        await using var app = await Start(configure: o =>
        {
            o.AddModel<Order, IncludingValidator>().Include<Order, IncludingValidator, IncludedValidator>();
            o.OnDiagnostic = diagnostics.Add;
        }, services: s =>
        {
            s.AddScoped<IncludingValidator>();
            s.AddScoped<IValidator<Order>, IncludingValidator>();
            s.AddScoped<IValidator<Order>, IncludedValidator>();
        }, endpoints: app => app.MapPost("/include", (Order order) => order));
        var doc = app.Services.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");
        var body = Resolve(doc.Paths["/include"].Operations[OperationType.Post].RequestBody.Content["application/json"].Schema, doc);
        Assert.Equal(1, body.Properties["tags"].MinItems);
        Assert.False(body.Properties["tags"].Nullable);
        Assert.Contains(diagnostics, x => x.Code == "UNMAPPED_MEMBER" && x.Member == "Ignored");
    }

    [Fact]
    public async Task Existing_constraints_are_intersected_and_contradictions_fail_with_operation_and_member()
    {
        await using var app = await Start(configure: o => o.AddModel<Conflict, ConflictValidator>(),
            services: s => s.AddScoped<IValidator<Conflict>, ConflictValidator>(),
            endpoints: app => app.MapPost("/conflict", (Conflict request) => request));
        var error = Assert.Throws<InvalidOperationException>(() => app.Services.GetRequiredService<ISwaggerProvider>().GetSwagger("v1"));
        Assert.Contains("/conflict", error.ToString());
        Assert.Contains("Name", error.ToString());
        Assert.Contains("intersection", error.ToString());
    }

    [Fact]
    public async Task Recursive_schema_is_finite_and_response_component_remains_original()
    {
        await using var app = await Start(configure: o => o.AddModel<Node, NodeValidator>(),
            services: s => s.AddScoped<IValidator<Node>, NodeValidator>(),
            endpoints: app => app.MapPost("/recursive", (Node node) => node));
        var doc = app.Services.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");
        var op = doc.Paths["/recursive"].Operations[OperationType.Post];
        var body = Resolve(op.RequestBody.Content["application/json"].Schema, doc);
        Assert.Equal(1, body.Properties["name"].MinLength);
        Assert.NotNull(body.Properties["next"].Reference);
        Assert.Null(Resolve(op.Responses["200"].Content["application/json"].Schema, doc).Properties["name"].MinLength);
    }

    [Fact]
    public async Task Explicit_composition_cycle_is_rejected_without_infinite_recursion()
    {
        await using var app = await Start(configure: o => o.AddModel<Node, RecursiveValidator>()
            .AddChild<Node, RecursiveValidator, Node, RecursiveValidator>(x => x.Next),
            services: s => s.AddScoped<IValidator<Node>, RecursiveValidator>(),
            endpoints: app => app.MapPost("/cycle", (Node node) => node));
        var error = Assert.Throws<InvalidOperationException>(() => app.Services.GetRequiredService<ISwaggerProvider>().GetSwagger("v1"));
        Assert.Contains("COMPOSITION_CYCLE", error.ToString());
    }

    public class Order
    {
        public Address Address { get; set; }
        public Address Billing { get; set; }
        public List<Address> Lines { get; set; }
        public List<string> Tags { get; set; }
        [JsonIgnore] public string Ignored { get; set; }
    }
    public class Address { public string City { get; set; } }
    public class AddressValidator : AbstractValidator<Address>
    { public AddressValidator() { RuleFor(x => x.City).NotNull().MinimumLength(2); } }
    public class BillingValidator : AbstractValidator<Address>
    { public BillingValidator() { RuleFor(x => x.City).NotNull().MinimumLength(5); } }
    public class OrderValidator : AbstractValidator<Order>
    {
        public OrderValidator()
        {
            RuleFor(x => x.Address).SetValidator(new AddressValidator());
            RuleFor(x => x.Billing).SetValidator(new BillingValidator());
            RuleForEach(x => x.Lines).SetValidator(new AddressValidator());
            RuleForEach(x => x.Tags).NotEmpty().MaximumLength(12);
        }
    }
    public class UnconnectedValidator : AbstractValidator<Order>
    { public UnconnectedValidator() { RuleFor(x => x.Address).NotNull(); } }
    public class IncludingValidator : AbstractValidator<Order>
    { public IncludingValidator() { Include(new IncludedValidator()); RuleFor(x => x.Ignored).NotEmpty(); } }
    public class IncludedValidator : AbstractValidator<Order>
    { public IncludedValidator() { RuleFor(x => x.Tags).NotEmpty(); } }
    public class Conflict { [StringLength(4)] public string Name { get; set; } }
    public class ConflictValidator : AbstractValidator<Conflict>
    { public ConflictValidator() { RuleFor(x => x.Name).MinimumLength(5); } }
    public class Node { public string Name { get; set; } public Node Next { get; set; } }
    public class NodeValidator : AbstractValidator<Node>
    { public NodeValidator() { RuleFor(x => x.Name).NotEmpty(); } }
    public class RecursiveValidator : AbstractValidator<Node>
    { public RecursiveValidator() { RuleFor(x => x.Next).SetValidator(_ => new RecursiveValidator()); } }

    [Fact]
    public async Task Dynamic_child_type_is_skipped_without_invoking_factory_even_with_explicit_mapping()
    {
        var diagnostics = new List<SwaggerValidationDiagnostic>();
        await using var app = await Start(configure: o =>
        {
            o.AddModel<Order, DynamicChildValidator>().AddChild<Order, DynamicChildValidator, Address, AddressValidator>(x => x.Address);
            o.OnDiagnostic = diagnostics.Add;
        }, services: s =>
        {
            s.AddScoped<IValidator<Order>, DynamicChildValidator>();
            s.AddScoped<IValidator<Address>, AddressValidator>();
        }, endpoints: app => app.MapPost("/dynamic-child", (Order order) => order));
        var doc = app.Services.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");
        var body = Resolve(doc.Paths["/dynamic-child"].Operations[OperationType.Post].RequestBody.Content["application/json"].Schema, doc);
        Assert.Null(Resolve(body.Properties["address"], doc).Properties["city"].MinLength);
        Assert.Contains(diagnostics, x => x.Code == "UNSAFE_COMPOSITION" && x.Member == "Address");
    }

    public class DynamicChildValidator : AbstractValidator<Order>
    {
        public DynamicChildValidator() { RuleFor(x => x.Address).SetValidator(GetChild); }
        private static IValidator<Address> GetChild(Order _) => throw new InvalidOperationException("Factory must never run.");
    }
}
