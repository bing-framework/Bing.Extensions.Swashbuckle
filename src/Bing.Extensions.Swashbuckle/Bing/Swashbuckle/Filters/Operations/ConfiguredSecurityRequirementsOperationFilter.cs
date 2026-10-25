using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Authorization;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Bing.Swashbuckle.Filters.Operations;

/// <summary>生成安全声明，区分宿主方案、文档方案与 OAuth scopes。</summary>
internal sealed class ConfiguredSecurityRequirementsOperationFilter : IOperationFilter
{
    private readonly SwaggerSecurityOptions _options;
    private readonly SwaggerGeneratorOptions _generator;
    public ConfiguredSecurityRequirementsOperationFilter(SwaggerSecurityOptions options, SwaggerGeneratorOptions generator)
    { _options = options; _generator = generator; }
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        var metadata = GetMetadata(context).ToList();
        if (metadata.OfType<IAllowAnonymous>().Any())
        {
            operation.Security = new List<OpenApiSecurityRequirement> { new OpenApiSecurityRequirement() };
            return;
        }
        var authorize = metadata.OfType<IAuthorizeData>().Distinct().ToList();
        if (operation.Security?.Count > 0)
        {
            Validate(operation.Security, context);
            if (authorize.Count > 0) AddResponses(operation);
            return;
        }
        var selected = _options.RequirementsSelector?.Invoke(context, authorize);
        if (selected == null && authorize.Count == 0) return;
        var requirements = selected?.ToList() ?? Map(authorize, context);
        Validate(requirements, context);
        operation.Security = requirements;
        if (requirements.Any(x => x.Count > 0)) AddResponses(operation);
    }
    private List<OpenApiSecurityRequirement> Map(IReadOnlyList<IAuthorizeData> authorize, OperationFilterContext context)
    {
        var schemes = new List<string>();
        foreach (var hostScheme in authorize.SelectMany(x => (x.AuthenticationSchemes ?? "").Split(',')).Select(x => x.Trim()).Where(x => x.Length > 0).Distinct())
        {
            if (!_options.AuthenticationSchemeMappings.TryGetValue(hostScheme, out var documentScheme))
                throw Error(context, "No OpenAPI mapping for authentication scheme '" + hostScheme + "'. Configure AuthenticationSchemeMappings or RequirementsSelector.");
            schemes.Add(documentScheme);
        }
        if (schemes.Count == 0 && !string.IsNullOrWhiteSpace(_options.DefaultSecurityScheme)) schemes.Add(_options.DefaultSecurityScheme);
        if (schemes.Count == 0)
        {
            if (_generator.SecuritySchemes.Count != 1) throw Error(context, "Cannot infer a unique OpenAPI security scheme from [" + string.Join(", ", _generator.SecuritySchemes.Keys) + "]. Configure DefaultSecurityScheme or RequirementsSelector.");
            schemes.Add(_generator.SecuritySchemes.Keys.Single());
        }
        var result = new List<OpenApiSecurityRequirement>();
        foreach (var name in schemes.Distinct(StringComparer.Ordinal))
        {
            var definition = GetDefinition(name, context);
            var scopes = new List<string>();
            if (definition.Type == SecuritySchemeType.OAuth2 || definition.Type == SecuritySchemeType.OpenIdConnect)
                foreach (var policy in authorize.Select(x => x.Policy).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct())
                    if (_options.PolicyScopes.TryGetValue(policy, out var mappings) && mappings.TryGetValue(name, out var values)) scopes.AddRange(values ?? Array.Empty<string>());
            result.Add(new OpenApiSecurityRequirement
            {
                [new OpenApiSecurityScheme { Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = name } }] = scopes.Distinct(StringComparer.Ordinal).ToList()
            });
        }
        return result;
    }
    private void Validate(IEnumerable<OpenApiSecurityRequirement> requirements, OperationFilterContext context)
    {
        foreach (var requirement in requirements)
        {
            if (requirement == null) throw Error(context, "Security requirement cannot be null.");
            foreach (var pair in requirement)
            {
                var name = pair.Key.Reference?.Id;
                var definition = GetDefinition(name, context);
                if (pair.Value == null) throw Error(context, "Scopes cannot be null for '" + name + "'.");
                if (definition.Type != SecuritySchemeType.OAuth2 && definition.Type != SecuritySchemeType.OpenIdConnect && pair.Value.Count != 0)
                    throw Error(context, "Non OAuth/OIDC scheme '" + name + "' requires an empty scopes list.");
            }
        }
    }
    private OpenApiSecurityScheme GetDefinition(string name, OperationFilterContext context)
    {
        if (string.IsNullOrWhiteSpace(name) || !_generator.SecuritySchemes.TryGetValue(name, out var definition)) throw Error(context, "Undefined OpenAPI security scheme '" + name + "'.");
        return definition;
    }
    private void AddResponses(OpenApiOperation operation)
    {
        if (!_options.IncludeUnauthorizedAndForbiddenResponses) return;
        if (!operation.Responses.ContainsKey("401")) operation.Responses.Add("401", new OpenApiResponse { Description = "Unauthorized" });
        if (!operation.Responses.ContainsKey("403")) operation.Responses.Add("403", new OpenApiResponse { Description = "Forbidden" });
    }
    private static IEnumerable<object> GetMetadata(OperationFilterContext context)
    {
        if (context.MethodInfo?.DeclaringType != null)
            foreach (var item in context.MethodInfo.DeclaringType.GetCustomAttributes(true)) yield return item;
        if (context.MethodInfo != null)
            foreach (var item in context.MethodInfo.GetCustomAttributes(true)) yield return item;
#if NETCOREAPP3_1_OR_GREATER
        if (context.ApiDescription.ActionDescriptor?.EndpointMetadata != null)
            foreach (var item in context.ApiDescription.ActionDescriptor.EndpointMetadata) yield return item;
#endif
    }
    private static InvalidOperationException Error(OperationFilterContext context, string message) => new InvalidOperationException(
        "Swagger security for " + context.ApiDescription.HttpMethod + " " + (context.ApiDescription.RelativePath ?? context.MethodInfo?.Name ?? "<unknown>") + ": " + message);
}
