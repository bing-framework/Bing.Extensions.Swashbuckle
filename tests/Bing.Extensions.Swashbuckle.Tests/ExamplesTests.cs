using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Bing.Swashbuckle.Attributes;
using Bing.Swashbuckle.Examples;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;
using Xunit;

namespace Bing.Extensions.Swashbuckle.Tests;

public sealed class ExamplesTests
{
    [Theory]
    [InlineData("")]
    [InlineData("/")]
    public void Root_operation_receives_default_request_and_response_examples(string relativePath)
    {
        using var services = CreateServices(options => options.AddDefaultProvider<OrderDto, DefaultOrderExamples>());
        var document = new OpenApiDocument { Paths = new OpenApiPaths { ["/"] = CreatePathItem() } };
        Apply(CreateFilter(services), document, CreateApiDescription(relativePath, "POST", typeof(OrderDto), typeof(OrderDto)));
        var operation = document.Paths["/"].Operations[OperationType.Post];
        Assert.Contains("default", operation.RequestBody.Content["application/json"].Examples.Keys);
        Assert.Contains("default", operation.Responses["200"].Content["text/json; charset=utf-8"].Examples.Keys);
    }

    [Theory]
    [InlineData("order", true)]
    [InlineData(null, false)]
    public void Multi_model_provider_uses_explicit_request_parameter_and_response_type(string parameterName, bool succeeds)
    {
        using var services = CreateServices(options => options
            .AddProvider<OrderDto, MultiModelExamples>().AddProvider<string, MultiModelExamples>());
        var document = CreateDocument(includeXml: false);
        var description = CreateApiDescription("api/orders", "POST", typeof(OrderDto), typeof(string));
        description.ActionDescriptor.EndpointMetadata = new List<object>
        {
            new SwaggerRequestExampleAttribute(typeof(MultiModelExamples)) { ParameterName = parameterName },
            new SwaggerResponseExampleAttribute(200, typeof(MultiModelExamples))
        };
        if (!succeeds)
        {
            Assert.Contains("multiple model types", Assert.Throws<InvalidOperationException>(() =>
                Apply(CreateFilter(services), document, description)).Message);
            return;
        }
        Apply(CreateFilter(services), document, description);
        var operation = document.Paths["/api/orders"].Operations[OperationType.Post];
        Assert.Contains("order", operation.RequestBody.Content["application/json"].Examples.Keys);
        Assert.Contains("text", operation.Responses["200"].Content["text/json; charset=utf-8"].Examples.Keys);
    }

    public sealed class MultiModelExamples : ISwaggerExamplesProvider<OrderDto>, ISwaggerExamplesProvider<string>
    {
        IEnumerable<SwaggerExample<OrderDto>> ISwaggerExamplesProvider<OrderDto>.GetExamples()
            => new[] { new SwaggerExample<OrderDto>("order", new OrderDto { Value = "selected" }) };
        IEnumerable<SwaggerExample<string>> ISwaggerExamplesProvider<string>.GetExamples()
            => new[] { new SwaggerExample<string>("text", "selected") };
    }

    [Theory]
    [InlineData("api/orders/{id:int}", "/api/orders/{id}")]
    [InlineData("api/orders/{id?}", "/api/orders/{id}")]
    [InlineData("api/orders/{id:min(1):max(99)}", "/api/orders/{id}")]
    [InlineData("api/orders/{id:regex(^[a-z]+$)}", "/api/orders/{id}")]
    [InlineData("api/files/{name}.{extension:regex(^[a-z]+$)}", "/api/files/{name}.{extension}")]
    public void Request_examples_match_swashbuckle_paths_after_route_constraints_are_removed(string relativePath, string openApiPath)
    {
        using var services = CreateServices(options => options.AddProvider<OrderDto, OperationOrderExamples>());
        var document = CreateDocument(includeXml: false);
        var pathItem = document.Paths["/api/orders"];
        document.Paths.Clear();
        document.Paths.Add(openApiPath, pathItem);

        var description = CreateApiDescription(relativePath, "POST", typeof(OrderDto), null);
        description.ActionDescriptor.EndpointMetadata = new List<object>
        {
            new SwaggerRequestExampleAttribute(typeof(OperationOrderExamples))
        };

        Apply(CreateFilter(services), document, description);

        Assert.Contains("operation", document.Paths[openApiPath].Operations[OperationType.Post]
            .RequestBody.Content["application/json"].Examples.Keys);
    }

    [Fact]
    public void Null_response_clr_type_preserves_existing_response_without_adding_examples()
    {
        using var services = CreateServices(options => options.AddDefaultProvider<OrderDto, DefaultOrderExamples>());
        var document = CreateDocument(includeXml: false);
        var operation = document.Paths["/api/orders"].Operations[OperationType.Post];
        var noContentResponse = new OpenApiResponse
        {
            Description = "No content",
            Content = new Dictionary<string, OpenApiMediaType> { ["application/json"] = new() }
        };
        operation.Responses["204"] = noContentResponse;
        var description = CreateApiDescription("api/orders", "POST", null, null);
        description.SupportedResponseTypes.Add(new ApiResponseType
        {
            StatusCode = 204,
            Type = null,
            ModelMetadata = null
        });

        Apply(CreateFilter(services), document, description);

        Assert.Same(noContentResponse, operation.Responses["204"]);
        var media = noContentResponse.Content["application/json"];
        Assert.Null(media.Example);
        Assert.True(media.Examples == null || media.Examples.Count == 0);
    }

    [Fact]
    public void Explicit_response_provider_supplies_an_example_when_api_explorer_has_no_clr_type()
    {
        using var services = CreateServices(options => options.AddProvider<OrderDto, DefaultOrderExamples>());
        var document = CreateDocument(includeXml: false);
        var operation = document.Paths["/api/orders"].Operations[OperationType.Post];
        operation.Responses["201"] = new OpenApiResponse
        {
            Description = "Created",
            Content = new Dictionary<string, OpenApiMediaType> { ["application/json"] = new() }
        };
        var description = CreateApiDescription("api/orders", "POST", null, null);
        description.SupportedResponseTypes.Add(new ApiResponseType
        {
            StatusCode = 201,
            Type = null,
            ModelMetadata = null
        });
        description.ActionDescriptor.EndpointMetadata = new List<object>
        {
            new SwaggerResponseExampleAttribute(201, typeof(DefaultOrderExamples))
        };

        Apply(CreateFilter(services), document, description);

        var media = operation.Responses["201"].Content["application/json"];
        Assert.Contains("default", media.Examples.Keys);
        Assert.Equal("default", ReadString(media.Examples["default"].Value, "value"));
    }

    [Fact]
    public void Response_status_and_explicit_media_select_only_the_declared_target()
    {
        using var services = CreateServices(options => options.AddProvider<OrderDto, DefaultOrderExamples>());
        var document = CreateDocument(includeXml: false);
        var operation = document.Paths["/api/orders"].Operations[OperationType.Post];
        operation.Responses["201"] = new OpenApiResponse { Content = new Dictionary<string, OpenApiMediaType>
        { ["application/xml"] = new(), ["application/json"] = new() } };
        var description = CreateApiDescription("api/orders", "POST", null, typeof(OrderDto));
        description.SupportedResponseTypes.Add(new ApiResponseType { StatusCode = 201, Type = typeof(OrderDto) });
        description.ActionDescriptor.EndpointMetadata = new List<object>
        { new SwaggerResponseExampleAttribute(201, typeof(DefaultOrderExamples)) { ContentType = "application/xml" } };
        Apply(CreateFilter(services), document, description);
        Assert.Equal("fallback xml", Assert.IsType<OpenApiString>(operation.Responses["201"].Content["application/xml"].Examples["xml-default"].Value).Value);
        Assert.Empty(operation.Responses["201"].Content["application/json"].Examples);
        Assert.All(operation.Responses["200"].Content.Values, media => Assert.Empty(media.Examples));
    }

    [Fact]
    public void Single_without_default_uses_ordinal_order_and_host_JSON_settings()
    {
        var collection = new ServiceCollection();
        collection.AddLogging();
        collection.AddControllers().AddJsonOptions(options => options.JsonSerializerOptions.PropertyNamingPolicy = null);
        collection.AddSwaggerGen();
        collection.AddSwaggerExamples(options => options.AddDefaultProvider<OrderDto, OrdinalOrderExamples>());
        using var services = collection.BuildServiceProvider();
        var document = CreateDocument(includeXml: false);
        Apply(CreateFilter(services, options => options.Mode = SwaggerExamplesMode.Single), document,
            CreateApiDescription("api/orders", "POST", typeof(OrderDto), null));
        var media = document.Paths["/api/orders"].Operations[OperationType.Post].RequestBody.Content["application/json"];
        Assert.Null(media.Examples);
        Assert.Equal("ordinal-first", ReadString(media.Example, "Value"));
    }

    [Fact]
    public void Mvc_attributes_override_type_defaults_and_default_provider_fills_other_media_types()
    {
        using var services = CreateServices(options => options
            .AddDefaultProvider<OrderDto, DefaultOrderExamples>()
            .AddProvider<OrderDto, OperationOrderExamples>());
        var filter = CreateFilter(services);
        var document = CreateDocument();
        var description = CreateApiDescription("api/Orders", "POST", typeof(OrderDto), typeof(OrderDto));
        description.ActionDescriptor = new ControllerActionDescriptor
        {
            ControllerTypeInfo = typeof(MvcExamplesController).GetTypeInfo(),
            MethodInfo = typeof(MvcExamplesController).GetMethod(nameof(MvcExamplesController.Create))
        };

        Apply(filter, document, description);

        var content = document.Paths["/api/orders"].Operations[OperationType.Post].RequestBody.Content;
        Assert.Equal("operation", ReadString(content["application/json"].Examples["operation"].Value, "value"));
        Assert.Equal("fallback xml", Assert.IsType<OpenApiString>(content["application/xml"].Examples["xml-default"].Value).Value);
        var response = document.Paths["/api/orders"].Operations[OperationType.Post].Responses["200"];
        Assert.Contains("default", response.Content["text/json; charset=utf-8"].Examples.Keys);
    }

    [Fact]
    public void Endpoint_metadata_attributes_apply_to_minimal_api_descriptions()
    {
        using var services = CreateServices(options => options.AddProvider<OrderDto, OperationOrderExamples>());
        var filter = CreateFilter(services);
        var document = CreateDocument(includeXml: false);
        var description = CreateApiDescription("minimal/orders", "POST", typeof(OrderDto), typeof(OrderDto));
        description.ActionDescriptor = new ActionDescriptor
        {
            EndpointMetadata = new List<object>
            {
                new SwaggerRequestExampleAttribute(typeof(OperationOrderExamples)),
                new SwaggerResponseExampleAttribute(typeof(OperationOrderExamples))
            }
        };

        Apply(filter, document, description);

        var operation = document.Paths["/minimal/orders"].Operations[OperationType.Post];
        Assert.Contains("operation", operation.RequestBody.Content["application/json"].Examples.Keys);
        Assert.Contains("operation", operation.Responses["200"].Content["text/json; charset=utf-8"].Examples.Keys);
    }

    [Fact]
    public void Type_default_providers_apply_without_operation_attributes()
    {
        using var services = CreateServices(options => options.AddDefaultProvider<OrderDto, DefaultOrderExamples>());
        var filter = CreateFilter(services);
        var document = CreateDocument(includeXml: false);

        Apply(filter, document, CreateApiDescription("api/orders", "POST", typeof(OrderDto), typeof(OrderDto)));

        var operation = document.Paths["/api/orders"].Operations[OperationType.Post];
        Assert.Contains("default", operation.RequestBody.Content["application/json"].Examples.Keys);
        Assert.Contains("default", operation.Responses["200"].Content["text/json; charset=utf-8"].Examples.Keys);
    }

    [Fact]
    public void Default_provider_skips_incompatible_response_media_types()
    {
        using var services = CreateServices(options => options.AddDefaultProvider<OrderDto, JsonOnlyOrderExamples>());
        var filter = CreateFilter(services);
        var document = CreateDocument(includeXml: false);
        var responseContent = document.Paths["/api/orders"].Operations[OperationType.Post].Responses["200"].Content;
        responseContent.Clear();
        responseContent["application/json"] = new OpenApiMediaType();
        responseContent["text/plain"] = new OpenApiMediaType();

        Apply(filter, document, CreateApiDescription("api/orders", "POST", null, typeof(OrderDto)));

        Assert.Contains("json", responseContent["application/json"].Examples.Keys);
        Assert.Null(responseContent["text/plain"].Example);
        Assert.True(responseContent["text/plain"].Examples == null || responseContent["text/plain"].Examples.Count == 0);
    }

    [Fact]
    public void Explicit_incompatible_response_content_type_fails_with_a_diagnostic()
    {
        using var services = CreateServices(options => options.AddProvider<OrderDto, JsonOnlyOrderExamples>());
        var filter = CreateFilter(services);
        var document = CreateDocument(includeXml: false);
        document.Paths["/api/orders"].Operations[OperationType.Post].Responses["200"].Content["text/plain"] = new OpenApiMediaType();
        var description = CreateApiDescription("api/orders", "POST", null, typeof(OrderDto));
        description.ActionDescriptor = new ActionDescriptor
        {
            EndpointMetadata = new List<object>
            {
                new SwaggerResponseExampleAttribute(typeof(JsonOnlyOrderExamples)) { ContentType = "text/plain" }
            }
        };

        var exception = Assert.Throws<InvalidOperationException>(() => Apply(filter, document, description));

        Assert.Contains("must return non-JSON SwaggerExample<T>.Content", exception.Message, StringComparison.Ordinal);
        Assert.Contains("text/plain", exception.Message, StringComparison.Ordinal);
        Assert.Contains("/api/orders", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Manually_defined_examples_are_preserved_without_resolving_the_default_provider()
    {
        CountingOrderExamples.Calls = 0;
        using var services = CreateServices(options => options.AddDefaultProvider<OrderDto, CountingOrderExamples>());
        var filter = CreateFilter(services);
        var document = CreateDocument(includeXml: false);
        var operation = document.Paths["/api/orders"].Operations[OperationType.Post];
        operation.RequestBody.Content["application/json"].Examples = new Dictionary<string, OpenApiExample>
        {
            ["manual"] = new() { Value = new OpenApiString("manual value") }
        };

        Apply(filter, document, CreateApiDescription("api/orders", "POST", typeof(OrderDto), null));

        var examples = operation.RequestBody.Content["application/json"].Examples;
        Assert.Equal("manual value", Assert.IsType<OpenApiString>(examples["manual"].Value).Value);
        Assert.Equal(0, CountingOrderExamples.Calls);
    }

    [Fact]
    public void Single_mode_prefers_default_example_and_clears_multiple_example_field()
    {
        using var services = CreateServices(options => options.AddProvider<OrderDto, MultipleOrderExamples>());
        var filter = CreateFilter(services, options => options.Mode = SwaggerExamplesMode.Single);
        var document = CreateDocument(includeXml: false);
        var description = CreateApiDescription("api/orders", "POST", typeof(OrderDto), null);
        description.ActionDescriptor = new ActionDescriptor
        {
            EndpointMetadata = new List<object> { new SwaggerRequestExampleAttribute(typeof(MultipleOrderExamples)) }
        };

        Apply(filter, document, description);

        var mediaType = document.Paths["/api/orders"].Operations[OperationType.Post].RequestBody.Content["application/json"];
        Assert.Null(mediaType.Examples);
        Assert.Equal("preferred", ReadString(mediaType.Example, "value"));
        document.Info = new OpenApiInfo { Title = "Single", Version = "v1" };
        using var output = new System.IO.StringWriter(System.Globalization.CultureInfo.InvariantCulture);
        document.SerializeAsV2(new Microsoft.OpenApi.Writers.OpenApiJsonWriter(output));
        using var json = System.Text.Json.JsonDocument.Parse(output.ToString());
        Assert.Contains("preferred", json.RootElement.GetProperty("paths").GetProperty("/api/orders")
            .GetProperty("post").GetProperty("parameters")[0].GetRawText());
    }

    [Fact]
    public void Duplicate_provider_example_names_fail_with_a_diagnostic()
    {
        using var services = CreateServices(options => options.AddProvider<OrderDto, DuplicateOrderExamples>());
        var filter = CreateFilter(services);
        var document = CreateDocument(includeXml: false);
        var description = CreateApiDescription("api/orders", "POST", typeof(OrderDto), null);
        description.ActionDescriptor = new ActionDescriptor
        {
            EndpointMetadata = new List<object> { new SwaggerRequestExampleAttribute(typeof(DuplicateOrderExamples)) }
        };

        var exception = Assert.Throws<InvalidOperationException>(() => Apply(filter, document, description));
        Assert.Contains("duplicate name 'same'", exception.Message, StringComparison.Ordinal);
        Assert.Contains(typeof(DuplicateOrderExamples).FullName, exception.Message, StringComparison.Ordinal);
        Assert.Contains(typeof(OrderDto).FullName, exception.Message, StringComparison.Ordinal);
        Assert.Contains("/api/orders", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Duplicate_provider_registration_is_reported_with_model_provider_and_operation()
    {
        using var services = CreateServices(options =>
        {
            options.AddProvider<OrderDto, OperationOrderExamples>();
            options.AddProvider<OrderDto, OperationOrderExamples>();
        });
        var filter = CreateFilter(services);
        var document = CreateDocument(includeXml: false);
        var description = CreateApiDescription("api/orders", "POST", typeof(OrderDto), null);
        description.ActionDescriptor = new ActionDescriptor
        {
            EndpointMetadata = new List<object> { new SwaggerRequestExampleAttribute(typeof(OperationOrderExamples)) }
        };

        var exception = Assert.Throws<InvalidOperationException>(() => Apply(filter, document, description));
        Assert.Contains(typeof(OrderDto).FullName, exception.Message, StringComparison.Ordinal);
        Assert.Contains(typeof(OperationOrderExamples).FullName, exception.Message, StringComparison.Ordinal);
        Assert.Contains("/api/orders", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Invalid_provider_is_reported_with_model_provider_and_operation()
    {
        using var services = CreateServices(options => options.AddProvider<OrderDto, AbstractOrderExamples>());
        var filter = CreateFilter(services);
        var document = CreateDocument(includeXml: false);
        var description = CreateApiDescription("api/orders", "POST", typeof(OrderDto), null);
        description.ActionDescriptor = new ActionDescriptor
        {
            EndpointMetadata = new List<object> { new SwaggerRequestExampleAttribute(typeof(AbstractOrderExamples)) }
        };

        var exception = Assert.Throws<InvalidOperationException>(() => Apply(filter, document, description));
        Assert.Contains(typeof(OrderDto).FullName, exception.Message, StringComparison.Ordinal);
        Assert.Contains(typeof(AbstractOrderExamples).FullName, exception.Message, StringComparison.Ordinal);
        Assert.Contains("/api/orders", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Provider_is_resolved_once_per_document_scope_and_scoped_dependencies_are_disposed()
    {
        ScopeMarker.Created = 0;
        ScopeMarker.Disposed = 0;
        ScopeAwareOrderExamples.Calls = 0;
        using var services = CreateServices(options => options.AddProvider<OrderDto, ScopeAwareOrderExamples>());
        var filter = CreateFilter(services);

        var firstDocument = CreateDocument(includeXml: false);
        Apply(filter, firstDocument,
            CreateEndpointRequestDescription("api/orders"),
            CreateEndpointRequestDescription("minimal/orders"));

        Assert.Equal(1, ScopeMarker.Created);
        Assert.Equal(1, ScopeMarker.Disposed);
        Assert.Equal(1, ScopeAwareOrderExamples.Calls);

        var secondDocument = CreateDocument(includeXml: false);
        Apply(filter, secondDocument, CreateEndpointRequestDescription("api/orders"));

        Assert.Equal(2, ScopeMarker.Created);
        Assert.Equal(2, ScopeMarker.Disposed);
        Assert.Equal(2, ScopeAwareOrderExamples.Calls);
    }

    [Fact]
    public void Conflicting_operation_attributes_fail_instead_of_silently_choosing_one()
    {
        using var services = CreateServices(options =>
        {
            options.AddProvider<OrderDto, OperationOrderExamples>();
            options.AddProvider<OrderDto, MultipleOrderExamples>();
        });
        var filter = CreateFilter(services);
        var document = CreateDocument(includeXml: false);
        var description = CreateApiDescription("api/orders", "POST", typeof(OrderDto), null);
        description.ActionDescriptor = new ActionDescriptor
        {
            EndpointMetadata = new List<object>
            {
                new SwaggerRequestExampleAttribute(typeof(OperationOrderExamples)),
                new SwaggerRequestExampleAttribute(typeof(MultipleOrderExamples))
            }
        };

        var exception = Assert.Throws<InvalidOperationException>(() => Apply(filter, document, description));
        Assert.Contains("both target", exception.Message, StringComparison.Ordinal);
        Assert.Contains("/api/orders", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Enable_examples_registers_one_filter_and_validates_mode()
    {
        var options = new SwaggerGenOptions();

        options.EnableExamples();
        options.EnableExamples();

        Assert.Single(options.DocumentFilterDescriptors, descriptor => descriptor.Type == typeof(SwaggerExamplesDocumentFilter));
        Assert.Throws<ArgumentOutOfRangeException>(() => options.EnableExamples(configure => configure.Mode = (SwaggerExamplesMode)42));
    }

    private static ServiceProvider CreateServices(Action<SwaggerExamplesRegistrationOptions> configure)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSwaggerGen();
        services.AddScoped<ScopeMarker>();
        services.AddSwaggerExamples(configure);
        return services.BuildServiceProvider();
    }

    private static SwaggerExamplesDocumentFilter CreateFilter(
        IServiceProvider services,
        Action<SwaggerExamplesOptions> configure = null)
    {
        var options = new SwaggerExamplesOptions();
        configure?.Invoke(options);
        return new SwaggerExamplesDocumentFilter(
            services.GetRequiredService<IServiceScopeFactory>(),
            options,
            services.GetRequiredService<ILogger<SwaggerExamplesDocumentFilter>>());
    }

    private static void Apply(SwaggerExamplesDocumentFilter filter, OpenApiDocument document, ApiDescription description)
        => Apply(filter, document, new[] { description });

    private static void Apply(SwaggerExamplesDocumentFilter filter, OpenApiDocument document, params ApiDescription[] descriptions)
    {
        var context = new DocumentFilterContext(descriptions, null, new SchemaRepository());
        filter.Apply(document, context);
    }

    private static ApiDescription CreateEndpointRequestDescription(string relativePath)
    {
        var description = CreateApiDescription(relativePath, "POST", typeof(OrderDto), null);
        description.ActionDescriptor = new ActionDescriptor
        {
            EndpointMetadata = new List<object> { new SwaggerRequestExampleAttribute(typeof(ScopeAwareOrderExamples)) }
        };
        return description;
    }

    private static OpenApiDocument CreateDocument(bool includeXml = true)
    {
        var document = new OpenApiDocument
        {
            Paths = new OpenApiPaths
            {
                ["/api/orders"] = CreatePathItem(),
                ["/minimal/orders"] = CreatePathItem()
            }
        };
        if (!includeXml)
        {
            foreach (var path in document.Paths.Values)
                path.Operations[OperationType.Post].RequestBody.Content.Remove("application/xml");
        }
        return document;
    }

    private static OpenApiPathItem CreatePathItem() => new()
    {
        Operations = new Dictionary<OperationType, OpenApiOperation>
        {
            [OperationType.Post] = new()
            {
                RequestBody = new OpenApiRequestBody
                {
                    Content = new Dictionary<string, OpenApiMediaType>
                    {
                        ["application/json"] = new(),
                        ["application/xml"] = new()
                    }
                },
                Responses = new OpenApiResponses
                {
                    ["200"] = new OpenApiResponse
                    {
                        Content = new Dictionary<string, OpenApiMediaType> { ["text/json; charset=utf-8"] = new() }
                    }
                }
            }
        }
    };

    private static ApiDescription CreateApiDescription(string relativePath, string method, Type requestType, Type responseType)
    {
        var description = new ApiDescription
        {
            RelativePath = relativePath,
            HttpMethod = method,
            ActionDescriptor = new ActionDescriptor()
        };
        if (requestType != null)
        {
            description.ParameterDescriptions.Add(new ApiParameterDescription
            {
                Name = "order",
                Type = requestType,
                Source = BindingSource.Body
            });
        }
        if (responseType != null)
        {
            description.SupportedResponseTypes.Add(new ApiResponseType
            {
                StatusCode = 200,
                Type = responseType,
                ApiResponseFormats = new List<ApiResponseFormat> { new() { MediaType = "application/json" } }
            });
        }
        return description;
    }

    private static string ReadString(IOpenApiAny value, string propertyName)
    {
        var obj = Assert.IsType<OpenApiObject>(value);
        return Assert.IsType<OpenApiString>(obj[propertyName]).Value;
    }

    public sealed class OrderDto
    {
        public string Value { get; set; }
    }

    [SwaggerRequestExample(typeof(DefaultOrderExamples), ParameterName = "order")]
    private sealed class MvcExamplesController
    {
        [SwaggerRequestExample(typeof(OperationOrderExamples), ParameterName = "order", ContentType = "application/json")]
        [SwaggerResponseExample(typeof(DefaultOrderExamples))]
        public void Create() { }
    }

    public sealed class DefaultOrderExamples : ISwaggerExamplesProvider<OrderDto>
    {
        public IEnumerable<SwaggerExample<OrderDto>> GetExamples()
        {
            yield return new SwaggerExample<OrderDto>("default", new OrderDto { Value = "default" });
            yield return SwaggerExample<OrderDto>.Content("fallback xml", "xml-default");
        }
    }

    public sealed class OperationOrderExamples : ISwaggerExamplesProvider<OrderDto>
    {
        public IEnumerable<SwaggerExample<OrderDto>> GetExamples()
        {
            yield return new SwaggerExample<OrderDto>("operation", new OrderDto { Value = "operation" });
        }
    }

    public sealed class JsonOnlyOrderExamples : ISwaggerExamplesProvider<OrderDto>
    {
        public IEnumerable<SwaggerExample<OrderDto>> GetExamples()
        {
            yield return new SwaggerExample<OrderDto>("json", new OrderDto { Value = "json" });
        }
    }

    public sealed class CountingOrderExamples : ISwaggerExamplesProvider<OrderDto>
    {
        public static int Calls;

        public IEnumerable<SwaggerExample<OrderDto>> GetExamples()
        {
            Calls++;
            yield return new SwaggerExample<OrderDto>("counted", new OrderDto { Value = "counted" });
        }
    }

    public sealed class MultipleOrderExamples : ISwaggerExamplesProvider<OrderDto>
    {
        public IEnumerable<SwaggerExample<OrderDto>> GetExamples()
        {
            yield return new SwaggerExample<OrderDto>("zulu", new OrderDto { Value = "zulu" });
            yield return new SwaggerExample<OrderDto>("default", new OrderDto { Value = "preferred" });
        }
    }

    public sealed class OrdinalOrderExamples : ISwaggerExamplesProvider<OrderDto>
    {
        public IEnumerable<SwaggerExample<OrderDto>> GetExamples()
        {
            yield return new("zulu", new OrderDto { Value = "last" });
            yield return new("Alpha", new OrderDto { Value = "ordinal-first" });
        }
    }

    public sealed class DuplicateOrderExamples : ISwaggerExamplesProvider<OrderDto>
    {
        public IEnumerable<SwaggerExample<OrderDto>> GetExamples()
        {
            yield return new SwaggerExample<OrderDto>("same", new OrderDto());
            yield return new SwaggerExample<OrderDto>("same", new OrderDto());
        }
    }

    public abstract class AbstractOrderExamples : ISwaggerExamplesProvider<OrderDto>
    {
        public abstract IEnumerable<SwaggerExample<OrderDto>> GetExamples();
    }

    public sealed class ScopeMarker : IDisposable
    {
        public ScopeMarker() => Created++;

        public static int Created;
        public static int Disposed;

        public void Dispose() => Disposed++;
    }

    public sealed class ScopeAwareOrderExamples : ISwaggerExamplesProvider<OrderDto>
    {
        private readonly ScopeMarker _scopeMarker;

        public ScopeAwareOrderExamples(ScopeMarker scopeMarker) => _scopeMarker = scopeMarker;

        public static int Calls;

        public IEnumerable<SwaggerExample<OrderDto>> GetExamples()
        {
            Calls++;
            _ = _scopeMarker;
            return new[] { new SwaggerExample<OrderDto>("scoped", new OrderDto { Value = "scoped" }) };
        }
    }
}
