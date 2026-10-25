using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Xml.Linq;
using System.Xml.XPath;
using Bing.Swashbuckle;
using Bing.Swashbuckle.XmlComments;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.Swagger;
using Swashbuckle.AspNetCore.SwaggerGen;
using Xunit;

namespace Bing.Extensions.Swashbuckle.Tests;

public sealed class XmlCommentsTests
{
    [Fact]
    public void Registered_assembly_loads_its_adjacent_xml_file_with_standalone_AddSwaggerGen()
    {
        using var provider = CreateStandaloneProvider(options => options.IncludeXmlCommentsFromAssemblies(xml =>
        {
            xml.Assemblies.Add(typeof(SwaggerXmlCommentsOptions).Assembly);
            xml.ResolveInheritdoc = false;
        }));
        var description = GenerateSchemaDescription(provider, typeof(SwaggerXmlCommentsOptions));

        Assert.Equal("配置参与 Swagger XML 注释聚合的程序集和文件。", description);
    }

    [Fact]
    public void Explicit_files_merge_and_take_priority_over_each_other_and_adjacent_assembly_comments()
    {
        using var first = new TempXmlFile(
            Member(TypeId(typeof(SwaggerXmlCommentsOptions)), new XElement("summary", "显式首份说明")),
            Member(TypeId(typeof(XmlCommentsMergeModel)), new XElement("summary", "首份模型说明")));
        using var second = new TempXmlFile(
            Member(TypeId(typeof(SwaggerXmlCommentsOptions)), new XElement("summary", "显式次份说明")),
            Member(TypeId(typeof(XmlCommentsSecondMergeModel)), new XElement("summary", "次份模型说明")));
        using var provider = CreateStandaloneProvider(options => options.IncludeXmlCommentsFromAssemblies(xml =>
        {
            xml.Assemblies.Add(typeof(SwaggerXmlCommentsOptions).Assembly);
            xml.Assemblies.Add(typeof(XmlCommentsTests).Assembly);
            xml.XmlPaths.Add(first.Path);
            xml.XmlPaths.Add(second.Path);
            xml.IgnoreMissingFiles = true;
            xml.ResolveInheritdoc = false;
        }));

        Assert.Equal("显式首份说明", GenerateSchemaDescription(provider, typeof(SwaggerXmlCommentsOptions)));
        Assert.Equal("首份模型说明", GenerateSchemaDescription(provider, typeof(XmlCommentsMergeModel)));
        Assert.Equal("次份模型说明", GenerateSchemaDescription(provider, typeof(XmlCommentsSecondMergeModel)));
    }

    [Fact]
    public async Task Implicit_base_and_interface_and_explicit_cref_inherit_summaries_and_parameter_docs_by_position()
    {
        using var xml = new TempXmlFile(
            Member(MethodId(typeof(IXmlCommentsContract).GetMethod(nameof(IXmlCommentsContract.Get))),
                new XElement("summary", "接口方法说明"),
                new XElement("param", new XAttribute("name", "contractValue"), "接口参数说明")),
            Member(MethodId(typeof(XmlCommentsBaseController).GetMethod(nameof(XmlCommentsBaseController.Get))),
                new XElement("summary", "基类方法说明"),
                new XElement("param", new XAttribute("name", "sourceId"), "基类参数说明")),
            Member(MethodId(typeof(IXmlCommentsCrefSource).GetMethod(nameof(IXmlCommentsCrefSource.Find))),
                new XElement("summary", "cref 目标说明"),
                new XElement("param", new XAttribute("name", "crefValue"), "cref 参数说明")),
            Member(MethodId(typeof(XmlCommentsInterfaceController).GetMethod(nameof(XmlCommentsInterfaceController.Get))),
                new XElement("inheritdoc")),
            Member(MethodId(typeof(XmlCommentsDerivedController).GetMethod(nameof(XmlCommentsDerivedController.Get))),
                new XElement("inheritdoc")),
            Member(MethodId(typeof(XmlCommentsCrefController).GetMethod(nameof(XmlCommentsCrefController.Find))),
                new XElement("inheritdoc", new XAttribute("cref", MethodId(typeof(IXmlCommentsCrefSource).GetMethod(nameof(IXmlCommentsCrefSource.Find)))))));

        var document = await GenerateDocumentAsync(xml.Path);

        AssertOperation(document, "/xml-comments-interface", "接口方法说明", "implementationValue", "接口参数说明");
        AssertOperation(document, "/xml-comments-base", "基类方法说明", "currentId", "基类参数说明");
        AssertOperation(document, "/xml-comments-cref", "cref 目标说明", "currentValue", "cref 参数说明");
    }

    [Fact]
    public void Inherited_responses_are_merged_by_status_code()
    {
        var sourceId = MethodId(typeof(XmlCommentsResponseSource).GetMethod(nameof(XmlCommentsResponseSource.Get)));
        var destinationId = MethodId(typeof(XmlCommentsResponseDestination).GetMethod(nameof(XmlCommentsResponseDestination.Get)));
        using var xml = new TempXmlFile(
            Member(sourceId,
                new XElement("response", new XAttribute("code", "200"), "源 200"),
                new XElement("response", new XAttribute("code", "400"), "源 400")),
            Member(destinationId,
                new XElement("response", new XAttribute("code", "200"), "本地 200"),
                new XElement("inheritdoc", new XAttribute("cref", sourceId))));

        var document = CreateMergedDocument(xml.Path, includeTestAssembly: false);
        var navigator = document.CreateNavigator();

        Assert.Equal("本地 200", navigator.SelectSingleNode($"/doc/members/member[@name='{destinationId}']/response[@code='200']").Value);
        Assert.Equal("源 400", navigator.SelectSingleNode($"/doc/members/member[@name='{destinationId}']/response[@code='400']").Value);
    }

    [Fact]
    public void Explicit_cref_without_registered_assemblies_merges_parameters_by_xml_name()
    {
        var sourceId = MethodId(typeof(XmlCommentsParameterSource).GetMethod(nameof(XmlCommentsParameterSource.Get)));
        var destinationId = MethodId(typeof(XmlCommentsParameterDestination).GetMethod(nameof(XmlCommentsParameterDestination.Get)));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("param", new XAttribute("name", "x"), "源 x")),
            Member(destinationId,
                new XElement("param", new XAttribute("name", "y"), "本地 y"),
                new XElement("inheritdoc", new XAttribute("cref", sourceId))));

        var document = CreateMergedDocument(xml.Path, includeTestAssembly: false);
        var navigator = document.CreateNavigator();

        Assert.Equal("源 x", navigator.SelectSingleNode($"/doc/members/member[@name='{destinationId}']/param[@name='x']").Value);
        Assert.Equal("本地 y", navigator.SelectSingleNode($"/doc/members/member[@name='{destinationId}']/param[@name='y']").Value);
    }

    [Fact]
    public void Implicit_inheritdoc_maps_closed_generic_base_and_interface_members_to_open_xml_ids()
    {
        var interfaceMethod = typeof(IXmlGenericCommentsContract<>).GetMethod(nameof(IXmlGenericCommentsContract<string>.Get));
        var baseMethod = typeof(XmlCommentsGenericBase<>).GetMethod(nameof(XmlCommentsGenericBase<string>.GetFromBase));
        var interfaceImplementation = typeof(XmlCommentsGenericImplementation).GetMethod(nameof(XmlCommentsGenericImplementation.Get));
        var baseImplementation = typeof(XmlCommentsGenericImplementation).GetMethod(nameof(XmlCommentsGenericImplementation.GetFromBase));
        using var xml = new TempXmlFile(
            Member(MethodId(interfaceMethod),
                new XElement("summary", "泛型接口说明"),
                new XElement("param", new XAttribute("name", "contractValue"), "泛型接口参数")),
            Member(MethodId(baseMethod),
                new XElement("summary", "泛型基类说明"),
                new XElement("param", new XAttribute("name", "baseValue"), "泛型基类参数")),
            Member(MethodId(interfaceImplementation), new XElement("inheritdoc")),
            Member(MethodId(baseImplementation), new XElement("inheritdoc")));

        var document = CreateMergedDocument(xml.Path, includeTestAssembly: true);
        var navigator = document.CreateNavigator();

        Assert.Equal("泛型接口说明", navigator.SelectSingleNode($"/doc/members/member[@name='{MethodId(interfaceImplementation)}']/summary").Value);
        Assert.Equal("泛型接口参数", navigator.SelectSingleNode($"/doc/members/member[@name='{MethodId(interfaceImplementation)}']/param[@name='implementationValue']").Value);
        Assert.Equal("泛型基类说明", navigator.SelectSingleNode($"/doc/members/member[@name='{MethodId(baseImplementation)}']/summary").Value);
        Assert.Equal("泛型基类参数", navigator.SelectSingleNode($"/doc/members/member[@name='{MethodId(baseImplementation)}']/param[@name='currentBaseValue']").Value);
    }

    [Fact]
    public void Type_inheritdoc_uses_registered_base_type_documentation()
    {
        using var xml = new TempXmlFile(
            Member(TypeId(typeof(XmlCommentsBaseModel)), new XElement("summary", "基类模型说明")),
            Member(TypeId(typeof(XmlCommentsDerivedModel)), new XElement("inheritdoc")));
        using var provider = CreateStandaloneProvider(options => options.IncludeXmlCommentsFromAssemblies(configure =>
        {
            configure.Assemblies.Add(typeof(XmlCommentsDerivedModel).Assembly);
            configure.XmlPaths.Add(xml.Path);
            configure.IgnoreMissingFiles = true;
        }));

        Assert.Equal("基类模型说明", GenerateSchemaDescription(provider, typeof(XmlCommentsDerivedModel)));
    }

    [Fact]
    public void Missing_cref_target_reports_member_and_source_location()
    {
        using var xml = new TempXmlFile(
            Member(MethodId(typeof(XmlCommentsCrefController).GetMethod(nameof(XmlCommentsCrefController.Find))),
                new XElement("inheritdoc", new XAttribute("cref", "M:Missing.Target"))));
        var options = CreateOptions(xml.Path);

        var exception = Assert.Throws<InvalidOperationException>(() =>
            XmlCommentsDocumentBuilder.CreateXPathDocument(options.Snapshot()));

        Assert.Contains("M:Missing.Target", exception.Message);
        Assert.Contains(MethodId(typeof(XmlCommentsCrefController).GetMethod(nameof(XmlCommentsCrefController.Find))), exception.Message);
        Assert.Contains("line", exception.Message);
    }

    [Fact]
    public void Circular_cref_references_report_the_cycle_and_location()
    {
        var first = MethodId(typeof(XmlCommentsCrefController).GetMethod(nameof(XmlCommentsCrefController.Find)));
        var second = MethodId(typeof(XmlCommentsCrefController).GetMethod(nameof(XmlCommentsCrefController.FindById)));
        using var xml = new TempXmlFile(
            Member(first, new XElement("inheritdoc", new XAttribute("cref", second))),
            Member(second, new XElement("inheritdoc", new XAttribute("cref", first))));
        var options = CreateOptions(xml.Path);

        var exception = Assert.Throws<InvalidOperationException>(() =>
            XmlCommentsDocumentBuilder.CreateXPathDocument(options.Snapshot()));

        Assert.Contains("Circular inheritdoc", exception.Message);
        Assert.Contains(first, exception.Message);
        Assert.Contains(second, exception.Message);
        Assert.Contains("line", exception.Message);
    }

    [Theory]
    [InlineData("select")]
    [InlineData("path")]
    public void Unsupported_inheritdoc_selectors_fail_with_a_locatable_diagnostic(string attributeName)
    {
        using var xml = new TempXmlFile(
            Member(MethodId(typeof(XmlCommentsCrefController).GetMethod(nameof(XmlCommentsCrefController.Find))),
                new XElement("inheritdoc", new XAttribute(attributeName, "summary"))));
        var options = CreateOptions(xml.Path);

        var exception = Assert.Throws<InvalidOperationException>(() =>
            XmlCommentsDocumentBuilder.CreateXPathDocument(options.Snapshot()));

        Assert.Contains($"attribute '{attributeName}' is not supported", exception.Message);
        Assert.Contains("file", exception.Message);
        Assert.Contains("line", exception.Message);
    }

    [Fact]
    public void Nested_inheritdoc_fails_with_a_locatable_diagnostic()
    {
        using var xml = new TempXmlFile(
            Member(MethodId(typeof(XmlCommentsCrefController).GetMethod(nameof(XmlCommentsCrefController.Find))),
                new XElement("summary", new XElement("inheritdoc"))));
        var options = CreateOptions(xml.Path);

        var exception = Assert.Throws<InvalidOperationException>(() =>
            XmlCommentsDocumentBuilder.CreateXPathDocument(options.Snapshot()));

        Assert.Contains("Nested <inheritdoc>", exception.Message);
        Assert.Contains("line", exception.Message);
    }

    private static SwaggerXmlCommentsOptions CreateOptions(string path)
    {
        var options = new SwaggerXmlCommentsOptions();
        options.Assemblies.Add(typeof(XmlCommentsTests).Assembly);
        options.XmlPaths.Add(path);
        options.IgnoreMissingFiles = true;
        return options;
    }

    private static XPathDocument CreateMergedDocument(string path, bool includeTestAssembly)
    {
        var options = new SwaggerXmlCommentsOptions();
        if (includeTestAssembly)
            options.Assemblies.Add(typeof(XmlCommentsTests).Assembly);
        options.XmlPaths.Add(path);
        options.IgnoreMissingFiles = true;
        return XmlCommentsDocumentBuilder.CreateXPathDocument(options.Snapshot());
    }

    private static ServiceProvider CreateStandaloneProvider(Action<SwaggerGenOptions> configure)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSwaggerGen(configure);
        return services.BuildServiceProvider();
    }

    private static string GenerateSchemaDescription(IServiceProvider provider, Type type)
    {
        var repository = new SchemaRepository();
        var schema = provider.GetRequiredService<ISchemaGenerator>().GenerateSchema(type, repository);
        return schema.Reference == null ? schema.Description : repository.Schemas[schema.Reference.Id].Description;
    }

    private static async Task<OpenApiDocument> GenerateDocumentAsync(string xmlPath)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddControllers().AddApplicationPart(typeof(XmlCommentsTests).Assembly);
        builder.Services.AddSwaggerGen(options =>
        {
            options.SwaggerDoc("v1", new OpenApiInfo { Title = "XML comments", Version = "v1" });
            options.DocInclusionPredicate((_, description) => description.RelativePath.StartsWith("xml-comments-", StringComparison.Ordinal));
            options.IncludeXmlCommentsFromAssemblies(xml =>
            {
                xml.Assemblies.Add(typeof(XmlCommentsTests).Assembly);
                xml.XmlPaths.Add(xmlPath);
                xml.IgnoreMissingFiles = true;
            });
        });

        await using var app = builder.Build();
        app.MapControllers();
        await app.StartAsync();
        return app.Services.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");
    }

    private static void AssertOperation(OpenApiDocument document, string path, string summary, string parameterName, string parameterDescription)
    {
        var operation = Assert.Single(document.Paths[path].Operations).Value;
        Assert.Equal(summary, operation.Summary);
        var parameter = Assert.Single(operation.Parameters);
        Assert.Equal(parameterName, parameter.Name);
        Assert.Equal(parameterDescription, parameter.Description);
    }

    private static XElement Member(string name, params object[] content) =>
        new("member", new XAttribute("name", name), content);

    private static string TypeId(Type type) => XmlCommentsNodeNameHelper.GetMemberNameForType(type);

    private static string MethodId(MethodInfo method) => XmlCommentsNodeNameHelper.GetMemberNameForMethod(method);

    private sealed class TempXmlFile : IDisposable
    {
        private readonly string _directory;

        public TempXmlFile(params XElement[] members)
        {
            _directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Bing.Swashbuckle.XmlComments", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_directory);
            Path = System.IO.Path.Combine(_directory, "comments.xml");
            new XDocument(
                new XElement("doc",
                    new XElement("assembly", new XElement("name", "XmlCommentsTests")),
                    new XElement("members", members))).Save(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            if (Directory.Exists(_directory))
                Directory.Delete(_directory, true);
        }
    }
}

public sealed class XmlCommentsMergeModel
{
    public string Value { get; set; }
}

public sealed class XmlCommentsSecondMergeModel
{
    public string Value { get; set; }
}

public class XmlCommentsBaseModel
{
    public string BaseValue { get; set; }
}

public sealed class XmlCommentsDerivedModel : XmlCommentsBaseModel
{
    public string DerivedValue { get; set; }
}

public interface IXmlCommentsContract
{
    string Get(string contractValue);
}

public sealed class XmlCommentsResponseSource
{
    public string Get() => string.Empty;
}

public sealed class XmlCommentsResponseDestination
{
    public string Get() => string.Empty;
}

public sealed class XmlCommentsParameterSource
{
    public string Get(string x) => x;
}

public sealed class XmlCommentsParameterDestination
{
    public string Get(string y) => y;
}

public interface IXmlGenericCommentsContract<T>
{
    string Get(T contractValue);
}

public class XmlCommentsGenericBase<T>
{
    public virtual string GetFromBase(T baseValue) => baseValue?.ToString();
}

public sealed class XmlCommentsGenericImplementation : XmlCommentsGenericBase<string>, IXmlGenericCommentsContract<string>
{
    public string Get(string implementationValue) => implementationValue;

    public override string GetFromBase(string currentBaseValue) => currentBaseValue;
}

[ApiController]
[Route("xml-comments-interface")]
public sealed class XmlCommentsInterfaceController : ControllerBase, IXmlCommentsContract
{
    [HttpGet]
    public string Get(string implementationValue) => implementationValue;
}

public abstract class XmlCommentsBaseController : ControllerBase
{
    [HttpGet]
    public virtual string Get(int sourceId) => sourceId.ToString();
}

[ApiController]
[Route("xml-comments-base")]
public sealed class XmlCommentsDerivedController : XmlCommentsBaseController
{
    public override string Get(int currentId) => currentId.ToString();
}

public interface IXmlCommentsCrefSource
{
    string Find(string crefValue);
}

[ApiController]
[Route("xml-comments-cref")]
public sealed class XmlCommentsCrefController : ControllerBase
{
    [HttpGet]
    public string Find(string currentValue) => currentValue;

    [HttpGet("by-id")]
    public string FindById(int id) => id.ToString();
}
