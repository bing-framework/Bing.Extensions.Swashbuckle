using Bing.Swashbuckle;
using Bing.Swashbuckle.Filters.Operations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;
using Xunit;

namespace Bing.Extensions.Swashbuckle.Tests;

public class SecurityMetadataTests
{
    [Fact]
    public void Oidc_merges_only_mapped_scopes_and_preserves_manual_alternatives()
    {
        var options = new SwaggerSecurityOptions();
        options.MapPolicyScopes("Read", "auth", "read");
        options.MapPolicyScopes("Edit", "auth", "read", "write");
        var definitions = Definitions(SecuritySchemeType.OpenIdConnect);
        definitions.SecuritySchemes["key"] = new OpenApiSecurityScheme { Type = SecuritySchemeType.ApiKey };
        options.DefaultSecurityScheme = "auth";
        var filter = new ConfiguredSecurityRequirementsOperationFilter(options, definitions);
        var context = Context(new AuthorizeAttribute("Read"), new AuthorizeAttribute("Edit"), new AuthorizeAttribute("Unmapped"));
        var operation = new OpenApiOperation();
        filter.Apply(operation, context);
        Assert.Equal(new[] { "read", "write" }, Assert.Single(operation.Security).Values.Single());

        var both = Requirement("auth", "manual");
        both.Add(Requirement("key").Keys.Single(), Array.Empty<string>());
        var alternative = Requirement("auth", "other");
        operation.Security = new List<OpenApiSecurityRequirement> { both, alternative };
        foreach (var code in new[] { "401", "403" })
            operation.Responses[code] = new OpenApiResponse { Description = "custom " + code };
        filter.Apply(operation, context);
        Assert.Collection(operation.Security, x => Assert.Same(both, x), x => Assert.Same(alternative, x));
        Assert.Equal(2, both.Count);
        Assert.Equal("custom 401", operation.Responses["401"].Description);
        Assert.Equal("custom 403", operation.Responses["403"].Description);
    }

    [Theory]
    [InlineData(SecuritySchemeType.Http)]
    [InlineData(SecuritySchemeType.ApiKey)]
    public void Unique_scheme_does_not_treat_policy_as_scopes(SecuritySchemeType type)
    {
        var operation = new OpenApiOperation();
        Filter(type).Apply(operation, Context(new AuthorizeAttribute("CanRead")));
        var requirement = Assert.Single(operation.Security);
        Assert.Equal("auth", Assert.Single(requirement).Key.Reference.Id);
        Assert.Empty(requirement.Values.Single());
        Assert.Contains("401", operation.Responses.Keys);
    }
    [Fact]
    public void OAuth_scopes_are_explicit_and_responses_are_preserved()
    {
        var options = new SwaggerSecurityOptions();
        options.MapPolicyScopes("CanRead", "auth", "read", "read");
        var operation = new OpenApiOperation();
        operation.Responses["403"] = new OpenApiResponse { Description = "custom" };
        Filter(SecuritySchemeType.OAuth2, options).Apply(operation, Context(new AuthorizeAttribute("CanRead")));
        Assert.Equal(new[] { "read" }, operation.Security.Single().Values.Single());
        Assert.Equal("custom", operation.Responses["403"].Description);
    }
    [Fact]
    public void Anonymous_overrides_security()
    {
        var operation = new OpenApiOperation { Security = new List<OpenApiSecurityRequirement> { Requirement("old") } };
        Filter(SecuritySchemeType.Http).Apply(operation, Context(new AuthorizeAttribute(), new AnonymousMetadata()));
        Assert.Empty(Assert.Single(operation.Security));
        Assert.Empty(operation.Responses);
    }
    [Fact]
    public void Valid_manual_requirement_wins()
    {
        var requirement = Requirement("auth");
        var operation = new OpenApiOperation { Security = new List<OpenApiSecurityRequirement> { requirement } };
        Filter(SecuritySchemeType.Http).Apply(operation, Context(new AuthorizeAttribute()));
        Assert.Same(requirement, Assert.Single(operation.Security));
    }
    [Fact]
    public void Ambiguous_missing_and_invalid_manual_schemes_have_action_diagnostics()
    {
        var generator = Definitions();
        generator.SecuritySchemes["second"] = new OpenApiSecurityScheme { Type = SecuritySchemeType.ApiKey };
        var filter = new ConfiguredSecurityRequirementsOperationFilter(new SwaggerSecurityOptions(), generator);
        Assert.Contains("GET security-test", Assert.Throws<InvalidOperationException>(() => filter.Apply(new OpenApiOperation(), Context(new AuthorizeAttribute()))).Message);
        var selected = new ConfiguredSecurityRequirementsOperationFilter(new SwaggerSecurityOptions { DefaultSecurityScheme = "missing" }, generator);
        Assert.Contains("missing", Assert.Throws<InvalidOperationException>(() => selected.Apply(new OpenApiOperation(), Context(new AuthorizeAttribute()))).Message);
        var invalid = new OpenApiOperation { Security = new List<OpenApiSecurityRequirement> { Requirement("auth", "NotAScope") } };
        Assert.Contains("empty scopes", Assert.Throws<InvalidOperationException>(() => filter.Apply(invalid, Context())).Message);
    }
    [Fact]
    public void Host_schemes_map_to_OR_and_selector_can_express_AND()
    {
        var generator = Definitions();
        generator.SecuritySchemes["key"] = new OpenApiSecurityScheme { Type = SecuritySchemeType.ApiKey };
        var options = new SwaggerSecurityOptions();
        options.AuthenticationSchemeMappings["HostBearer"] = "auth";
        options.AuthenticationSchemeMappings["HostKey"] = "key";
        var operation = new OpenApiOperation();
        var context = Context(new EndpointAuthorization { AuthenticationSchemes = "HostBearer, HostKey" });
        new ConfiguredSecurityRequirementsOperationFilter(options, generator).Apply(operation, context);
        Assert.Equal(2, operation.Security.Count);
        var both = Requirement("auth");
        var key = Requirement("key").Single();
        both.Add(key.Key, key.Value);
        options.RequirementsSelector = (_, _) => new[] { both };
        operation = new OpenApiOperation();
        new ConfiguredSecurityRequirementsOperationFilter(options, generator).Apply(operation, context);
        Assert.Equal(2, Assert.Single(operation.Security).Count);
    }
    [Fact]
    public void Legacy_constructor_no_longer_turns_policies_into_scopes()
    {
        var operation = new OpenApiOperation();
        new SecurityRequirementsOperationFilter(true, "Bearer").Apply(operation, Context(new AuthorizeAttribute("CanRead")));
        Assert.Empty(operation.Security.Single().Values.Single());
    }
    private static ConfiguredSecurityRequirementsOperationFilter Filter(SecuritySchemeType type, SwaggerSecurityOptions options = null) => new(options ?? new(), Definitions(type));
    private static SwaggerGeneratorOptions Definitions(SecuritySchemeType type = SecuritySchemeType.Http)
    {
        var options = new SwaggerGeneratorOptions();
        options.SecuritySchemes.Add("auth", new OpenApiSecurityScheme { Type = type });
        return options;
    }
    private static OpenApiSecurityRequirement Requirement(string name, params string[] scopes) => new()
    { [new OpenApiSecurityScheme { Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = name } }] = scopes };
    private static OperationFilterContext Context(params object[] metadata) => new(new ApiDescription
    { HttpMethod = "GET", RelativePath = "security-test", ActionDescriptor = new ActionDescriptor { EndpointMetadata = metadata.ToList() } }, null, new SchemaRepository(), null);
    private sealed class AnonymousMetadata : IAllowAnonymous { }
    private sealed class EndpointAuthorization : IAuthorizeData
    {
        public string Policy { get; set; }
        public string Roles { get; set; }
        public string AuthenticationSchemes { get; set; }
    }
}
