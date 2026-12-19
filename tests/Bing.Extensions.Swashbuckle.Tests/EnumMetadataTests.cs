using System;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Bing.Swashbuckle;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;
using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Interfaces;
using Microsoft.OpenApi.Models;
using Microsoft.OpenApi.Writers;
using Swashbuckle.AspNetCore.Swagger;
using Swashbuckle.AspNetCore.SwaggerGen;
using Xunit;

namespace Bing.Extensions.Swashbuckle.Tests;

public sealed class EnumMetadataTests
{
    private enum WireValue { First = 1, Second, Third }

    private sealed class WireResolver : ISerializerDataContractResolver
    {
        public DataContract Contract { get; set; }
        public DataContract GetDataContractForType(Type type) => Contract;
    }

    private static OpenApiSchema WireSchema(DataContract contract)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddControllers();
        services.AddSwaggerEx(o => o.AddSwaggerGenAction = g => g.UseInlineDefinitionsForEnums());
        services.AddSingleton<ISerializerDataContractResolver>(new WireResolver { Contract = contract });
        using var provider = services.BuildServiceProvider();
        return GenerateSchema<WireValue>(provider);
    }

    [Fact]
    public void Custom_string_enum_compares_decoded_values_and_preserves_case()
    {
        var schema = WireSchema(DataContract.ForPrimitive(typeof(WireValue), DataType.String, null,
            value => (WireValue)value switch { WireValue.First => "\"a\"", WireValue.Second => "\"\\u0061\"", _ => "\"A\"" }));
        Assert.Equal(new[] { "a", "A" }, schema.Enum.Cast<OpenApiString>().Select(x => x.Value));
    }

    [Fact]
    public void Legacy_enum_preserves_explicit_subset_and_order()
    {
#pragma warning disable CS0618 // 专门验证旧版解析器传入的显式值列表。
        var schema = WireSchema(DataContract.ForPrimitive(typeof(WireValue), DataType.Integer, "int32", new object[] { 3, 1, 3 }));
#pragma warning restore CS0618
        Assert.Equal(new[] { 3, 1 }, schema.Enum.Cast<OpenApiInteger>().Select(x => x.Value));
    }

    [Theory]
    [InlineData(typeof(ByteValue), "255")]
    [InlineData(typeof(SByteValue), "-128")]
    [InlineData(typeof(ShortValue), "-32768")]
    [InlineData(typeof(UShortValue), "65535")]
    [InlineData(typeof(IntValue), "-2147483648")]
    [InlineData(typeof(UIntValue), "4294967295")]
    [InlineData(typeof(LongValue), "-9223372036854775808")]
    [InlineData(typeof(UInt64Enum), "18446744073709551615")]
    public void Every_integral_underlying_type_keeps_value_and_metadata(Type type, string expected)
    {
        using var provider = CreateStandaloneProvider(options => { options.UseInlineDefinitionsForEnums(); options.ShowEnumMetadata(); });
        var schema = provider.GetRequiredService<ISchemaGenerator>().GenerateSchema(type, new SchemaRepository());
        Assert.Equal(expected, Serialize(Assert.Single(schema.Enum)));
        Assert.Equal(new[] { "Maximum" }, ReadStrings(schema, "x-enumNames"));
    }

    [Fact]
    public void Standalone_AddSwaggerGen_aligns_metadata_to_schema_values_and_uses_first_alias()
    {
        using var provider = CreateStandaloneProvider(options =>
        {
            options.UseInlineDefinitionsForEnums();
            options.ShowEnumMetadata(metadata =>
            {
                metadata.EnumNamesExtensionName = "x-values";
                metadata.EnumDescriptionsExtensionName = "x-details";
            });
        });

        var schema = GenerateSchema<AliasedEnum>(provider);
        var serializedValues = schema.Enum.Select(Serialize).ToArray();

        Assert.Equal(new[] { "0", "10", "-1" }, serializedValues);
        Assert.Equal(new[] { "Zero", "First", "Negative" }, ReadStrings(schema, "x-values"));
        Assert.Equal(new[] { "zero value", "first value", "negative value" }, ReadStrings(schema, "x-details"));
        Assert.DoesNotContain("Alias", ReadStrings(schema, "x-values"));
    }

    [Fact]
    public async Task Nullable_string_enum_parameter_uses_host_converter_contract()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddControllers()
            .AddApplicationPart(typeof(EnumMetadataTestController).Assembly)
            .ConfigureApplicationPartManager(manager => manager.FeatureProviders.Add(new EnumMetadataControllerFeatureProvider()))
            .AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(
                new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)));
        builder.Services.AddSwaggerGen(options =>
        {
            options.SwaggerDoc("v1", new OpenApiInfo { Title = "enum metadata", Version = "v1" });
            options.DocInclusionPredicate((_, description) => description.RelativePath.StartsWith("enum-metadata", StringComparison.Ordinal));
            options.UseInlineDefinitionsForEnums();
            options.ShowEnumMetadata();
        });

        await using var app = builder.Build();
        app.MapControllers();
        await app.StartAsync();
        var document = app.Services.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");
        var parameter = Assert.Single(document.Paths["/enum-metadata"].Operations[OperationType.Get].Parameters);

        Assert.Equal("mode", parameter.Name);
        Assert.Equal(new[] { "readOnly", "writeMode" }, parameter.Schema.Enum.Cast<OpenApiString>().Select(value => value.Value));
        Assert.Equal(new[] { "ReadOnly", "WriteMode" }, ReadStrings(parameter.Schema, "x-enumNames"));
        Assert.Equal(new[] { "read access", "write access" }, ReadStrings(parameter.Schema, "x-enumDescriptions"));
    }

    [Fact]
    public void Flags_metadata_includes_only_declared_values_and_keeps_combinations()
    {
        using var provider = CreateStandaloneProvider(options =>
        {
            options.UseInlineDefinitionsForEnums();
            options.ShowEnumMetadata();
        });

        var schema = GenerateSchema<AccessFlags>(provider);

        Assert.Equal(new[] { "0", "1", "2", "3" }, schema.Enum.Select(Serialize));
        Assert.Equal(new[] { "None", "Read", "Write", "ReadWrite" }, ReadStrings(schema, "x-enumNames"));
    }

    [Fact]
    public void Standalone_AddSwaggerGen_preserves_unsigned_large_enum_values()
    {
        using var provider = CreateStandaloneProvider(options => { options.UseInlineDefinitionsForEnums(); options.ShowEnumMetadata(); });
        var schema = GenerateSchema<UInt64Enum>(provider);
        Assert.Contains("18446744073709551615", schema.Enum.Select(Serialize));
    }

    [Fact]
    public void AddSwaggerEx_keeps_ulong_max_value_exact_with_enum_metadata()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddControllers().AddApplicationPart(typeof(EnumMetadataTestController).Assembly);
        services.AddSwaggerEx(options => options.AddSwaggerGenAction = generator =>
        {
            generator.UseInlineDefinitionsForEnums();
            generator.ShowEnumMetadata();
        });

        using var provider = services.BuildServiceProvider();
        var schema = GenerateSchema<UInt64Enum>(provider);

        Assert.Equal(ulong.MaxValue.ToString(CultureInfo.InvariantCulture), Serialize(Assert.Single(schema.Enum)));
        Assert.Equal(new[] { "Maximum" }, ReadStrings(schema, "x-enumNames"));
    }

    [Fact]
    public void Sdk_fixture_has_stable_names_and_values()
    {
        using var provider = CreateStandaloneProvider(options => { options.UseInlineDefinitionsForEnums(); options.ShowEnumMetadata(); });
        var schema = GenerateSchema<AliasedEnum>(provider);
        Assert.Equal(new[] { "Zero", "First", "Negative" }, ReadStrings(schema, "x-enumNames"));
        var output = Environment.GetEnvironmentVariable("BING_ENUM_SDK_FIXTURE");
        if (string.IsNullOrWhiteSpace(output)) return;
        var document = new OpenApiDocument
        {
            Info = new OpenApiInfo { Title = "Enum SDK smoke", Version = "v1" }, Paths = new OpenApiPaths(),
            Components = new OpenApiComponents { Schemas = new Dictionary<string, OpenApiSchema> { ["AliasedEnum"] = schema } }
        };
        using var text = new StringWriter(CultureInfo.InvariantCulture);
        document.SerializeAsV3(new OpenApiJsonWriter(text));
        Directory.CreateDirectory(Path.GetDirectoryName(output));
        File.WriteAllText(output, text.ToString());
    }

    [Fact]
    public void Invalid_extension_names_are_rejected()
    {
        var options = new SwaggerGenOptions();

        Assert.Throws<ArgumentException>(() => options.ShowEnumMetadata(metadata => metadata.EnumNamesExtensionName = "enumNames"));
        Assert.Throws<ArgumentException>(() => options.ShowEnumMetadata(metadata => metadata.EnumDescriptionsExtensionName = "x-enumNames"));
    }

    private static ServiceProvider CreateStandaloneProvider(Action<SwaggerGenOptions> configure)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSwaggerGen(configure);
        return services.BuildServiceProvider();
    }

    private static OpenApiSchema GenerateSchema<T>(IServiceProvider provider)
    {
        return provider.GetRequiredService<ISchemaGenerator>().GenerateSchema(typeof(T), new SchemaRepository());
    }

    private static string[] ReadStrings(OpenApiSchema schema, string extensionName)
    {
        return Assert.IsType<OpenApiArray>(schema.Extensions[extensionName])
            .Cast<OpenApiString>()
            .Select(value => value.Value)
            .ToArray();
    }

    private static string Serialize(IOpenApiAny value)
    {
        using var textWriter = new StringWriter(CultureInfo.InvariantCulture);
        var writer = new OpenApiJsonWriter(textWriter);
        ((IOpenApiExtension)value).Write(writer, OpenApiSpecVersion.OpenApi3_0);
        writer.Flush();
        return textWriter.ToString();
    }

    private enum AliasedEnum
    {
        [Description("negative value")]
        Negative = -1,
        [Description("first value")]
        First = 10,
        [Description("alias value")]
        Alias = 10,
        [Description("zero value")]
        Zero = 0
    }

    [Flags]
    private enum AccessFlags
    {
        None = 0,
        Read = 1,
        Write = 2,
        ReadWrite = Read | Write
    }

    private enum UInt64Enum : ulong
    {
        Maximum = ulong.MaxValue
    }
    private enum ByteValue : byte { Maximum = byte.MaxValue }
    private enum SByteValue : sbyte { Maximum = sbyte.MinValue }
    private enum ShortValue : short { Maximum = short.MinValue }
    private enum UShortValue : ushort { Maximum = ushort.MaxValue }
    private enum IntValue : int { Maximum = int.MinValue }
    private enum UIntValue : uint { Maximum = uint.MaxValue }
    private enum LongValue : long { Maximum = long.MinValue }
}

[ApiController]
[Route("enum-metadata")]
internal sealed class EnumMetadataTestController : ControllerBase
{
    [HttpGet]
    public IActionResult Get([FromQuery] StringMode? mode) => Ok(mode);
}

public enum StringMode
{
    [Description("read access")]
    ReadOnly,
    [Description("write access")]
    WriteMode
}

internal sealed class EnumMetadataControllerFeatureProvider : IApplicationFeatureProvider<ControllerFeature>
{
    public void PopulateFeature(IEnumerable<ApplicationPart> parts, ControllerFeature feature)
    {
        var controllerType = typeof(EnumMetadataTestController).GetTypeInfo();
        for (var index = feature.Controllers.Count - 1; index >= 0; index--)
        {
            if (feature.Controllers[index] != controllerType)
            {
                feature.Controllers.RemoveAt(index);
            }
        }

        if (!feature.Controllers.Contains(controllerType))
        {
            feature.Controllers.Add(controllerType);
        }
    }
}
