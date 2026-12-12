using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Bing.Swashbuckle.Attributes;
using Bing.Swashbuckle.Internals;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Routing.Template;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Bing.Swashbuckle.Examples;

/// <summary>将注册的请求和响应示例应用到生成的 OpenAPI 文档。</summary>
public sealed class SwaggerExamplesDocumentFilter : IDocumentFilter
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly SwaggerExamplesOptions _options;
    private readonly ILogger<SwaggerExamplesDocumentFilter> _logger;

    /// <summary>创建示例文档过滤器。</summary>
    public SwaggerExamplesDocumentFilter(
        IServiceScopeFactory scopeFactory,
        SwaggerExamplesOptions options,
        ILogger<SwaggerExamplesDocumentFilter> logger)
    {
        _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    public void Apply(OpenApiDocument swaggerDoc, DocumentFilterContext context)
    {
        if (swaggerDoc == null)
            throw new ArgumentNullException(nameof(swaggerDoc));
        if (context == null)
            throw new ArgumentNullException(nameof(context));

        using var scope = _scopeFactory.CreateScope();
        var services = scope.ServiceProvider;
        var registry = services.GetService<SwaggerExamplesRegistry>();
        var operations = GetDocumentOperations(swaggerDoc, context).ToArray();
        var hasAttributes = operations.Any(item =>
            GetAttributeRegistrations<SwaggerRequestExampleAttribute>(item.ApiDescription).Count > 0 ||
            GetAttributeRegistrations<SwaggerResponseExampleAttribute>(item.ApiDescription).Count > 0);

        if (registry == null)
        {
            if (hasAttributes)
                throw new InvalidOperationException("Swagger example attributes require AddSwaggerExamples registration.");
            return;
        }

        var resolver = services.GetRequiredService<ISerializerDataContractResolver>();
        var providerCache = new Dictionary<(Type Provider, Type Model), IReadOnlyList<ISwaggerExample>>();
        foreach (var item in operations)
        {
            ApplyRequestExamples(item, registry, services, resolver, providerCache);
            ApplyResponseExamples(item, registry, services, resolver, providerCache);
        }
    }

    private void ApplyRequestExamples(
        DocumentOperation item,
        SwaggerExamplesRegistry registry,
        IServiceProvider services,
        ISerializerDataContractResolver resolver,
        IDictionary<(Type Provider, Type Model), IReadOnlyList<ISwaggerExample>> providerCache)
    {
        var requestBody = item.Operation.RequestBody;
        var attributes = GetAttributeRegistrations<SwaggerRequestExampleAttribute>(item.ApiDescription);
        if (requestBody?.Content == null || requestBody.Content.Count == 0)
        {
            if (attributes.Count > 0)
                throw new InvalidOperationException($"Swagger request examples were declared for '{item.DisplayPath}', but the operation has no request body content.");
            return;
        }

        var requestParameters = GetRequestParameters(item.ApiDescription)
            .Where(parameter => parameter.Type != null)
            .GroupBy(parameter => (parameter.Name, parameter.Type))
            .Select(group => group.First())
            .ToArray();
        foreach (var priorityGroup in attributes.GroupBy(registration => registration.Priority).OrderBy(group => group.Key))
        {
            var currentRegistrations = new List<(SwaggerRequestExampleAttribute Attribute, Type ModelType)>();
            var targets = new Dictionary<(string Parameter, string MediaType), (Type Provider, Type Model)>();
            var requestTarget = $"request '{item.DisplayPath}'";
            foreach (var registration in priorityGroup)
            {
                var attribute = registration.Attribute;
                // 显式参数先提供模型上下文，允许同一 Provider 为多个模型供给示例。
                var namedParameter = string.IsNullOrWhiteSpace(attribute.ParameterName) ? null
                    : requestParameters.SingleOrDefault(candidate => string.Equals(candidate.Name, attribute.ParameterName, StringComparison.Ordinal));
                if (!string.IsNullOrWhiteSpace(attribute.ParameterName) && namedParameter == null)
                    throw new InvalidOperationException($"Swagger request example parameter '{attribute.ParameterName}' was not found on '{item.DisplayPath}'.");
                var providerModelType = registry.GetProviderModelType(attribute.ProviderType, namedParameter?.Type, requestTarget);
                var matchingParameters = requestParameters.Where(parameter =>
                    string.IsNullOrWhiteSpace(attribute.ParameterName)
                        ? (Nullable.GetUnderlyingType(parameter.Type) ?? parameter.Type) == providerModelType
                        : string.Equals(parameter.Name, attribute.ParameterName, StringComparison.Ordinal));
                var parameter = matchingParameters.FirstOrDefault();
                if (!string.IsNullOrWhiteSpace(attribute.ParameterName) && parameter == null)
                    throw new InvalidOperationException($"Swagger request example parameter '{attribute.ParameterName}' was not found on '{item.DisplayPath}'.");
                if (parameter != null)
                    registry.GetProviderModelType(attribute.ProviderType, parameter.Type, requestTarget);
                else if (requestParameters.Length > 0)
                    throw new InvalidOperationException($"Swagger request example provider '{attribute.ProviderType.FullName}' does not match a request parameter on '{item.DisplayPath}'.");

                var modelType = parameter?.Type ?? providerModelType;
                var parameterKey = parameter == null ? modelType.FullName : $"{parameter.Name}:{parameter.Type.FullName}";
                foreach (var mediaType in SelectMediaTypes(requestBody.Content, attribute.ContentType, $"request '{item.DisplayPath}'"))
                {
                    var key = (parameterKey, mediaType);
                    if (targets.TryGetValue(key, out var previous))
                        throw new InvalidOperationException($"Swagger request example providers '{previous.Provider.FullName}' and '{attribute.ProviderType.FullName}' for model '{modelType.FullName}' both target parameter '{parameterKey}' and media type '{mediaType}' on '{item.DisplayPath}'.");
                    targets.Add(key, (attribute.ProviderType, modelType));
                }

                currentRegistrations.Add((attribute, modelType));
            }

            foreach (var registration in currentRegistrations)
            {
                ApplyProviderToContent(
                    requestBody.Content,
                    registration.Attribute.ContentType,
                    registration.Attribute.ProviderType,
                    registration.ModelType,
                    registry,
                    services,
                    resolver,
                    providerCache,
                    $"request '{item.DisplayPath}'", isRequest: true);
            }
        }

        foreach (var parameter in requestParameters)
        {
            if (!registry.TryGetDefaultProvider(parameter.Type, out var providerType))
                continue;

            var modelType = registry.GetProviderModelType(providerType, parameter.Type, $"request '{item.DisplayPath}'");
            ApplyProviderToContent(
                requestBody.Content,
                null,
                providerType,
                modelType,
                registry,
                services,
                resolver,
                providerCache,
                $"request '{item.DisplayPath}'", isRequest: true);
        }
    }

    private void ApplyResponseExamples(
        DocumentOperation item,
        SwaggerExamplesRegistry registry,
        IServiceProvider services,
        ISerializerDataContractResolver resolver,
        IDictionary<(Type Provider, Type Model), IReadOnlyList<ISwaggerExample>> providerCache)
    {
        var attributes = GetAttributeRegistrations<SwaggerResponseExampleAttribute>(item.ApiDescription);
        var responseTypes = item.ApiDescription.SupportedResponseTypes ?? new List<ApiResponseType>();

        foreach (var priorityGroup in attributes.GroupBy(registration => registration.Priority).OrderBy(group => group.Key))
        {
            var currentRegistrations = new List<(SwaggerResponseExampleAttribute Attribute, Type ModelType, OpenApiResponse Response)>();
            var targets = new Dictionary<(int StatusCode, string MediaType), (Type Provider, Type Model)>();
            foreach (var registration in priorityGroup)
            {
                var attribute = registration.Attribute;
                var statusCode = attribute.StatusCode.ToString(System.Globalization.CultureInfo.InvariantCulture);
                var responseTarget = $"response {statusCode} on '{item.DisplayPath}'";
                if (item.Operation.Responses == null || !item.Operation.Responses.TryGetValue(statusCode, out var response) || response?.Content == null || response.Content.Count == 0)
                    throw new InvalidOperationException($"Swagger response example for status {statusCode} was declared on '{item.DisplayPath}', but that response has no content.");

                var responseType = responseTypes.FirstOrDefault(candidate => candidate.StatusCode == attribute.StatusCode);
                var modelType = GetResponseModelType(responseType);
                if (modelType == null)
                    modelType = registry.GetProviderModelType(attribute.ProviderType, target: responseTarget);
                else
                    modelType = registry.GetProviderModelType(attribute.ProviderType, modelType, responseTarget);

                foreach (var mediaType in SelectMediaTypes(response.Content, attribute.ContentType, $"response {statusCode} on '{item.DisplayPath}'"))
                {
                    var key = (attribute.StatusCode, mediaType);
                    if (targets.TryGetValue(key, out var previous))
                        throw new InvalidOperationException($"Swagger response example providers '{previous.Provider.FullName}' and '{attribute.ProviderType.FullName}' for model '{modelType.FullName}' both target status {statusCode} and media type '{mediaType}' on '{item.DisplayPath}'.");
                    targets.Add(key, (attribute.ProviderType, modelType));
                }

                currentRegistrations.Add((attribute, modelType, response));
            }

            foreach (var registration in currentRegistrations)
            {
                var statusCode = registration.Attribute.StatusCode.ToString(System.Globalization.CultureInfo.InvariantCulture);
                ApplyProviderToContent(
                    registration.Response.Content,
                    registration.Attribute.ContentType,
                    registration.Attribute.ProviderType,
                    registration.ModelType,
                    registry,
                    services,
                    resolver,
                    providerCache,
                    $"response {statusCode} on '{item.DisplayPath}'");
            }
        }

        foreach (var responseType in responseTypes)
        {
            var modelType = GetResponseModelType(responseType);
            if (modelType == null ||
                !registry.TryGetDefaultProvider(modelType, out var providerType))
                continue;

            var statusCode = responseType.StatusCode.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (item.Operation.Responses == null || !item.Operation.Responses.TryGetValue(statusCode, out var response) || response?.Content == null)
                continue;

            ApplyProviderToContent(
                response.Content,
                null,
                providerType,
                registry.GetProviderModelType(providerType, modelType, $"response {statusCode} on '{item.DisplayPath}'"),
                registry,
                services,
                resolver,
                providerCache,
                $"response {statusCode} on '{item.DisplayPath}'");
        }
    }

    private void ApplyProviderToContent(
        IDictionary<string, OpenApiMediaType> content,
        string requestedContentType,
        Type providerType,
        Type modelType,
        SwaggerExamplesRegistry registry,
        IServiceProvider services,
        ISerializerDataContractResolver resolver,
        IDictionary<(Type Provider, Type Model), IReadOnlyList<ISwaggerExample>> providerCache,
        string target,
        bool isRequest = false)
    {
        var hasExplicitContentType = !string.IsNullOrWhiteSpace(requestedContentType);
        var mediaTypes = SelectMediaTypes(content, requestedContentType, target);

        mediaTypes = mediaTypes.Where(key =>
        {
            var media = content[key];
            return media.Example == null && (media.Examples == null || media.Examples.Count == 0);
        }).ToArray();
        if (mediaTypes.Length == 0)
            return;

        var examples = GetExamples(providerType, modelType, registry, services, resolver, providerCache, target);
        foreach (var mediaTypeName in mediaTypes)
        {
            var mediaType = content[mediaTypeName];
            var isJson = IsJsonMediaType(mediaTypeName);
            var generated = new Dictionary<string, OpenApiExample>(StringComparer.Ordinal);
            var compatibleExamples = examples.Where(example => isJson != example.HasContent).ToArray();
            if (compatibleExamples.Length == 0)
            {
                if (!hasExplicitContentType)
                    continue;

                var expected = isJson ? "JSON" : "non-JSON SwaggerExample<T>.Content";
                throw new InvalidOperationException($"Swagger examples provider '{providerType.FullName}' for model '{modelType.FullName}' must return {expected} data for media type '{mediaTypeName}' on {target}.");
            }

            foreach (var example in compatibleExamples)
            {
                if (generated.ContainsKey(example.Name))
                    throw new InvalidOperationException($"Swagger examples provider '{providerType.FullName}' for model '{modelType.FullName}' returned duplicate name '{example.Name}' on {target}.");

                try
                {
                    generated.Add(example.Name, example.ToOpenApiExample(resolver));
                }
                catch (Exception exception)
                {
                    throw new InvalidOperationException($"Could not serialize Swagger example '{example.Name}' from provider '{providerType.FullName}' for model '{modelType.FullName}' on {target}.", exception);
                }
            }

            if (generated.Count == 0)
                continue;

            if (_options.Mode == SwaggerExamplesMode.Multiple)
            {
                mediaType.Example = null;
                mediaType.Examples = generated;
                continue;
            }

            var selected = generated.FirstOrDefault(pair => string.Equals(pair.Key, "default", StringComparison.Ordinal));
            if (selected.Key == null)
                selected = generated.OrderBy(pair => pair.Key, StringComparer.Ordinal).First();
            mediaType.Example = selected.Value.Value;
            mediaType.Examples = null;
            if (isRequest) SwaggerSingleExamples.ApplyRequest(mediaType);
            if (generated.Count > 1)
                _logger.LogWarning(
                    "Swagger Single example mode selected '{SelectedName}' and omitted {OmittedCount} examples for {Target} ({MediaType}).",
                    selected.Key,
                    generated.Count - 1,
                    target,
                    mediaTypeName);
        }
    }

    private static string[] SelectMediaTypes(IDictionary<string, OpenApiMediaType> content, string requestedContentType, string target)
    {
        var mediaTypes = string.IsNullOrWhiteSpace(requestedContentType)
            ? content.Keys.ToArray()
            : content.Keys.Where(key => string.Equals(key, requestedContentType, StringComparison.OrdinalIgnoreCase)).ToArray();

        if (mediaTypes.Length == 0)
            throw new InvalidOperationException($"Swagger example content type '{requestedContentType}' does not exist on {target}.");

        return mediaTypes;
    }

    private static IReadOnlyList<ISwaggerExample> GetExamples(
        Type providerType,
        Type modelType,
        SwaggerExamplesRegistry registry,
        IServiceProvider services,
        ISerializerDataContractResolver resolver,
        IDictionary<(Type Provider, Type Model), IReadOnlyList<ISwaggerExample>> providerCache,
        string target)
    {
        modelType = registry.GetProviderModelType(providerType, modelType, target);
        var key = (providerType, modelType);
        if (providerCache.TryGetValue(key, out var cached))
            return cached;

        object provider;
        try
        {
            provider = services.GetRequiredService(providerType);
        }
        catch (Exception exception)
        {
            throw new InvalidOperationException(
                $"Could not create Swagger examples provider '{providerType.FullName}' for model '{modelType.FullName}' on {target}.",
                exception);
        }
        var contract = typeof(ISwaggerExamplesProvider<>).MakeGenericType(modelType);
        if (!contract.IsInstanceOfType(provider))
            throw new InvalidOperationException($"Swagger examples provider '{providerType.FullName}' for model '{modelType.FullName}' does not implement '{contract.FullName}' on {target}.");

        var method = contract.GetMethod(nameof(ISwaggerExamplesProvider<object>.GetExamples));
        IEnumerable value;
        try
        {
            value = method.Invoke(provider, null) as IEnumerable;
        }
        catch (TargetInvocationException exception)
        {
            throw new InvalidOperationException(
                $"Swagger examples provider '{providerType.FullName}' for model '{modelType.FullName}' failed on {target}.",
                exception.InnerException ?? exception);
        }
        if (value == null)
            throw new InvalidOperationException($"Swagger examples provider '{providerType.FullName}' for model '{modelType.FullName}' returned null on {target}.");

        var examples = new List<ISwaggerExample>();
        foreach (var item in value)
        {
            if (item is not ISwaggerExample example)
                throw new InvalidOperationException($"Swagger examples provider '{providerType.FullName}' for model '{modelType.FullName}' returned a null or unsupported example on {target}.");
            examples.Add(example);
        }

        if (examples.Count == 0)
            throw new InvalidOperationException($"Swagger examples provider '{providerType.FullName}' for model '{modelType.FullName}' returned no examples on {target}.");

        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var example in examples)
        {
            if (!names.Add(example.Name))
                throw new InvalidOperationException($"Swagger examples provider '{providerType.FullName}' for model '{modelType.FullName}' returned duplicate name '{example.Name}' on {target}.");
        }

        var result = examples.AsReadOnly();
        providerCache.Add(key, result);
        return result;
    }

    private static IEnumerable<RequestParameter> GetRequestParameters(ApiDescription description)
    {
        foreach (var parameter in description.ParameterDescriptions)
        {
            var sourceId = parameter.Source?.Id;
            if (sourceId == BindingSource.Body.Id || sourceId == BindingSource.Form.Id || sourceId == "FormFile")
            {
                yield return new RequestParameter(parameter.Name, parameter.Type ?? parameter.ModelMetadata?.ModelType);
#if NETCOREAPP3_1_OR_GREATER
                // .NET 6 Minimal ApiExplorer 使用类型名表示 body；仅在处理器参数唯一时补回真实参数名。
                if (sourceId == BindingSource.Body.Id && description.ActionDescriptor is not ControllerActionDescriptor)
                {
                    var bodyType = parameter.Type ?? parameter.ModelMetadata?.ModelType;
                    var method = description.ActionDescriptor?.EndpointMetadata?.OfType<MethodInfo>().LastOrDefault();
                    var candidates = method?.GetParameters().Where(candidate => candidate.ParameterType == bodyType
                        && candidate.GetCustomAttribute<FromServicesAttribute>() == null).ToArray();
                    if (candidates?.Length == 1 && candidates[0].Name != parameter.Name)
                        yield return new RequestParameter(candidates[0].Name, bodyType);
                }
#endif
            }
        }

        if (description.ActionDescriptor is ControllerActionDescriptor controller)
        {
            foreach (var parameter in controller.Parameters)
            {
                var sourceId = parameter.BindingInfo?.BindingSource?.Id;
                if (sourceId == BindingSource.Body.Id || sourceId == BindingSource.Form.Id || sourceId == "FormFile")
                    yield return new RequestParameter(parameter.Name, parameter.ParameterType);
            }
        }

#if NETCOREAPP3_1_OR_GREATER
        if (description.ActionDescriptor?.EndpointMetadata != null)
        {
            foreach (var metadata in description.ActionDescriptor.EndpointMetadata)
            {
                var requestType = metadata?.GetType().GetProperty("RequestType", BindingFlags.Instance | BindingFlags.Public)?.GetValue(metadata) as Type;
                if (requestType != null)
                    yield return new RequestParameter(null, requestType);
            }
        }
#endif
    }

    private static IReadOnlyList<AttributeRegistration<TAttribute>> GetAttributeRegistrations<TAttribute>(ApiDescription description)
        where TAttribute : Attribute
    {
        var attributes = new List<AttributeRegistration<TAttribute>>();
        if (description.ActionDescriptor is ControllerActionDescriptor controller)
        {
            if (controller.MethodInfo != null)
            {
                attributes.AddRange(controller.MethodInfo.GetCustomAttributes<TAttribute>(inherit: true)
                    .Select(attribute => new AttributeRegistration<TAttribute>(attribute, 0)));
            }
            if (controller.ControllerTypeInfo != null)
            {
                attributes.AddRange(controller.ControllerTypeInfo.GetCustomAttributes<TAttribute>(inherit: true)
                    .Select(attribute => new AttributeRegistration<TAttribute>(attribute, 1)));
            }
        }
#if NETCOREAPP3_1_OR_GREATER
        else if (description.ActionDescriptor?.EndpointMetadata != null)
        {
            attributes.AddRange(description.ActionDescriptor.EndpointMetadata.OfType<TAttribute>()
                .Select(attribute => new AttributeRegistration<TAttribute>(attribute, 0)));
        }
#endif
        return attributes;
    }

    private static IEnumerable<DocumentOperation> GetDocumentOperations(OpenApiDocument document, DocumentFilterContext context)
    {
        foreach (var description in context.ApiDescriptions)
        {
            if (string.IsNullOrWhiteSpace(description.HttpMethod) ||
                !System.Enum.TryParse(description.HttpMethod, true, out OperationType operationType))
                continue;

            if (description.RelativePath == null || (description.RelativePath.Length > 0 && string.IsNullOrWhiteSpace(description.RelativePath)))
                continue;
            var routeTemplate = TemplateParser.Parse(description.RelativePath);
            var rawPath = string.Join("/", routeTemplate.Segments.Select(segment =>
                string.Concat(segment.Parts.Select(part => part.Name != null ? $"{{{part.Name}}}" : part.Text))));
            if (!rawPath.StartsWith("/", StringComparison.Ordinal))
                rawPath = "/" + rawPath;

            var candidates = new[]
            {
                rawPath,
                UrlConvert.Lower(rawPath),
                UrlConvert.FirstLower(rawPath),
                UrlConvert.Upper(rawPath),
                UrlConvert.FirstUpper(rawPath)
            }.Distinct(StringComparer.Ordinal);

            foreach (var path in candidates)
            {
                if (document.Paths.TryGetValue(path, out var pathItem) &&
                    pathItem?.Operations != null &&
                    pathItem.Operations.TryGetValue(operationType, out var operation))
                {
                    yield return new DocumentOperation(description, path, operation);
                    break;
                }
            }
        }
    }

    private static Type GetResponseModelType(ApiResponseType responseType)
    {
        if (responseType == null)
            return null;

        var type = responseType.Type ?? responseType.ModelMetadata?.ModelType;
        if (type == null || type == typeof(void) || type == typeof(Task) || type == typeof(ValueTask) ||
            type == typeof(ActionResult) || type == typeof(IActionResult))
            return null;

        while (type.IsGenericType)
        {
            var definition = type.GetGenericTypeDefinition();
            if (definition != typeof(Task<>) && definition != typeof(ValueTask<>) && definition != typeof(ActionResult<>))
                break;
            type = type.GetGenericArguments()[0];
        }

        return type == typeof(ActionResult) || type == typeof(IActionResult) || type == typeof(void)
            ? null
            : type;
    }

    private static bool IsJsonMediaType(string mediaType)
    {
        var separator = mediaType.IndexOf(';');
        var baseMediaType = (separator < 0 ? mediaType : mediaType.Substring(0, separator)).Trim();
        return baseMediaType.Equals("application/json", StringComparison.OrdinalIgnoreCase) ||
               baseMediaType.Equals("text/json", StringComparison.OrdinalIgnoreCase) ||
               baseMediaType.EndsWith("+json", StringComparison.OrdinalIgnoreCase);
    }

    private sealed class RequestParameter
    {
        public RequestParameter(string name, Type type)
        {
            Name = name;
            Type = type;
        }

        public string Name { get; }
        public Type Type { get; }
    }

    private sealed class DocumentOperation
    {
        public DocumentOperation(ApiDescription apiDescription, string displayPath, OpenApiOperation operation)
        {
            ApiDescription = apiDescription;
            DisplayPath = displayPath;
            Operation = operation;
        }

        public ApiDescription ApiDescription { get; }
        public string DisplayPath { get; }
        public OpenApiOperation Operation { get; }
    }

    private sealed class AttributeRegistration<TAttribute>
        where TAttribute : Attribute
    {
        public AttributeRegistration(TAttribute attribute, int priority)
        {
            Attribute = attribute;
            Priority = priority;
        }

        public TAttribute Attribute { get; }
        public int Priority { get; }
    }
}
