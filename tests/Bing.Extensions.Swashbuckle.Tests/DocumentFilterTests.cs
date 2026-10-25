using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Threading.Tasks;
using Bing.Swashbuckle.Attributes;
using Bing.Swashbuckle;
using Bing.Swashbuckle.Filters.Operations;
using Bing.Swashbuckle.Filters.Documents;
using Bing.Swashbuckle.Internals;
using Bing.Swashbuckle.SwaggerGen;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ApplicationModels;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;
using Xunit;
using InternalEnum = Bing.Swashbuckle.Internals.Enum;

namespace Bing.Extensions.Swashbuckle.Tests;

public sealed class DocumentFilterTests
{
    [Fact]
    public void Url_merge_preserves_distinct_external_parameter_references_and_equal_extensions()
    {
        var paths = new OpenApiPaths
        {
            ["/Orders"] = new OpenApiPathItem
            {
                Parameters = new List<OpenApiParameter>
                {
                    new() { Reference = new OpenApiReference { Type = ReferenceType.Parameter, ExternalResource = "first.yaml", Id = "Shared" } }
                },
                Operations = new Dictionary<OperationType, OpenApiOperation>
                {
                    [OperationType.Get] = new()
                    {
                        Parameters = new List<OpenApiParameter>
                        {
                            new() { Reference = new OpenApiReference { Type = ReferenceType.Parameter, ExternalResource = "second.yaml", Id = "Shared" } }
                        }
                    }
                },
                Extensions = new Dictionary<string, Microsoft.OpenApi.Interfaces.IOpenApiExtension> { ["x-owner"] = new OpenApiString("orders") }
            },
            ["/orders"] = new OpenApiPathItem
            {
                Operations = new Dictionary<OperationType, OpenApiOperation> { [OperationType.Post] = new() },
                Extensions = new Dictionary<string, Microsoft.OpenApi.Interfaces.IOpenApiExtension> { ["x-owner"] = new OpenApiString("orders") }
            }
        };
        var merged = UrlConvert.ConvertKeys(paths, UrlConvert.Lower)["/orders"];
        Assert.Equal(2, merged.Operations[OperationType.Get].Parameters.Count);
        Assert.Equal("orders", Assert.IsType<OpenApiString>(merged.Extensions["x-owner"]).Value);
    }

    [Fact]
    public void Enum_descriptions_preserve_all_integral_underlying_types_and_values()
    {
        AssertEnumValue(typeof(SByteEnum), nameof(SByteEnum.Negative), (sbyte)-1);
        AssertEnumValue(typeof(ByteEnum), nameof(ByteEnum.Maximum), byte.MaxValue);
        AssertEnumValue(typeof(Int16Enum), nameof(Int16Enum.Negative), (short)-1234);
        AssertEnumValue(typeof(UInt16Enum), nameof(UInt16Enum.Maximum), ushort.MaxValue);
        AssertEnumValue(typeof(Int32Enum), nameof(Int32Enum.Negative), -123456);
        AssertEnumValue(typeof(UInt32Enum), nameof(UInt32Enum.Maximum), uint.MaxValue);
        AssertEnumValue(typeof(Int64Enum), nameof(Int64Enum.Negative), long.MinValue);
        AssertEnumValue(typeof(UInt64Enum), nameof(UInt64Enum.Maximum), ulong.MaxValue);
    }

    [Fact]
    public void Enum_description_cache_is_safe_under_concurrent_access()
    {
        var results = new ConcurrentBag<IReadOnlyList<(object Value, string Name, string Description)>>();

        Parallel.For(0, 128, _ => results.Add(InternalEnum.GetDescriptions(typeof(UInt64Enum))));

        Assert.Equal(128, results.Count);
        Assert.All(results, result => Assert.Contains(result, item => Equals(item.Value, ulong.MaxValue)));
        Assert.All(results, result => Assert.Same(results.First(), result));
    }

    [Fact]
    public void Upload_filter_honors_required_and_preserves_existing_multipart_fields()
    {
        var optionalOperation = CreateUploadOperation();
        var optionalSchemaBeforeFilter = optionalOperation.RequestBody.Content["multipart/form-data"].Schema;
        optionalSchemaBeforeFilter.Properties["optionalFile"] = new OpenApiSchema { Type = "string" };
        optionalSchemaBeforeFilter.Required.Add("optionalFile");
        new FileParameterOperationFilter().Apply(
            optionalOperation,
            CreateOperationContext(nameof(UploadFixtures.OptionalFile), "POST"));

        var optionalSchema = optionalOperation.RequestBody.Content["multipart/form-data"].Schema;
        Assert.Contains("caption", optionalSchema.Properties.Keys);
        Assert.Contains("optionalFile", optionalSchema.Properties.Keys);
        Assert.Contains("caption", optionalSchema.Required);
        Assert.DoesNotContain("optionalFile", optionalSchema.Required);

        var requiredOperation = CreateUploadOperation();
        new FileParameterOperationFilter().Apply(
            requiredOperation,
            CreateOperationContext(nameof(UploadFixtures.RequiredFile), "POST"));

        var requiredSchema = requiredOperation.RequestBody.Content["multipart/form-data"].Schema;
        Assert.Contains("requiredFile", requiredSchema.Required);
    }

    [Fact]
    public void Upload_filter_uses_case_sensitive_field_names_and_preserves_other_required_fields()
    {
        var operation = CreateUploadOperation();
        var schema = operation.RequestBody.Content["multipart/form-data"].Schema;
        schema.Properties["File"] = new OpenApiSchema { Type = "string" };
        schema.Required.Add("File");

        new FileParameterOperationFilter().Apply(
            operation,
            CreateOperationContext(nameof(UploadFixtures.OptionalLowerCaseFile), "POST"));

        Assert.Contains("File", schema.Properties.Keys);
        Assert.Contains("file", schema.Properties.Keys);
        Assert.Contains("File", schema.Required);
        Assert.DoesNotContain("file", schema.Required);

        var emptySchema = new OpenApiSchema { Type = "object" };
        var emptyOperation = new OpenApiOperation
        {
            Parameters = new List<OpenApiParameter>(),
            RequestBody = new OpenApiRequestBody
            {
                Content = new Dictionary<string, OpenApiMediaType>
                {
                    ["multipart/form-data"] = new OpenApiMediaType { Schema = emptySchema }
                }
            }
        };
        new FileParameterOperationFilter().Apply(
            emptyOperation,
            CreateOperationContext(nameof(UploadFixtures.OptionalLowerCaseFile), "POST"));
        emptySchema.Properties["File"] = new OpenApiSchema { Type = "string" };
        emptySchema.Required.Add("File");

        Assert.Contains("File", emptySchema.Properties.Keys);
        Assert.Contains("file", emptySchema.Properties.Keys);
        Assert.Contains("File", emptySchema.Required);
    }

    [Fact]
    public void Upload_filter_clear_option_keeps_existing_form_fields_while_clearing_parameters()
    {
        var operation = CreateUploadOperation();
        operation.Parameters.Add(new OpenApiParameter { Name = "page", In = ParameterLocation.Query });

        new FileParameterOperationFilter().Apply(
            operation,
            CreateOperationContext(nameof(UploadFixtures.ClearParameters), "PUT"));

        Assert.Empty(operation.Parameters);
        var schema = operation.RequestBody.Content["multipart/form-data"].Schema;
        Assert.Contains("caption", schema.Properties.Keys);
        Assert.Contains("clearFile", schema.Properties.Keys);
        Assert.Contains("caption", schema.Required);
        Assert.Contains("clearFile", schema.Required);
    }

    [Fact]
    public void Url_conversion_uses_invariant_casing_and_merges_different_verbs()
    {
        var originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
            Assert.Equal("/API/ITEMS", UrlConvert.Upper("/api/items"));
            Assert.Equal("/Items", UrlConvert.FirstUpper("/items"));
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }

        var paths = new OpenApiPaths
        {
            ["/Orders"] = PathItem(OperationType.Get),
            ["/orders"] = PathItem(OperationType.Post)
        };

        var converted = UrlConvert.ConvertKeys(paths, UrlConvert.Lower);

        Assert.Single(converted);
        Assert.Contains(OperationType.Get, converted["/orders"].Operations.Keys);
        Assert.Contains(OperationType.Post, converted["/orders"].Operations.Keys);
    }

    [Fact]
    public void Url_conversion_preserves_path_parameters_and_servers_per_operation()
    {
        var sharedExtension = new OpenApiString("shared");
        var getOperation = new OpenApiOperation
        {
            Parameters = new List<OpenApiParameter>(),
            Servers = null
        };
        var postOperation = new OpenApiOperation
        {
            Parameters = new List<OpenApiParameter>(),
            Servers = null
        };
        var paths = new OpenApiPaths
        {
            ["/Orders"] = new OpenApiPathItem
            {
                Summary = "order operations",
                Description = "order endpoints",
                Parameters = new List<OpenApiParameter>
                {
                    new() { Name = "X-First", In = ParameterLocation.Header, Required = true }
                },
                Servers = new List<OpenApiServer> { new() { Url = "https://first.example/api" } },
                Extensions = new Dictionary<string, Microsoft.OpenApi.Interfaces.IOpenApiExtension>
                {
                    ["x-shared"] = sharedExtension,
                    ["x-first"] = new OpenApiString("first")
                },
                Operations = new Dictionary<OperationType, OpenApiOperation> { [OperationType.Get] = getOperation }
            },
            ["/orders"] = new OpenApiPathItem
            {
                Summary = "order operations",
                Description = "order endpoints",
                Parameters = new List<OpenApiParameter>
                {
                    new() { Name = "X-Tenant", In = ParameterLocation.Header, Required = true }
                },
                Servers = new List<OpenApiServer> { new() { Url = "https://second.example/api" } },
                Extensions = new Dictionary<string, Microsoft.OpenApi.Interfaces.IOpenApiExtension>
                {
                    ["x-shared"] = sharedExtension,
                    ["x-second"] = new OpenApiString("second")
                },
                Operations = new Dictionary<OperationType, OpenApiOperation> { [OperationType.Post] = postOperation }
            }
        };

        var converted = UrlConvert.ConvertKeys(paths, UrlConvert.Lower);
        var pathItem = converted["/orders"];
        var convertedGet = pathItem.Operations[OperationType.Get];
        var convertedPost = pathItem.Operations[OperationType.Post];

        Assert.Equal("order operations", pathItem.Summary);
        Assert.Equal("order endpoints", pathItem.Description);
        Assert.Contains("x-first", pathItem.Extensions.Keys);
        Assert.Contains("x-second", pathItem.Extensions.Keys);
        Assert.Same(sharedExtension, pathItem.Extensions["x-shared"]);
        Assert.Null(pathItem.Parameters);
        Assert.Null(pathItem.Servers);
        Assert.Contains(convertedGet.Parameters, parameter => parameter.Name == "X-First" && parameter.Required);
        Assert.DoesNotContain(convertedGet.Parameters, parameter => parameter.Name == "X-Tenant");
        Assert.Contains(convertedPost.Parameters, parameter => parameter.Name == "X-Tenant" && parameter.Required);
        Assert.DoesNotContain(convertedPost.Parameters, parameter => parameter.Name == "X-First");
        Assert.Equal("https://first.example/api", Assert.Single(convertedGet.Servers).Url);
        Assert.Equal("https://second.example/api", Assert.Single(convertedPost.Servers).Url);
        Assert.Empty(getOperation.Parameters);
        Assert.Empty(postOperation.Parameters);
        Assert.Null(getOperation.Servers);
        Assert.Null(postOperation.Servers);
    }

    [Fact]
    public void Url_conversion_reports_conflicting_path_item_metadata()
    {
        var summaryPaths = new OpenApiPaths
        {
            ["/Orders"] = new OpenApiPathItem
            {
                Summary = "orders",
                Operations = new Dictionary<OperationType, OpenApiOperation> { [OperationType.Get] = new() }
            },
            ["/orders"] = new OpenApiPathItem
            {
                Summary = "other summary",
                Operations = new Dictionary<OperationType, OpenApiOperation> { [OperationType.Post] = new() }
            }
        };

        var summaryException = Assert.Throws<InvalidOperationException>(
            () => UrlConvert.ConvertKeys(summaryPaths, UrlConvert.Lower));
        Assert.Contains("summary", summaryException.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("/orders", summaryException.Message, StringComparison.OrdinalIgnoreCase);

        var extensionPaths = new OpenApiPaths
        {
            ["/Orders"] = new OpenApiPathItem
            {
                Extensions = new Dictionary<string, Microsoft.OpenApi.Interfaces.IOpenApiExtension>
                {
                    ["x-owner"] = new OpenApiString("first")
                },
                Operations = new Dictionary<OperationType, OpenApiOperation> { [OperationType.Get] = new() }
            },
            ["/orders"] = new OpenApiPathItem
            {
                Extensions = new Dictionary<string, Microsoft.OpenApi.Interfaces.IOpenApiExtension>
                {
                    ["x-owner"] = new OpenApiString("second")
                },
                Operations = new Dictionary<OperationType, OpenApiOperation> { [OperationType.Post] = new() }
            }
        };

        var extensionException = Assert.Throws<InvalidOperationException>(
            () => UrlConvert.ConvertKeys(extensionPaths, UrlConvert.Lower));
        Assert.Contains("x-owner", extensionException.Message, StringComparison.OrdinalIgnoreCase);

        var referencePaths = new OpenApiPaths
        {
            ["/Orders"] = new OpenApiPathItem
            {
                Reference = new OpenApiReference { ExternalResource = "shared.yaml#/paths/~1orders" }
            },
            ["/orders"] = new OpenApiPathItem
            {
                Operations = new Dictionary<OperationType, OpenApiOperation> { [OperationType.Get] = new() }
            }
        };

        var referenceException = Assert.Throws<InvalidOperationException>(
            () => UrlConvert.ConvertKeys(referencePaths, UrlConvert.Lower));
        Assert.Contains("referenced", referenceException.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Url_conversion_throws_on_same_verb_collision_instead_of_overwriting()
    {
        var paths = new OpenApiPaths
        {
            ["/Orders"] = PathItem(OperationType.Get),
            ["/orders"] = PathItem(OperationType.Get)
        };

        var exception = Assert.Throws<InvalidOperationException>(() => UrlConvert.ConvertKeys(paths, UrlConvert.Lower));

        Assert.Contains("/orders", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Get", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Common_parameters_are_deduplicated_by_name_and_location_with_existing_values_winning()
    {
        var existingHeader = new OpenApiParameter
        {
            Name = "Authorization",
            In = ParameterLocation.Header,
            Description = "provided by the endpoint",
            Required = true
        };
        var sameNameQuery = new OpenApiParameter { Name = "Authorization", In = ParameterLocation.Query };
        var duplicateCommonHeader = new OpenApiParameter
        {
            Name = "authorization",
            In = ParameterLocation.Header,
            Description = "must not replace endpoint metadata"
        };
        var customHeader = new OpenApiParameter { Name = "X-Trace-Id", In = ParameterLocation.Header };
        var operation = new OpenApiOperation
        {
            Parameters = new List<OpenApiParameter> { existingHeader, sameNameQuery }
        };

        new CommonParametersOperationFilter(new[] { duplicateCommonHeader, customHeader })
            .Apply(operation, CreateOperationContext(nameof(UploadFixtures.RequiredFile), "GET"));

        Assert.Same(existingHeader, Assert.Single(operation.Parameters, parameter =>
            parameter.In == ParameterLocation.Header && parameter.Name.Equals("Authorization", StringComparison.OrdinalIgnoreCase)));
        Assert.Equal("provided by the endpoint", existingHeader.Description);
        Assert.Contains(sameNameQuery, operation.Parameters);
        Assert.Single(operation.Parameters, parameter =>
            parameter.In == ParameterLocation.Header && parameter.Name == "X-Trace-Id");
        Assert.Single(operation.Parameters, parameter =>
            parameter.In == ParameterLocation.Header && parameter.Name == "X-Requested-With");
    }

    [Fact]
    public void Response_headers_merge_identical_duplicates_case_insensitively()
    {
        var operation = OperationWithSuccessResponse();

        new ResponseHeadersOperationFilter().Apply(
            operation,
            CreateOperationContext(nameof(ResponseHeaderFixtures.Identical), "GET"));

        var header = Assert.Single(operation.Responses["200"].Headers);
        Assert.Equal("X-Trace-Id", header.Key);
        Assert.Equal("trace identifier", header.Value.Description);
    }

    [Fact]
    public void Response_headers_report_conflicting_duplicate_metadata()
    {
        var operation = OperationWithSuccessResponse();

        var exception = Assert.Throws<InvalidOperationException>(() => new ResponseHeadersOperationFilter().Apply(
            operation,
            CreateOperationContext(nameof(ResponseHeaderFixtures.Conflicting), "GET")));

        Assert.Contains("X-Trace-Id", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("200", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Response_type_provider_recursively_unwraps_generic_async_and_action_result_types()
    {
        var calls = ApplyResponseTypeProvider();

        AssertCall(calls, nameof(ResponseTypeFixtures.TaskValueActionResult), typeof(string), isVoid: false);
        AssertCall(calls, nameof(ResponseTypeFixtures.ValueTaskActionResult), typeof(int), isVoid: false);
        AssertCall(calls, nameof(ResponseTypeFixtures.NestedWrappers), typeof(decimal), isVoid: false);
    }

    [Fact]
    public void Response_type_provider_does_not_wrap_action_results_and_preserves_empty_returns()
    {
        var calls = ApplyResponseTypeProvider();

        Assert.DoesNotContain(calls, call => call.MethodName == nameof(ResponseTypeFixtures.ActionResultOnly));
        Assert.DoesNotContain(calls, call => call.MethodName == nameof(ResponseTypeFixtures.IActionResultOnly));
        Assert.DoesNotContain(calls, call => call.MethodName == nameof(ResponseTypeFixtures.TaskIActionResult));
        Assert.DoesNotContain(calls, call => call.MethodName == nameof(ResponseTypeFixtures.TaskActionResultOnly));
        AssertCall(calls, nameof(ResponseTypeFixtures.VoidReturn), typeof(void), isVoid: true);
        AssertCall(calls, nameof(ResponseTypeFixtures.TaskReturn), typeof(Task), isVoid: true);
        AssertCall(calls, nameof(ResponseTypeFixtures.ValueTaskReturn), typeof(ValueTask), isVoid: true);
    }

    private static void AssertEnumValue(Type enumType, string memberName, object expectedValue)
    {
        var item = Assert.Single(InternalEnum.GetDescriptions(enumType), description => description.Name == memberName);
        Assert.IsType(expectedValue.GetType(), item.Value);
        Assert.Equal(expectedValue, item.Value);
    }

    private static OpenApiPathItem PathItem(OperationType operationType) => new()
    {
        Operations = new Dictionary<OperationType, OpenApiOperation>
        {
            [operationType] = new OpenApiOperation { OperationId = operationType.ToString() }
        }
    };

    private static OpenApiOperation CreateUploadOperation()
    {
        var schema = new OpenApiSchema
        {
            Type = "object",
            Properties = new Dictionary<string, OpenApiSchema> { ["caption"] = new OpenApiSchema { Type = "string" } },
            Required = new HashSet<string> { "caption" }
        };
        return new OpenApiOperation
        {
            Parameters = new List<OpenApiParameter>(),
            RequestBody = new OpenApiRequestBody
            {
                Content = new Dictionary<string, OpenApiMediaType>
                {
                    ["multipart/form-data"] = new OpenApiMediaType { Schema = schema }
                }
            }
        };
    }

    private static OperationFilterContext CreateOperationContext(string methodName, string httpMethod)
    {
        var method = typeof(UploadFixtures).GetMethod(methodName) ??
                     typeof(ResponseHeaderFixtures).GetMethod(methodName);
        return new OperationFilterContext(
            new ApiDescription { HttpMethod = httpMethod },
            null,
            new SchemaRepository(),
            method);
    }

    private static OpenApiOperation OperationWithSuccessResponse() => new()
    {
        Responses = new OpenApiResponses { ["200"] = new OpenApiResponse() }
    };

    private static List<(string MethodName, Type Type, bool IsVoid)> ApplyResponseTypeProvider()
    {
        var calls = new List<(string MethodName, Type Type, bool IsVoid)>();
        var options = new SwaggerExOptions
        {
            GlobalResponseWrapperAction = (action, type, isVoid) => calls.Add((action.ActionMethod.Name, type, isVoid))
        };
        var provider = new ProduceResponseTypeModelProvider(options);
        var context = new ApplicationModelProviderContext(Array.Empty<TypeInfo>());
        var controller = new ControllerModel(typeof(ResponseTypeFixtures).GetTypeInfo(), Array.Empty<object>());
        foreach (var method in typeof(ResponseTypeFixtures).GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
            controller.Actions.Add(new ActionModel(method, method.GetCustomAttributes(inherit: true).Cast<object>().ToArray()));
        context.Result.Controllers.Add(controller);

        provider.OnProvidersExecuting(context);
        return calls;
    }

    private static void AssertCall(
        IEnumerable<(string MethodName, Type Type, bool IsVoid)> calls,
        string methodName,
        Type expectedType,
        bool isVoid)
    {
        var call = Assert.Single(calls, item => item.MethodName == methodName);
        Assert.Equal(expectedType, call.Type);
        Assert.Equal(isVoid, call.IsVoid);
    }

    private enum SByteEnum : sbyte { Negative = -1 }
    private enum ByteEnum : byte { Maximum = byte.MaxValue }
    private enum Int16Enum : short { Negative = -1234 }
    private enum UInt16Enum : ushort { Maximum = ushort.MaxValue }
    private enum Int32Enum : int { Negative = -123456 }
    private enum UInt32Enum : uint { Maximum = uint.MaxValue }
    private enum Int64Enum : long { Negative = long.MinValue }
    private enum UInt64Enum : ulong { Maximum = ulong.MaxValue }

    private static class UploadFixtures
    {
        [SwaggerUpload(FieldName = "optionalFile", Required = false)]
        public static void OptionalFile() { }

        [SwaggerUpload(FieldName = "file", Required = false)]
        public static void OptionalLowerCaseFile() { }

        [SwaggerUpload(FieldName = "requiredFile")]
        public static void RequiredFile() { }

        [SwaggerUpload(FieldName = "clearFile", ClearOtherParameters = true)]
        public static void ClearParameters() { }
    }

    private static class ResponseHeaderFixtures
    {
        [SwaggerResponseHeader(200, "X-Trace-Id", "string", "trace identifier")]
        [SwaggerResponseHeader(200, "x-trace-id", "string", "trace identifier")]
        public static void Identical() { }

        [SwaggerResponseHeader(200, "X-Trace-Id", "string", "trace identifier")]
        [SwaggerResponseHeader(200, "x-trace-id", "integer", "different metadata")]
        public static void Conflicting() { }
    }

    private static class ResponseTypeFixtures
    {
        public static Task<ActionResult<string>> TaskValueActionResult() => Task.FromResult<ActionResult<string>>("value");
        public static ValueTask<ActionResult<int>> ValueTaskActionResult() => new(new ActionResult<int>(1));
        public static Task<ValueTask<ActionResult<decimal>>> NestedWrappers() =>
            Task.FromResult(new ValueTask<ActionResult<decimal>>(new ActionResult<decimal>(1m)));
        public static ActionResult ActionResultOnly() => null;
        public static IActionResult IActionResultOnly() => null;
        public static Task<IActionResult> TaskIActionResult() => Task.FromResult<IActionResult>(null);
        public static Task<ActionResult> TaskActionResultOnly() => Task.FromResult<ActionResult>(null);
        public static void VoidReturn() { }
        public static Task TaskReturn() => Task.CompletedTask;
        public static ValueTask ValueTaskReturn() => ValueTask.CompletedTask;
    }
}
