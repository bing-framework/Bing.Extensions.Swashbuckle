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

public sealed partial class XmlCommentsTests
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
    [InlineData("path")]
    [InlineData("select")]
    public void Selector_member_filters_by_source_name_and_preserves_local_docs(string attributeName)
    {
        var sourceId = MethodId(typeof(XmlCommentsParameterSource).GetMethod(nameof(XmlCommentsParameterSource.Get)));
        var destinationId = MethodId(typeof(XmlCommentsParameterDestination).GetMethod(nameof(XmlCommentsParameterDestination.Get)));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", "源摘要"),
                new XElement("param", new XAttribute("name", "x"), "源参数 ", new XElement("paramref", new XAttribute("name", "x"))),
                new XElement("returns", "未选择"),
                new XElement("response", new XAttribute("code", "200"), "成功"),
                new XElement("response", new XAttribute("code", "400"), "失败")),
            Member(destinationId, new XElement("summary", "本地摘要"),
                new XElement("inheritdoc", new XAttribute("cref", sourceId), new XAttribute(attributeName,
                    "/param[@name='x'] | response[@code=\"200\"] | param[@name='x'] | summary"))));

        var document = CreateMergedDocument(xml.Path, includeTestAssembly: true);
        var destination = ReadMember(document, destinationId);

        Assert.Equal("本地摘要", destination.Element("summary").Value);
        var parameter = Assert.Single(destination.Elements("param"));
        Assert.Equal("y", (string)parameter.Attribute("name"));
        Assert.Equal("y", (string)parameter.Element("paramref").Attribute("name"));
        var response = Assert.Single(destination.Elements("response"));
        Assert.Equal("200", (string)response.Attribute("code"));
        Assert.Null(destination.Element("returns"));
        Assert.Equal("x", (string)ReadMember(document, sourceId).Element("param").Attribute("name"));
    }

    [Theory]
    [InlineData("path")]
    [InlineData("select")]
    public void Selector_nested_selects_direct_elements_once_in_source_order(string attributeName)
    {
        var sourceId = MethodId(typeof(XmlCommentsParameterSource).GetMethod(nameof(XmlCommentsParameterSource.Get)));
        var destinationId = MethodId(typeof(XmlCommentsParameterDestination).GetMethod(nameof(XmlCommentsParameterDestination.Get)));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", "排除文本",
                new XElement("c", "第一项"),
                new XElement("para", new XAttribute("id", "a|b"), "第二项 ", new XElement("paramref", new XAttribute("name", "x"))),
                new XElement("para", new XAttribute("id", "other"), "排除"))),
            Member(destinationId, new XElement("summary", "本地前 ",
                new XElement("inheritdoc", new XAttribute("cref", sourceId),
                    new XAttribute(attributeName, "para[@id='a|b'] | c | para[@id='a|b']")), " 本地后")));

        var document = CreateMergedDocument(xml.Path, includeTestAssembly: true);
        var destination = ReadMember(document, destinationId).Element("summary");

        Assert.Equal(new[] { "c", "para" }, destination.Elements().Select(element => element.Name.LocalName));
        Assert.Equal("本地前 第一项第二项  本地后", destination.Value);
        Assert.Equal("y", (string)destination.Element("para").Element("paramref").Attribute("name"));
        Assert.Equal("x", (string)ReadMember(document, sourceId).Descendants("paramref").Single().Attribute("name"));
    }

    [Theory]
    [InlineData("path", "node()")]
    [InlineData("select", "node()")]
    [InlineData("path", "/param[@name='x']/node()")]
    [InlineData("select", "/param[@name='x']/node()")]
    public void Selector_nested_node_content_maps_parameters_and_preserves_markup(string attributeName, string selector)
    {
        var sourceId = MethodId(typeof(XmlCommentsParameterSource).GetMethod(nameof(XmlCommentsParameterSource.Get)));
        var destinationId = MethodId(typeof(XmlCommentsParameterDestination).GetMethod(nameof(XmlCommentsParameterDestination.Get)));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("param", new XAttribute("name", "x"), "源 ",
                new XElement("paramref", new XAttribute("name", "x")))),
            Member(destinationId, new XElement("param", new XAttribute("name", "y"), "前 ",
                new XElement("inheritdoc", new XAttribute("cref", sourceId), new XAttribute(attributeName, selector)), " 后")));

        var parameter = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: true), destinationId).Element("param");

        Assert.Equal("前 源  后", parameter.Value);
        Assert.Equal("y", (string)parameter.Element("paramref").Attribute("name"));
    }

    [Theory]
    [InlineData("path")]
    [InlineData("select")]
    public void Selector_nested_rooted_path_can_read_a_different_source_section(string attributeName)
    {
        const string sourceId = "M:XmlOnly.Source";
        const string destinationId = "M:XmlOnly.Destination";
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", "不选择"), new XElement("remarks", "备注 ", new XElement("c", "代码"))),
            Member(destinationId, new XElement("summary", "前 ",
                new XElement("inheritdoc", new XAttribute("cref", sourceId), new XAttribute(attributeName, "/remarks/node()")), " 后")));

        var summary = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: false), destinationId).Element("summary");

        Assert.Equal("前 备注 代码 后", summary.Value);
        Assert.Equal("代码", summary.Element("c").Value);
    }

    [Fact]
    public void Selector_empty_results_remove_the_placeholder_without_inheriting_unselected_content()
    {
        const string sourceId = "M:XmlOnly.Source";
        const string destinationId = "M:XmlOnly.Destination";
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("para", "未选择"))),
            Member(destinationId, new XElement("summary", "前",
                    new XElement("inheritdoc", new XAttribute("cref", sourceId), new XAttribute("path", "c")), "后"),
                new XElement("remarks", "前",
                    new XElement("inheritdoc", new XAttribute("cref", sourceId), new XAttribute("path", "/returns/node()")), "后"),
                new XElement("inheritdoc", new XAttribute("cref", sourceId), new XAttribute("path", "returns"))));

        var destination = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: false), destinationId);

        Assert.Equal("前后", destination.Element("summary").Value);
        Assert.Equal("前后", destination.Element("remarks").Value);
        Assert.Null(destination.Element("returns"));
        Assert.Empty(destination.Descendants("inheritdoc"));
    }

    [Fact]
    public void Selector_unprefixed_names_do_not_match_namespaced_elements_or_attributes()
    {
        const string sourceId = "M:XmlOnly.Source";
        const string destinationId = "M:XmlOnly.Destination";
        XNamespace other = "urn:other";
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement(other + "para", new XAttribute("id", "pick"), "命名空间节点"),
                new XElement("para", new XAttribute(other + "id", "pick"), "命名空间属性"),
                new XElement("para", new XAttribute("id", "pick"), "匹配"))),
            Member(destinationId, new XElement("summary",
                new XElement("inheritdoc", new XAttribute("cref", sourceId), new XAttribute("path", "para[@id='pick']")))));

        var summary = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: false), destinationId).Element("summary");

        Assert.Equal("匹配", Assert.Single(summary.Elements()).Value);
    }

    [Theory]
    [InlineData("path", "TFirst", "第一项")]
    [InlineData("path", "TSecond", "第二项")]
    [InlineData("select", "TFirst", "第一项")]
    [InlineData("select", "TSecond", "第二项")]
    public void Selector_member_typeparameter_ambiguity_counts_only_selected_source_sections(
        string attributeName, string sourceParameter, string expected)
    {
        var sourceId = TypeId(typeof(XmlGenericInheritanceBase<,>));
        var destinationId = TypeId(typeof(XmlGenericAmbiguous<>));
        using var xml = new TempXmlFile(
            Member(sourceId,
                new XElement("typeparam", new XAttribute("name", "TFirst"), "第一项"),
                new XElement("typeparam", new XAttribute("name", "TSecond"), "第二项")),
            Member(destinationId, new XElement("inheritdoc", new XAttribute("cref", sourceId),
                new XAttribute(attributeName, $"typeparam[@name='{sourceParameter}']"))));

        var parameter = Assert.Single(ReadMember(CreateMergedDocument(xml.Path, true), destinationId).Elements("typeparam"));

        Assert.Equal("TLeft", (string)parameter.Attribute("name"));
        Assert.Equal(expected, parameter.Value);
    }

    [Fact]
    public void Unselected_member_typeparameter_ambiguity_still_requires_a_diagnostic()
    {
        var sourceId = TypeId(typeof(XmlGenericInheritanceBase<,>));
        var destinationId = TypeId(typeof(XmlGenericAmbiguous<>));
        using var xml = new TempXmlFile(
            Member(sourceId,
                new XElement("typeparam", new XAttribute("name", "TFirst"), "第一项"),
                new XElement("typeparam", new XAttribute("name", "TSecond"), "第二项")),
            Member(destinationId, Inheritdoc(sourceId)));

        var exception = Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(xml.Path, true));

        Assert.Contains("found 2 matching source sections", exception.Message);
        Assert.Contains(destinationId, exception.Message);
    }

    [Theory]
    [InlineData("path")]
    [InlineData("select")]
    public void Selector_member_typeparameter_ambiguity_remains_when_multiple_sections_are_selected(string attributeName)
    {
        var sourceId = TypeId(typeof(XmlGenericInheritanceBase<,>));
        var destinationId = TypeId(typeof(XmlGenericAmbiguous<>));
        using var xml = new TempXmlFile(
            Member(sourceId,
                new XElement("typeparam", new XAttribute("name", "TFirst"), "第一项"),
                new XElement("typeparam", new XAttribute("name", "TSecond"), "第二项")),
            Member(destinationId, new XElement("inheritdoc", new XAttribute("cref", sourceId),
                new XAttribute(attributeName, "typeparam[@name='TFirst'] | typeparam[@name='TSecond']"))));

        var exception = Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(xml.Path, true));

        Assert.Contains("found 2 matching source sections", exception.Message);
        Assert.Contains(destinationId, exception.Message);
    }

    [Theory]
    [InlineData("path", "c", false)]
    [InlineData("path", "c", true)]
    [InlineData("path", "node()", false)]
    [InlineData("path", "node()", true)]
    [InlineData("select", "c", false)]
    [InlineData("select", "c", true)]
    [InlineData("select", "node()", false)]
    [InlineData("select", "node()", true)]
    public void Selector_nested_corresponding_section_does_not_match_another_namespace(
        string attributeName, string selector, bool includeMatchingSection)
    {
        const string sourceId = "M:XmlOnly.Source";
        const string destinationId = "M:XmlOnly.Destination";
        XNamespace other = "urn:other";
        using var xml = new TempXmlFile(
            Member(sourceId,
                new XElement(other + "summary", new XElement("c", "不匹配")),
                includeMatchingSection ? new XElement("summary", new XElement("c", "匹配")) : null),
            Member(destinationId, new XElement("summary", new XElement("inheritdoc",
                new XAttribute("cref", sourceId), new XAttribute(attributeName, selector)))));

        if (!includeMatchingSection)
        {
            var exception = Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(xml.Path, false));
            Assert.Contains("found 0", exception.Message);
            Assert.Contains(destinationId, exception.Message);
            Assert.Contains("line", exception.Message);
            return;
        }

        var summary = ReadMember(CreateMergedDocument(xml.Path, false), destinationId).Element("summary");
        Assert.Equal("匹配", Assert.Single(summary.Elements()).Value);
    }

    [Fact]
    public void Selector_nested_corresponding_section_uses_the_destination_qualified_name()
    {
        const string sourceId = "M:XmlOnly.Source";
        const string destinationId = "M:XmlOnly.Destination";
        XNamespace other = "urn:other";
        using var xml = new TempXmlFile(
            Member(sourceId,
                new XElement("summary", new XElement("c", "不匹配")),
                new XElement(other + "summary", new XAttribute(XNamespace.Xmlns + "other", other.NamespaceName), new XElement("c", "匹配"))),
            Member(destinationId, new XElement(other + "summary", new XAttribute(XNamespace.Xmlns + "other", other.NamespaceName), new XElement("inheritdoc",
                new XAttribute("cref", sourceId), new XAttribute("path", "c")))));

        var summary = ReadMember(CreateMergedDocument(xml.Path, false), destinationId).Element(other + "summary");

        Assert.Equal("匹配", Assert.Single(summary.Elements()).Value);
    }

    [Theory]
    [InlineData("path", false)]
    [InlineData("path", true)]
    [InlineData("select", false)]
    [InlineData("select", true)]
    public void Selector_member_local_overrides_require_the_same_namespace(string attributeName, bool includeReflection)
    {
        var sourceId = includeReflection
            ? MethodId(typeof(XmlCommentsParameterSource).GetMethod(nameof(XmlCommentsParameterSource.Get)))
            : "M:XmlOnly.Source";
        var destinationId = includeReflection
            ? MethodId(typeof(XmlCommentsParameterDestination).GetMethod(nameof(XmlCommentsParameterDestination.Get)))
            : "M:XmlOnly.Destination";
        var localParameterName = includeReflection ? "y" : "x";
        XNamespace other = "urn:other";
        using var xml = new TempXmlFile(
            Member(sourceId,
                new XElement("summary", "标准摘要"),
                new XElement("param", new XAttribute("name", "x"), "标准参数"),
                new XElement("response", new XAttribute("code", "200"), "标准响应")),
            Member(destinationId,
                new XElement(other + "summary", "扩展摘要"),
                new XElement(other + "param", new XAttribute("name", localParameterName), "扩展参数"),
                new XElement(other + "response", new XAttribute("code", "200"), "扩展响应"),
                new XElement("inheritdoc", new XAttribute("cref", sourceId),
                    new XAttribute(attributeName, "summary | param | response"))));

        var destination = ReadMember(CreateMergedDocument(xml.Path, includeReflection), destinationId);

        Assert.Equal("标准摘要", destination.Element("summary").Value);
        Assert.Equal("标准参数", destination.Element("param").Value);
        Assert.Equal(localParameterName, (string)destination.Element("param").Attribute("name"));
        Assert.Equal("标准响应", destination.Element("response").Value);
        Assert.Equal("扩展摘要", destination.Element(other + "summary").Value);
        Assert.Equal("扩展参数", destination.Element(other + "param").Value);
        Assert.Equal("扩展响应", destination.Element(other + "response").Value);
    }

    [Theory]
    [InlineData("path")]
    [InlineData("select")]
    public void Selector_member_typeparameter_local_override_requires_the_same_namespace(string attributeName)
    {
        var sourceId = TypeId(typeof(XmlGenericInheritanceBase<,>));
        var destinationId = TypeId(typeof(XmlGenericAmbiguous<>));
        XNamespace other = "urn:other";
        using var xml = new TempXmlFile(
            Member(sourceId,
                new XElement("typeparam", new XAttribute("name", "TFirst"), "标准类型参数"),
                new XElement("typeparam", new XAttribute("name", "TSecond"), "未选择")),
            Member(destinationId,
                new XElement(other + "typeparam", new XAttribute("name", "TLeft"), "扩展类型参数"),
                new XElement("inheritdoc", new XAttribute("cref", sourceId),
                    new XAttribute(attributeName, "typeparam[@name='TFirst']"))));

        var destination = ReadMember(CreateMergedDocument(xml.Path, true), destinationId);

        Assert.Equal("标准类型参数", destination.Element("typeparam").Value);
        Assert.Equal("TLeft", (string)destination.Element("typeparam").Attribute("name"));
        Assert.Equal("扩展类型参数", destination.Element(other + "typeparam").Value);
    }

    [Theory]
    [InlineData("path", false)]
    [InlineData("path", true)]
    [InlineData("select", false)]
    [InlineData("select", true)]
    public void Selector_attribute_predicates_do_not_match_namespace_declarations(string attributeName, bool nested)
    {
        const string sourceId = "M:XmlOnly.Source";
        const string wrongId = "M:XmlOnly.Wrong";
        const string allowedId = "M:XmlOnly.Allowed";
        var selected = new XElement(nested ? "c" : "summary",
            new XAttribute("xmlns", ""), new XAttribute("id", ""), "普通属性");
        XElement Placeholder(string predicate) => new("inheritdoc", new XAttribute("cref", sourceId),
            new XAttribute(attributeName, $"{(nested ? "c" : "summary")}[@{predicate}='']"));
        using var xml = new TempXmlFile(
            Member(sourceId, nested ? new XElement("summary", selected) : selected),
            Member(wrongId, nested ? new XElement("summary", Placeholder("xmlns")) : Placeholder("xmlns")),
            Member(allowedId, nested ? new XElement("summary", Placeholder("id")) : Placeholder("id")));

        var document = CreateMergedDocument(xml.Path, false);
        var wrong = ReadMember(document, wrongId);
        var allowed = ReadMember(document, allowedId);

        if (nested)
        {
            Assert.Empty(wrong.Element("summary").Elements());
            Assert.Equal("普通属性", allowed.Element("summary").Element("c").Value);
        }
        else
        {
            Assert.Null(wrong.Element("summary"));
            Assert.Equal("普通属性", allowed.Element("summary").Value);
        }
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("//summary", false)]
    [InlineData("summary/para", false)]
    [InlineData("summary/node()", false)]
    [InlineData("param[1]", false)]
    [InlineData("param[@name=concat('x','y')]", false)]
    [InlineData("p:summary", false)]
    [InlineData("summary |", false)]
    [InlineData("/summary", true)]
    [InlineData("node() | c", true)]
    [InlineData("/summary/node() | c", true)]
    [InlineData("para[1]", true)]
    public void Selector_unsupported_expressions_fail_before_resolving_targets(string selector, bool nested)
    {
        var marker = new XElement("inheritdoc", new XAttribute("cref", "M:Missing.Target"), new XAttribute("path", selector));
        using var xml = new TempXmlFile(Member("M:XmlOnly.Destination", nested ? new XElement("summary", marker) : marker));

        var exception = Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(xml.Path, includeTestAssembly: false));

        Assert.Contains("selector 'path'", exception.Message);
        Assert.DoesNotContain("was not found", exception.Message);
        Assert.Contains("M:XmlOnly.Destination", exception.Message);
        Assert.Contains("line", exception.Message);
    }

    [Fact]
    public void Selector_rejects_both_attributes_and_resource_overflow()
    {
        using var both = new TempXmlFile(Member("M:XmlOnly.Destination", new XElement("inheritdoc",
            new XAttribute("path", "summary"), new XAttribute("select", "summary"))));
        using var tooLong = new TempXmlFile(Member("M:XmlOnly.Destination", new XElement("inheritdoc", new XAttribute("path", new string('a', 1025)))));
        using var tooMany = new TempXmlFile(Member("M:XmlOnly.Destination", new XElement("inheritdoc", new XAttribute("path", string.Join("|", Enumerable.Repeat("summary", 17))))));

        Assert.Contains("path", Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(both.Path, false)).Message);
        Assert.Contains("selector", Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(tooLong.Path, false)).Message);
        Assert.Contains("selector", Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(tooMany.Path, false)).Message);
    }

    [Fact]
    public void Selector_nested_rooted_content_rejects_ambiguous_source_sections()
    {
        const string sourceId = "M:XmlOnly.Source";
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("remarks", "一"), new XElement("remarks", "二")),
            Member("M:XmlOnly.Destination", new XElement("summary", new XElement("inheritdoc",
                new XAttribute("cref", sourceId), new XAttribute("path", "/remarks/node()")))));

        var exception = Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(xml.Path, false));

        Assert.Contains("found 2", exception.Message);
        Assert.Contains(sourceId, exception.Message);
        Assert.Contains("line", exception.Message);
    }

    [Fact]
    public void Selector_nested_selected_nodes_share_the_existing_expansion_budget()
    {
        const string sourceId = "M:XmlOnly.Source";
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("para", new string('a', 2000100)),
                new XElement("para", new string('b', 2000100)))),
            Member("M:XmlOnly.Destination", new XElement("summary", new XElement("inheritdoc",
                new XAttribute("cref", sourceId), new XAttribute("path", "para")))));

        var exception = Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(xml.Path, false));

        Assert.Contains("inheritdoc expansion", exception.Message);
        Assert.Contains("character", exception.Message);
        Assert.Contains("line", exception.Message);
    }

    [Fact]
    public async Task Selector_implicit_member_selection_reaches_swagger_output()
    {
        var sourceId = MethodId(typeof(IXmlCommentsContract).GetMethod(nameof(IXmlCommentsContract.Get)));
        var destinationId = MethodId(typeof(XmlCommentsInterfaceController).GetMethod(nameof(XmlCommentsInterfaceController.Get)));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", "已选择摘要"),
                new XElement("param", new XAttribute("name", "contractValue"), "已选择参数"),
                new XElement("remarks", "未选择备注")),
            Member(destinationId, new XElement("inheritdoc", new XAttribute("path", "summary | param"))));

        var document = await GenerateDocumentAsync(xml.Path);

        AssertOperation(document, "/xml-comments-interface", "已选择摘要", "implementationValue", "已选择参数");
        Assert.True(string.IsNullOrEmpty(document.Paths["/xml-comments-interface"].Operations[OperationType.Get].Description));
    }

    [Fact]
    public void Selector_cycle_detection_is_not_bypassed_by_filtering()
    {
        const string first = "M:XmlOnly.First";
        const string second = "M:XmlOnly.Second";
        using var xml = new TempXmlFile(
            Member(first, new XElement("inheritdoc", new XAttribute("cref", second), new XAttribute("path", "summary"))),
            Member(second, new XElement("summary", new XElement("inheritdoc", new XAttribute("cref", first), new XAttribute("select", "node()")))));

        var exception = Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(xml.Path, false));

        Assert.Contains("Circular inheritdoc", exception.Message);
        Assert.Contains(first, exception.Message);
        Assert.Contains(second, exception.Message);
    }

    [Fact]
    public void Selector_is_not_parsed_when_inheritdoc_resolution_is_disabled()
    {
        using var xml = new TempXmlFile(Member("M:XmlOnly.Destination", new XElement("inheritdoc",
            new XAttribute("cref", "M:Missing.Target"), new XAttribute("path", "//unsupported"))));
        var options = CreateOptions(xml.Path);
        options.ResolveInheritdoc = false;

        var document = XmlCommentsDocumentBuilder.CreateXPathDocument(options.Snapshot());

        Assert.Equal("//unsupported", (string)ReadMember(document, "M:XmlOnly.Destination").Element("inheritdoc").Attribute("path"));
    }

    [Theory]
    [InlineData("select")]
    [InlineData("path")]
    public void Unsupported_inheritdoc_selectors_fail_with_a_locatable_diagnostic(string attributeName)
    {
        using var xml = new TempXmlFile(
            Member(MethodId(typeof(XmlCommentsCrefController).GetMethod(nameof(XmlCommentsCrefController.Find))),
                new XElement("inheritdoc", new XAttribute(attributeName, "//summary"))));
        var options = CreateOptions(xml.Path);

        var exception = Assert.Throws<InvalidOperationException>(() =>
            XmlCommentsDocumentBuilder.CreateXPathDocument(options.Snapshot()));

        Assert.Contains($"selector '{attributeName}'", exception.Message);
        Assert.Contains("file", exception.Message);
        Assert.Contains("line", exception.Message);
    }

    [Theory]
    [InlineData("exception", false)]
    [InlineData("response", false)]
    [InlineData("summary", true)]
    [InlineData("param", true)]
    [InlineData("returns", true)]
    [InlineData("remarks", true)]
    [InlineData("value", true)]
    [InlineData("example", true)]
    [InlineData("typeparam", true)]
    public void Unsupported_nested_inheritdoc_locations_fail_with_a_locatable_diagnostic(string section, bool deeper)
    {
        var placeholder = new XElement("inheritdoc");
        var content = new XElement(section, deeper ? new XElement("para", placeholder) : placeholder);
        using var xml = new TempXmlFile(
            Member(MethodId(typeof(XmlCommentsCrefController).GetMethod(nameof(XmlCommentsCrefController.Find))),
                content));
        var options = CreateOptions(xml.Path);

        var exception = Assert.Throws<InvalidOperationException>(() =>
            XmlCommentsDocumentBuilder.CreateXPathDocument(options.Snapshot()));

        Assert.Contains("Nested <inheritdoc>", exception.Message);
        Assert.Contains("line", exception.Message);
    }

    [Theory]
    [InlineData("remarks")]
    [InlineData("value")]
    [InlineData("example")]
    public void Additional_nested_sections_preserve_local_text_and_source_markup(string section)
    {
        const string sourceId = "M:XmlOnly.Source";
        const string destinationId = "M:XmlOnly.Destination";
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement(section, "源说明 ", new XElement("c", "源代码"))),
            Member(destinationId, new XElement(section, "本地前 ", Inheritdoc(sourceId), " 本地后")));

        var document = CreateMergedDocument(xml.Path, includeTestAssembly: false);
        var destination = ReadMember(document, destinationId).Element(section);
        var source = ReadMember(document, sourceId).Element(section);

        Assert.Equal("本地前 源说明 源代码 本地后", destination.Value);
        Assert.Equal("源代码", destination.Element("c").Value);
        Assert.Equal("源说明 源代码", source.Value);
        Assert.Empty(destination.Descendants("inheritdoc"));
    }

    [Theory]
    [InlineData("remarks", 0)]
    [InlineData("remarks", 2)]
    [InlineData("value", 0)]
    [InlineData("value", 2)]
    [InlineData("example", 0)]
    [InlineData("example", 2)]
    [InlineData("typeparam", 0)]
    [InlineData("typeparam", 2)]
    public void Additional_nested_sections_require_one_matching_source_with_a_location(string section, int count)
    {
        const string sourceId = "M:XmlOnly.Source";
        const string destinationId = "M:XmlOnly.Destination";
        var sourceSections = Enumerable.Range(0, count).Select(_ => new XElement(section,
            section == "typeparam" ? new XAttribute("name", "T") : null, "源说明"));
        using var xml = new TempXmlFile(
            Member(sourceId, sourceSections),
            Member(destinationId, new XElement(section,
                section == "typeparam" ? new XAttribute("name", "T") : null, Inheritdoc(sourceId))));

        var exception = Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(xml.Path, includeTestAssembly: false));

        Assert.Contains("<" + section + ">", exception.Message);
        Assert.Contains("found " + count, exception.Message);
        Assert.Contains(sourceId, exception.Message);
        Assert.Contains(destinationId, exception.Message);
        Assert.Contains("file", exception.Message);
        Assert.Contains("line", exception.Message);
    }

    [Theory]
    [InlineData("remarks", "path")]
    [InlineData("value", "select")]
    [InlineData("example", "path")]
    [InlineData("typeparam", "select")]
    public void Additional_nested_sections_reject_unsupported_selectors(string section, string attribute)
    {
        using var xml = new TempXmlFile(Member("M:XmlOnly.Destination", new XElement(section,
            section == "typeparam" ? new XAttribute("name", "T") : null,
            new XElement("inheritdoc", new XAttribute(attribute, "//summary")))));

        var exception = Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(xml.Path, includeTestAssembly: false));

        Assert.Contains($"selector '{attribute}'", exception.Message);
        Assert.Contains("line", exception.Message);
    }

    [Theory]
    [InlineData("remarks")]
    [InlineData("value")]
    [InlineData("example")]
    [InlineData("typeparam")]
    public void Additional_nested_sections_are_preserved_when_inheritance_is_disabled(string section)
    {
        const string destinationId = "M:XmlOnly.Destination";
        using var xml = new TempXmlFile(Member(destinationId, new XElement(section,
            section == "typeparam" ? new XAttribute("name", "T") : null, Inheritdoc("M:Missing.Target"))));
        var options = CreateOptions(xml.Path);
        options.ResolveInheritdoc = false;

        var destination = ReadMember(XmlCommentsDocumentBuilder.CreateXPathDocument(options.Snapshot()), destinationId);

        Assert.Equal("M:Missing.Target", (string)destination.Element(section).Element("inheritdoc").Attribute("cref"));
    }

    [Fact]
    public async Task Additional_nested_remarks_appear_in_generated_swagger_operation_description()
    {
        var sourceId = MethodId(typeof(IXmlCommentsCrefSource).GetMethod(nameof(IXmlCommentsCrefSource.Find)));
        var destinationId = MethodId(typeof(XmlCommentsCrefController).GetMethod(nameof(XmlCommentsCrefController.Find)));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("remarks", "源描述")),
            Member(destinationId, new XElement("remarks", "本地前 ", Inheritdoc(sourceId), " 本地后")));

        var document = await GenerateDocumentAsync(xml.Path);
        var operation = Assert.Single(document.Paths["/xml-comments-cref"].Operations).Value;

        Assert.Equal("本地前 源描述 本地后", operation.Description);
    }

    [Fact]
    public void Additional_nested_property_example_is_consumed_by_the_swagger_schema_generator()
    {
        const string sourceId = "P:XmlOnly.Examples.Value";
        var destinationId = XmlCommentsNodeNameHelper.GetMemberNameForFieldOrProperty(typeof(XmlCommentsMergeModel).GetProperty(nameof(XmlCommentsMergeModel.Value)));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("example", "示例")),
            Member(destinationId, new XElement("example", "前", Inheritdoc(sourceId), "后")));
        using var provider = CreateStandaloneProvider(options => options.IncludeXmlCommentsFromAssemblies(configuration =>
        {
            configuration.Assemblies.Add(typeof(XmlCommentsTests).Assembly);
            configuration.XmlPaths.Add(xml.Path);
            configuration.IgnoreMissingFiles = true;
        }));
        var repository = new SchemaRepository();
        var schema = provider.GetRequiredService<ISchemaGenerator>().GenerateSchema(typeof(XmlCommentsMergeModel), repository);
        var model = schema.Reference == null ? schema : repository.Schemas[schema.Reference.Id];

        var example = Assert.IsType<Microsoft.OpenApi.Any.OpenApiString>(model.Properties["value"].Example);
        Assert.Equal("前示例后", example.Value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Additional_generic_method_inheritdoc_maps_type_parameters_and_references_once(bool memberLevel)
    {
        var sourceId = MethodId(typeof(XmlGenericMethodSource).GetMethod(nameof(XmlGenericMethodSource.Get)));
        var destinationId = MethodId(typeof(XmlGenericMethodDestination).GetMethod(nameof(XmlGenericMethodDestination.Get)));
        var destinationContent = memberLevel
            ? new[] { Inheritdoc(sourceId) }
            : new[]
            {
                new XElement("summary", "本地 ", new XElement("typeparamref", new XAttribute("name", "TFirst")), Inheritdoc(sourceId)),
                new XElement("typeparam", new XAttribute("name", "TSecond"), "前 ", Inheritdoc(sourceId), " 后"),
                new XElement("typeparam", new XAttribute("name", "TFirst"), "前 ", Inheritdoc(sourceId), " 后")
            };
        using var xml = new TempXmlFile(
            Member(sourceId,
                new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TFirst")),
                    new XElement("typeparamref", new XAttribute("name", "TSecond"))),
                new XElement("typeparam", new XAttribute("name", "TFirst"), "源一 ",
                    new XElement("typeparamref", new XAttribute("name", "TFirst"))),
                new XElement("typeparam", new XAttribute("name", "TSecond"), "源二 ",
                    new XElement("typeparamref", new XAttribute("name", "TSecond")))),
            Member(destinationId, destinationContent));

        var document = CreateMergedDocument(xml.Path, includeTestAssembly: true);
        var destination = ReadMember(document, destinationId);
        var references = destination.Element("summary").Elements("typeparamref").Select(element => (string)element.Attribute("name"));

        Assert.Equal(memberLevel ? new[] { "TSecond", "TFirst" } : new[] { "TFirst", "TSecond", "TFirst" }, references);
        var first = destination.Elements("typeparam").Single(element => (string)element.Attribute("name") == "TSecond");
        var second = destination.Elements("typeparam").Single(element => (string)element.Attribute("name") == "TFirst");
        Assert.Equal(memberLevel ? "源一" : "前 源一  后", first.Value.Trim());
        Assert.Equal(memberLevel ? "源二" : "前 源二  后", second.Value.Trim());
        Assert.Equal("TSecond", (string)first.Element("typeparamref").Attribute("name"));
        Assert.Equal("TFirst", (string)second.Element("typeparamref").Attribute("name"));
        Assert.Equal(new[] { "TFirst", "TSecond" }, ReadMember(document, sourceId).Element("summary")
            .Elements("typeparamref").Select(element => (string)element.Attribute("name")));
    }

    [Fact]
    public void Additional_generic_type_inheritdoc_maps_type_parameter_references()
    {
        var sourceId = TypeId(typeof(XmlGenericTypeSource<,>));
        var destinationId = TypeId(typeof(XmlGenericTypeDestination<,>));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("typeparam", new XAttribute("name", "TFirst"), "源类型 ",
                new XElement("typeparamref", new XAttribute("name", "TFirst")))),
            Member(destinationId, new XElement("typeparam", new XAttribute("name", "TSecond"), Inheritdoc(sourceId))));

        var destination = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: true), destinationId);

        Assert.Equal("源类型", destination.Element("typeparam").Value.Trim());
        Assert.Equal("TSecond", (string)destination.Element("typeparam").Element("typeparamref").Attribute("name"));
    }

    [Fact]
    public void Additional_generic_method_maps_its_own_and_same_named_unrelated_owner_parameters()
    {
        var sourceId = MethodId(typeof(XmlGenericContainerSource<>).GetMethod("Get"));
        var destinationId = MethodId(typeof(XmlGenericContainerDestination<>).GetMethod("Get"));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TContainer")),
                new XElement("typeparamref", new XAttribute("name", "TSource")))),
            Member(destinationId, new XElement("summary", Inheritdoc(sourceId))));

        var destination = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: true), destinationId);

        Assert.Equal(new[] { "TContainer", "TTarget" }, destination.Element("summary").Elements("typeparamref")
            .Select(element => (string)element.Attribute("name")));
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public void Owner_generic_member_references_follow_inherited_arguments(bool memberLevel, bool property, bool explicitCref)
    {
        var sourceType = typeof(XmlOwnerGenericBase<,>);
        var destinationType = typeof(XmlOwnerGenericReordered<,>);
        var sourceId = property
            ? XmlCommentsNodeNameHelper.GetMemberNameForFieldOrProperty(sourceType.GetProperty("Value"))
            : MethodId(sourceType.GetMethod("Get"));
        var destinationId = property
            ? XmlCommentsNodeNameHelper.GetMemberNameForFieldOrProperty(destinationType.GetProperty("Value"))
            : MethodId(destinationType.GetMethod("Get"));
        var sourceNames = property ? new[] { "TFirst", "TSecond" } : new[] { "TFirst", "TSecond", "TMethod" };
        var expectedNames = property ? new[] { "TRight", "TLeft" } : new[] { "TRight", "TLeft", "TCurrent" };
        var inheritdoc = explicitCref ? Inheritdoc(sourceId) : new XElement("inheritdoc");
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", sourceNames.Select(name =>
                new XElement("typeparamref", new XAttribute("name", name))))),
            Member(destinationId, memberLevel ? inheritdoc : new XElement("summary", "本地", inheritdoc)));

        var document = CreateMergedDocument(xml.Path, includeTestAssembly: true);
        var destination = ReadMember(document, destinationId);

        Assert.Equal(expectedNames, destination.Element("summary").Elements("typeparamref")
            .Select(element => (string)element.Attribute("name")));
        Assert.Equal(sourceNames, ReadMember(document, sourceId).Element("summary").Elements("typeparamref")
            .Select(element => (string)element.Attribute("name")));
        if (!memberLevel)
            Assert.StartsWith("本地", destination.Element("summary").Value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Owner_generic_interface_members_follow_constructed_interface_arguments(bool memberLevel)
    {
        var sourceId = MethodId(typeof(IXmlOwnerGenericContract<,>).GetMethod("Get"));
        var destinationId = MethodId(typeof(XmlOwnerGenericContractImplementation<,>).GetMethod("Get"));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TFirst")),
                new XElement("typeparamref", new XAttribute("name", "TSecond")))),
            Member(destinationId, memberLevel ? Inheritdoc(sourceId) : new XElement("summary", Inheritdoc(sourceId))));

        var destination = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: true), destinationId);

        Assert.Equal(new[] { "TRight", "TLeft" }, destination.Element("summary").Elements("typeparamref")
            .Select(element => (string)element.Attribute("name")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Owner_generic_explicit_interface_members_follow_constructed_arguments(bool property)
    {
        var sourceType = typeof(IXmlOwnerGenericContract<,>);
        var destinationType = typeof(XmlOwnerGenericExplicitContract<,>);
        var sourceId = property
            ? XmlCommentsNodeNameHelper.GetMemberNameForFieldOrProperty(sourceType.GetProperty("Value"))
            : MethodId(sourceType.GetMethod("Get"));
        var destinationId = property
            ? XmlCommentsNodeNameHelper.GetMemberNameForFieldOrProperty(destinationType.GetProperties(BindingFlags.NonPublic | BindingFlags.Instance).Single())
            : MethodId(destinationType.GetMethods(BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Single(method => !method.IsSpecialName));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TFirst")))),
            Member(destinationId, new XElement("summary", new XElement("inheritdoc"))));

        var destination = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: true), destinationId);

        Assert.Equal("TRight", (string)destination.Element("summary").Element("typeparamref").Attribute("name"));
    }

    [Fact]
    public void Owner_generic_arguments_follow_two_level_inheritance()
    {
        var sourceId = MethodId(typeof(XmlOwnerGenericBase<,>).GetMethod("Get"));
        var destinationId = MethodId(typeof(XmlOwnerGenericTwoLevels<,>).GetMethod("Get"));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TFirst")),
                new XElement("typeparamref", new XAttribute("name", "TSecond")))),
            Member(destinationId, new XElement("summary", new XElement("inheritdoc"))));

        var destination = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: true), destinationId);

        Assert.Equal(new[] { "TLeft", "TRight" }, destination.Element("summary").Elements("typeparamref")
            .Select(element => (string)element.Attribute("name")));
    }

    [Fact]
    public void Owner_generic_local_override_does_not_copy_an_unrepresentable_source_reference()
    {
        var sourceId = MethodId(typeof(XmlOwnerGenericBase<,>).GetMethod("Get"));
        var destinationId = MethodId(typeof(XmlOwnerGenericClosed<>).GetMethod("Get"));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TFirst")))),
            Member(destinationId, new XElement("summary", "本地说明"), new XElement("inheritdoc")));

        var destination = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: true), destinationId);

        Assert.Equal("本地说明", destination.Element("summary").Value);
    }

    [Fact]
    public void Owner_generic_property_reference_reaches_the_real_swagger_schema()
    {
        var sourceId = XmlCommentsNodeNameHelper.GetMemberNameForFieldOrProperty(typeof(XmlOwnerGenericBase<,>).GetProperty("Value"));
        var destinationId = XmlCommentsNodeNameHelper.GetMemberNameForFieldOrProperty(typeof(XmlOwnerGenericReordered<,>).GetProperty("Value"));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", "类型 ", new XElement("typeparamref", new XAttribute("name", "TFirst")))),
            Member(destinationId, new XElement("summary", new XElement("inheritdoc"))));
        using var provider = CreateStandaloneProvider(options => options.IncludeXmlCommentsFromAssemblies(configuration =>
        {
            configuration.Assemblies.Add(typeof(XmlCommentsTests).Assembly);
            configuration.XmlPaths.Add(xml.Path);
            configuration.IgnoreMissingFiles = true;
        }));
        var repository = new SchemaRepository();
        var schema = provider.GetRequiredService<ISchemaGenerator>().GenerateSchema(typeof(XmlOwnerGenericReordered<int, string>), repository);
        var model = schema.Reference == null ? schema : repository.Schemas[schema.Reference.Id];

        Assert.Contains("TRight", model.Properties["value"].Description);
        Assert.DoesNotContain("TFirst", model.Properties["value"].Description);
    }

    [Fact]
    public void Owner_generic_references_inside_method_type_parameter_sections_use_both_scopes()
    {
        var sourceId = MethodId(typeof(XmlOwnerGenericBase<,>).GetMethod("Get"));
        var destinationId = MethodId(typeof(XmlOwnerGenericReordered<,>).GetMethod("Get"));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("typeparam", new XAttribute("name", "TMethod"),
                new XElement("typeparamref", new XAttribute("name", "TFirst")),
                new XElement("typeparamref", new XAttribute("name", "TMethod")))),
            Member(destinationId, new XElement("typeparam", new XAttribute("name", "TCurrent"), new XElement("inheritdoc"))));

        var parameter = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: true), destinationId).Element("typeparam");

        Assert.Equal(new[] { "TRight", "TCurrent" }, parameter.Elements("typeparamref")
            .Select(element => (string)element.Attribute("name")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Owner_generic_closed_or_composite_type_reference_is_rejected(bool composite)
    {
        var sourceId = MethodId(typeof(XmlOwnerGenericBase<,>).GetMethod("Get"));
        var destinationType = composite ? typeof(XmlOwnerGenericComposite<>) : typeof(XmlOwnerGenericClosed<>);
        var destinationId = MethodId(destinationType.GetMethod("Get"));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TFirst")))),
            Member(destinationId, new XElement("summary", Inheritdoc(sourceId))));

        var exception = Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(xml.Path, includeTestAssembly: true));

        Assert.Contains("TFirst", exception.Message);
        Assert.Contains("Cannot map", exception.Message);
        Assert.Contains(destinationId, exception.Message);
        Assert.Contains("line", exception.Message);
    }

    [Fact]
    public void Owner_generic_partially_closed_type_keeps_the_unclosed_parameter()
    {
        var sourceId = MethodId(typeof(XmlOwnerGenericBase<,>).GetMethod("Get"));
        var destinationId = MethodId(typeof(XmlOwnerGenericClosed<>).GetMethod("Get"));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TSecond")))),
            Member(destinationId, new XElement("summary", Inheritdoc(sourceId))));

        var destination = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: true), destinationId);

        Assert.Equal("TLeft", (string)destination.Element("summary").Element("typeparamref").Attribute("name"));
    }

    [Fact]
    public void Owner_generic_multiple_interface_bindings_are_rejected()
    {
        var sourceId = MethodId(typeof(IXmlOwnerGenericMultiple<>).GetMethod("Get"));
        var destinationId = MethodId(typeof(XmlOwnerGenericMultiple).GetMethod("Get"));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "T")))),
            Member(destinationId, new XElement("summary", Inheritdoc(sourceId))));

        var exception = Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(xml.Path, includeTestAssembly: true));

        Assert.Contains("ambiguous", exception.Message);
        Assert.Contains(destinationId, exception.Message);
        Assert.Contains("line", exception.Message);
    }

    [Theory]
    [InlineData(false, false, false, false)]
    [InlineData(false, false, false, true)]
    [InlineData(false, false, true, false)]
    [InlineData(false, false, true, true)]
    [InlineData(false, true, false, false)]
    [InlineData(false, true, false, true)]
    [InlineData(false, true, true, false)]
    [InlineData(false, true, true, true)]
    [InlineData(true, false, false, false)]
    [InlineData(true, false, false, true)]
    [InlineData(true, false, true, false)]
    [InlineData(true, false, true, true)]
    [InlineData(true, true, false, false)]
    [InlineData(true, true, false, true)]
    [InlineData(true, true, true, false)]
    [InlineData(true, true, true, true)]
    public void Owner_multiple_bindings_use_the_interface_member_actually_implemented(
        bool property, bool secondBinding, bool memberLevel, bool explicitCref)
    {
        var sourceType = typeof(IXmlOwnerMultiContract<,>);
        var destinationType = typeof(XmlOwnerMultiImplementation<,>);
        var binding = destinationType.GetInterfaces().Single(candidate =>
            candidate.GetGenericTypeDefinition() == sourceType &&
            candidate.GetGenericArguments()[1] == (secondBinding ? typeof(string) : typeof(int)));
        var map = destinationType.GetInterfaceMap(binding);
        var methodName = property ? "get_Value" : "Echo";
        var index = Array.FindIndex(map.InterfaceMethods, method => method.Name == methodName);
        Assert.True(index >= 0);
        var targetMethod = map.TargetMethods[index];
        var sourceId = property
            ? XmlCommentsNodeNameHelper.GetMemberNameForFieldOrProperty(sourceType.GetProperty("Value"))
            : MethodId(sourceType.GetMethod("Echo"));
        var destinationId = property
            ? XmlCommentsNodeNameHelper.GetMemberNameForFieldOrProperty(destinationType
                .GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Single(candidate => candidate.GetMethod == targetMethod))
            : MethodId(targetMethod);
        var placeholder = explicitCref ? Inheritdoc(sourceId) : new XElement("inheritdoc");
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", "来源 ", new XElement("typeparamref", new XAttribute("name", "TElement")))),
            Member(destinationId, memberLevel ? placeholder : new XElement("summary", "本地 ", placeholder, " 末尾")));

        var document = CreateMergedDocument(xml.Path, includeTestAssembly: true);
        var destination = ReadMember(document, destinationId).Element("summary");

        Assert.Equal(secondBinding ? "TRight" : "TLeft", (string)destination.Element("typeparamref").Attribute("name"));
        Assert.Equal("TElement", (string)ReadMember(document, sourceId).Element("summary").Element("typeparamref").Attribute("name"));
        Assert.Contains("来源", destination.Value);
        if (!memberLevel)
        {
            Assert.StartsWith("本地 ", destination.Value);
            Assert.EndsWith(" 末尾", destination.Value);
        }
    }

    [Theory]
    [InlineData(false, false, false, false)]
    [InlineData(false, false, false, true)]
    [InlineData(false, false, true, false)]
    [InlineData(false, false, true, true)]
    [InlineData(false, true, false, false)]
    [InlineData(false, true, false, true)]
    [InlineData(false, true, true, false)]
    [InlineData(false, true, true, true)]
    [InlineData(true, false, false, false)]
    [InlineData(true, false, false, true)]
    [InlineData(true, false, true, false)]
    [InlineData(true, false, true, true)]
    [InlineData(true, true, false, false)]
    [InlineData(true, true, false, true)]
    [InlineData(true, true, true, false)]
    [InlineData(true, true, true, true)]
    public void Owner_interface_multiple_bindings_select_a_unique_redeclared_signature(
        bool property, bool secondBinding, bool memberLevel, bool explicitCref)
    {
        var sourceType = typeof(IXmlInterfaceMultiSource<,>);
        var destinationType = secondBinding ? typeof(IXmlInterfaceMultiRight<,>) : typeof(IXmlInterfaceMultiLeft<,>);
        var sourceId = property
            ? XmlCommentsNodeNameHelper.GetMemberNameForFieldOrProperty(sourceType.GetProperty("Value"))
            : MethodId(sourceType.GetMethod("Echo"));
        var destinationId = property
            ? XmlCommentsNodeNameHelper.GetMemberNameForFieldOrProperty(destinationType.GetProperty("Value"))
            : MethodId(destinationType.GetMethod("Echo"));
        var placeholder = explicitCref ? Inheritdoc(sourceId) : new XElement("inheritdoc");
        using var xml = new TempXmlFile(
            Member(sourceId,
                new XElement("summary", "元素 ", new XElement("typeparamref", new XAttribute("name", "TElement"))),
                new XElement("param", new XAttribute("name", "sourceValue"), "来源参数")),
            Member(destinationId, memberLevel ? placeholder : new XElement("summary", "本地 ", placeholder)));

        var document = CreateMergedDocument(xml.Path, includeTestAssembly: true);
        var destination = ReadMember(document, destinationId);

        Assert.Equal(secondBinding ? "TRight" : "TLeft", (string)destination.Element("summary").Element("typeparamref").Attribute("name"));
        if (!property && memberLevel)
            Assert.Equal("来源参数", destination.Elements("param").Single().Value);
        if (!property && memberLevel)
            Assert.Equal("destinationValue", (string)destination.Elements("param").Single().Attribute("name"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Owner_interface_multiple_bindings_preserve_generic_method_parameter_scope(bool explicitCref)
    {
        var sourceId = MethodId(typeof(IXmlInterfaceMultiSource<,>).GetMethod("Mix"));
        var destinationId = MethodId(typeof(IXmlInterfaceMultiLeft<,>).GetMethod("Mix"));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary",
                new XElement("typeparamref", new XAttribute("name", "TElement")), " and ",
                new XElement("typeparamref", new XAttribute("name", "TMethod")))),
            Member(destinationId, new XElement("summary", explicitCref ? Inheritdoc(sourceId) : new XElement("inheritdoc"))));

        var summary = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: true), destinationId).Element("summary");

        Assert.Equal(new[] { "TLeft", "TRenamed" }, summary.Elements("typeparamref").Select(element => (string)element.Attribute("name")));
    }

    [Theory]
    [InlineData("ReturnOnly", false)]
    [InlineData("ReturnOnly", true)]
    [InlineData("ByRef", false)]
    [InlineData("ByRef", true)]
    public void Owner_interface_multiple_bindings_compare_return_and_byref_signatures(string methodName, bool explicitCref)
    {
        var sourceId = MethodId(typeof(IXmlInterfaceMultiSource<,>).GetMethod(methodName));
        var destinationId = MethodId(typeof(IXmlInterfaceMultiLeft<,>).GetMethod(methodName));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TElement")))),
            Member(destinationId, new XElement("summary", explicitCref ? Inheritdoc(sourceId) : new XElement("inheritdoc"))));

        var summary = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: true), destinationId).Element("summary");

        Assert.Equal("TLeft", (string)summary.Element("typeparamref").Attribute("name"));
    }

    [Theory]
    [InlineData("Parameter", false)]
    [InlineData("Parameter", true)]
    [InlineData("Return", false)]
    [InlineData("Return", true)]
    [InlineData("Nested", false)]
    [InlineData("Nested", true)]
    [InlineData("ByRef", false)]
    [InlineData("ByRef", true)]
    [InlineData("ConstraintNotNull", false)]
    [InlineData("ConstraintNotNull", true)]
    [InlineData("ConstraintClass", false)]
    [InlineData("ConstraintClass", true)]
    [InlineData("ConstraintNested", false)]
    [InlineData("ConstraintNested", true)]
    [InlineData("Item", false)]
    [InlineData("Item", true)]
    public void Owner_nullable_multiple_bindings_reject_different_annotations(string memberName, bool explicitCref)
    {
        var sourceType = typeof(IXmlNullableSource<,>);
        var destinationType = typeof(IXmlNullableDestination<,>);
        var sourceId = memberName == "Item"
            ? XmlCommentsNodeNameHelper.GetMemberNameForFieldOrProperty(sourceType.GetProperty(memberName))
            : MethodId(sourceType.GetMethod(memberName));
        var destinationId = memberName == "Item"
            ? XmlCommentsNodeNameHelper.GetMemberNameForFieldOrProperty(destinationType.GetProperty(memberName))
            : MethodId(destinationType.GetMethod(memberName));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TElement")))),
            Member(destinationId, new XElement("summary", explicitCref ? Inheritdoc(sourceId) : new XElement("inheritdoc"))));

        var exception = Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(xml.Path, includeTestAssembly: true));

        Assert.Contains(destinationId, exception.Message);
    }

    [Theory]
    [InlineData("EqualParameter", false)]
    [InlineData("EqualParameter", true)]
    [InlineData("EqualReturn", false)]
    [InlineData("EqualReturn", true)]
    [InlineData("EqualNotNull", false)]
    [InlineData("EqualNotNull", true)]
    [InlineData("EqualClass", false)]
    [InlineData("EqualClass", true)]
    [InlineData("EqualNestedConstraint", false)]
    [InlineData("EqualNestedConstraint", true)]
    public void Owner_nullable_multiple_bindings_allow_equal_annotations(string memberName, bool explicitCref)
    {
        var sourceId = MethodId(typeof(IXmlNullableSource<,>).GetMethod(memberName));
        var destinationId = MethodId(typeof(IXmlNullableDestination<,>).GetMethod(memberName));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TElement")))),
            Member(destinationId, new XElement("summary", explicitCref ? Inheritdoc(sourceId) : new XElement("inheritdoc"))));

        var summary = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: true), destinationId).Element("summary");

        Assert.Equal("TLeft", (string)summary.Element("typeparamref").Attribute("name"));
    }

    [Fact]
    public void Owner_nullable_multiple_bindings_do_not_treat_oblivious_as_nonnullable()
    {
        var sourceId = MethodId(typeof(IXmlObliviousSource<,>).GetMethod("Parameter"));
        var destinationId = MethodId(typeof(IXmlObliviousDestination<,>).GetMethod("Parameter"));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TElement")))),
            Member(destinationId, new XElement("summary", Inheritdoc(sourceId))));

        var exception = Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(xml.Path, includeTestAssembly: true));

        Assert.Contains(destinationId, exception.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Owner_nullable_multiple_bindings_reject_nullable_interface_arguments(bool explicitCref)
    {
        var sourceId = MethodId(typeof(IXmlNullableOwnerSource<,>).GetMethod("Return"));
        var destinationId = MethodId(typeof(IXmlNullableOwnerDestination<,>).GetMethod("Return"));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TElement")))),
            Member(destinationId, new XElement("summary", explicitCref ? Inheritdoc(sourceId) : new XElement("inheritdoc"))));

        var exception = Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(xml.Path, includeTestAssembly: true));

        Assert.Contains(destinationId, exception.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Owner_nullable_multiple_bindings_allow_plain_transitive_interface_arguments(bool explicitCref)
    {
        var sourceId = MethodId(typeof(IXmlNullableSource<,>).GetMethod("EqualParameter"));
        var destinationId = MethodId(typeof(IXmlNullableTransitiveDestination<,>).GetMethod("EqualParameter"));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TElement")))),
            Member(destinationId, new XElement("summary", explicitCref ? Inheritdoc(sourceId) : new XElement("inheritdoc"))));

        var summary = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: true), destinationId).Element("summary");

        Assert.Equal("TLeft", (string)summary.Element("typeparamref").Attribute("name"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Owner_nullable_multiple_bindings_reject_nullable_transitive_interface_arguments(bool explicitCref)
    {
        var sourceId = MethodId(typeof(IXmlNullableSource<,>).GetMethod("EqualParameter"));
        var destinationId = MethodId(typeof(IXmlNullableAnnotatedTransitiveDestination<,>).GetMethod("EqualParameter"));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TElement")))),
            Member(destinationId, new XElement("summary", explicitCref ? Inheritdoc(sourceId) : new XElement("inheritdoc"))));

        var exception = Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(xml.Path, includeTestAssembly: true));

        Assert.Contains(destinationId, exception.Message);
    }

    [Fact]
    public void Owner_interface_multiple_bindings_reject_different_generic_constraints()
    {
        var sourceId = MethodId(typeof(IXmlInterfaceMultiSource<,>).GetMethod("Constrained"));
        var destinationId = MethodId(typeof(IXmlInterfaceMultiLeft<,>).GetMethod("Constrained"));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TElement")))),
            Member(destinationId, new XElement("summary", Inheritdoc(sourceId))));

        var exception = Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(xml.Path, includeTestAssembly: true));

        Assert.Contains("ambiguous", exception.Message);
        Assert.Contains(destinationId, exception.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Owner_interface_multiple_bindings_match_indexer_accessors(bool explicitCref)
    {
        var sourceId = XmlCommentsNodeNameHelper.GetMemberNameForFieldOrProperty(typeof(IXmlInterfaceMultiSource<,>).GetProperty("Item"));
        var destinationId = XmlCommentsNodeNameHelper.GetMemberNameForFieldOrProperty(typeof(IXmlInterfaceMultiLeft<,>).GetProperty("Item"));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TElement")))),
            Member(destinationId, new XElement("summary", explicitCref ? Inheritdoc(sourceId) : new XElement("inheritdoc"))));

        var summary = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: true), destinationId).Element("summary");

        Assert.Equal("TLeft", (string)summary.Element("typeparamref").Attribute("name"));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Owner_interface_multiple_bindings_map_indexer_parameter_names(bool memberLevel, bool explicitCref)
    {
        var sourceId = XmlCommentsNodeNameHelper.GetMemberNameForFieldOrProperty(typeof(IXmlInterfaceMultiSource<,>).GetProperty("Item"));
        var destinationId = XmlCommentsNodeNameHelper.GetMemberNameForFieldOrProperty(typeof(IXmlInterfaceMultiLeft<,>).GetProperty("Item"));
        XElement Placeholder() => explicitCref ? Inheritdoc(sourceId) : new XElement("inheritdoc");
        var destinationContent = memberLevel
            ? new[] { Placeholder() }
            : new[] { new XElement("summary", Placeholder()), new XElement("param", new XAttribute("name", "destinationIndex"), Placeholder()) };
        using var xml = new TempXmlFile(
            Member(sourceId,
                new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TElement")),
                    new XElement("paramref", new XAttribute("name", "sourceIndex"))),
                new XElement("param", new XAttribute("name", "sourceIndex"), "索引说明")),
            Member(destinationId, destinationContent));

        var destination = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: true), destinationId);

        Assert.Equal("destinationIndex", (string)destination.Element("summary").Element("paramref").Attribute("name"));
        var parameter = Assert.Single(destination.Elements("param"));
        Assert.Equal("destinationIndex", (string)parameter.Attribute("name"));
        Assert.Equal("索引说明", parameter.Value.Trim());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Owner_interface_multiple_bindings_resolve_compiler_indexer_ids(bool explicitCref)
    {
        const string sourceId = "P:Bing.Extensions.Swashbuckle.Tests.IXmlInterfaceMultiSource`2.Item(`0)";
        const string destinationId = "P:Bing.Extensions.Swashbuckle.Tests.IXmlInterfaceMultiLeft`2.Item(`0)";
        using var xml = new TempXmlFile(
            Member(sourceId,
                new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TElement")),
                    new XElement("paramref", new XAttribute("name", "sourceIndex"))),
                new XElement("param", new XAttribute("name", "sourceIndex"), "索引说明")),
            Member(destinationId, explicitCref ? Inheritdoc(sourceId) : new XElement("inheritdoc")));

        var destination = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: true), destinationId);

        Assert.Equal("TLeft", (string)destination.Element("summary").Element("typeparamref").Attribute("name"));
        Assert.Equal("destinationIndex", (string)destination.Element("summary").Element("paramref").Attribute("name"));
        Assert.Equal("destinationIndex", (string)destination.Element("param").Attribute("name"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Owner_interface_multiple_bindings_distinguish_compiler_indexer_overloads(bool explicitCref)
    {
        const string sourceId = "P:Bing.Extensions.Swashbuckle.Tests.IXmlInterfaceMultiOverloadSource`2.Item(`0)";
        const string otherId = "P:Bing.Extensions.Swashbuckle.Tests.IXmlInterfaceMultiOverloadSource`2.Item(System.Int32)";
        const string destinationId = "P:Bing.Extensions.Swashbuckle.Tests.IXmlInterfaceMultiOverload`2.Item(`0)";
        using var xml = new TempXmlFile(
            Member(otherId, new XElement("summary", "错误重载")),
            Member(sourceId, new XElement("summary", "正确重载", new XElement("typeparamref", new XAttribute("name", "TElement")))),
            Member(destinationId, new XElement("summary", explicitCref ? Inheritdoc(sourceId) : new XElement("inheritdoc"))));

        var summary = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: true), destinationId).Element("summary");

        Assert.Contains("正确重载", summary.Value);
        Assert.DoesNotContain("错误重载", summary.Value);
        Assert.Equal("TLeft", (string)summary.Element("typeparamref").Attribute("name"));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Owner_interface_multiple_bindings_resolve_complex_and_set_only_indexer_ids(bool setOnly, bool explicitCref)
    {
        const string sourceOwner = "P:Bing.Extensions.Swashbuckle.Tests.IXmlInterfaceMultiShapeSource`2.Item";
        const string destinationOwner = "P:Bing.Extensions.Swashbuckle.Tests.IXmlInterfaceMultiShape`2.Item";
        const string complexSuffix = "(System.Collections.Generic.Dictionary{System.String,System.Collections.Generic.List{`0[]}},`0[0:,0:],System.Int32[])";
        const string setOnlySuffix = "(System.String,`0[0:,0:])";
        var sourceId = sourceOwner + (setOnly ? setOnlySuffix : complexSuffix);
        var destinationId = destinationOwner + (setOnly ? setOnlySuffix : complexSuffix);
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TElement")))),
            Member(destinationId, new XElement("summary", explicitCref ? Inheritdoc(sourceId) : new XElement("inheritdoc"))));

        var summary = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: true), destinationId).Element("summary");

        Assert.Equal("TLeft", (string)summary.Element("typeparamref").Attribute("name"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Owner_interface_multiple_bindings_resolve_nested_generic_indexer_ids(bool explicitCref)
    {
        const string suffix = "(Bing.Extensions.Swashbuckle.Tests.XmlIndexedOuter{`0}.Inner{System.String})";
        var sourceId = "P:Bing.Extensions.Swashbuckle.Tests.IXmlInterfaceMultiShapeSource`2.Item" + suffix;
        var destinationId = "P:Bing.Extensions.Swashbuckle.Tests.IXmlInterfaceMultiShape`2.Item" + suffix;
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TElement")))),
            Member(destinationId, new XElement("summary", explicitCref ? Inheritdoc(sourceId) : new XElement("inheritdoc"))));

        var summary = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: true), destinationId).Element("summary");

        Assert.Equal("TLeft", (string)summary.Element("typeparamref").Attribute("name"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Owner_interface_multiple_bindings_resolve_class_indexer_ids(bool explicitCref)
    {
        const string sourceId = "P:Bing.Extensions.Swashbuckle.Tests.XmlIndexerBase.Item(System.Int32)";
        const string destinationId = "P:Bing.Extensions.Swashbuckle.Tests.XmlIndexerDerived.Item(System.Int32)";
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("paramref", new XAttribute("name", "sourceIndex"))),
                new XElement("param", new XAttribute("name", "sourceIndex"), "索引说明")),
            Member(destinationId, explicitCref ? Inheritdoc(sourceId) : new XElement("inheritdoc")));

        var destination = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: true), destinationId);

        Assert.Equal("destinationIndex", (string)destination.Element("summary").Element("paramref").Attribute("name"));
        Assert.Equal("destinationIndex", (string)destination.Element("param").Attribute("name"));
    }

    [Fact]
    public void Owner_interface_multiple_bindings_reject_ambiguous_legacy_indexer_id()
    {
        const string legacySourceId = "P:Bing.Extensions.Swashbuckle.Tests.IXmlInterfaceMultiOverloadSource`2.Item";
        const string destinationId = "P:Bing.Extensions.Swashbuckle.Tests.IXmlInterfaceMultiOverload`2.Item(`0)";
        using var xml = new TempXmlFile(
            Member(legacySourceId, new XElement("summary", "不明确的重载")),
            Member(destinationId, new XElement("summary", Inheritdoc(legacySourceId))));

        var exception = Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(xml.Path, includeTestAssembly: true));

        Assert.Contains("ambiguous", exception.Message);
        Assert.Contains(legacySourceId, exception.Message);
    }

    [Fact]
    public void Owner_interface_multiple_bindings_prefer_compiler_indexer_id_over_same_source_legacy_alias()
    {
        const string sourceId = "P:Bing.Extensions.Swashbuckle.Tests.IXmlInterfaceMultiSource`2.Item(`0)";
        const string legacySourceId = "P:Bing.Extensions.Swashbuckle.Tests.IXmlInterfaceMultiSource`2.Item";
        const string destinationId = "P:Bing.Extensions.Swashbuckle.Tests.IXmlInterfaceMultiLeft`2.Item(`0)";
        using var xml = new TempXmlFile(
            Member(legacySourceId, new XElement("summary", "旧标识")),
            Member(sourceId, new XElement("summary", "编译器标识", new XElement("typeparamref", new XAttribute("name", "TElement")))),
            Member(destinationId, new XElement("summary", new XElement("inheritdoc"))));

        var summary = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: true), destinationId).Element("summary");

        Assert.Contains("编译器标识", summary.Value);
        Assert.DoesNotContain("旧标识", summary.Value);
        Assert.Equal("TLeft", (string)summary.Element("typeparamref").Attribute("name"));
    }

    [Fact]
    public void Owner_interface_multiple_bindings_reject_ambiguous_legacy_destination_even_with_explicit_cref()
    {
        const string sourceId = "P:Bing.Extensions.Swashbuckle.Tests.IXmlInterfaceMultiOverloadSource`2.Item(`0)";
        const string legacyDestinationId = "P:Bing.Extensions.Swashbuckle.Tests.IXmlInterfaceMultiOverload`2.Item";
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TElement")))),
            Member(legacyDestinationId, new XElement("summary", Inheritdoc(sourceId))));

        var exception = Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(xml.Path, includeTestAssembly: true));

        Assert.Contains("ambiguous", exception.Message);
        Assert.Contains(legacyDestinationId, exception.Message);
    }

    [Fact]
    public void Owner_interface_multiple_bindings_match_constructed_generic_constraints()
    {
        var sourceId = MethodId(typeof(IXmlInterfaceMultiSource<,>).GetMethod("ConstrainedSame"));
        var destinationId = MethodId(typeof(IXmlInterfaceMultiLeft<,>).GetMethod("ConstrainedSame"));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TElement")))),
            Member(destinationId, new XElement("summary", Inheritdoc(sourceId))));

        var summary = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: true), destinationId).Element("summary");

        Assert.Equal("TLeft", (string)summary.Element("typeparamref").Attribute("name"));
    }

    [Fact]
    public void Owner_interface_multiple_bindings_reject_different_constructed_generic_constraints()
    {
        var sourceId = MethodId(typeof(IXmlInterfaceMultiSource<,>).GetMethod("ConstrainedMarker"));
        var destinationId = MethodId(typeof(IXmlInterfaceMultiLeft<,>).GetMethod("ConstrainedMarker"));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TElement")))),
            Member(destinationId, new XElement("summary", Inheritdoc(sourceId))));

        var exception = Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(xml.Path, includeTestAssembly: true));

        Assert.Contains("ambiguous", exception.Message);
        Assert.Contains(destinationId, exception.Message);
    }

    [Theory]
    [InlineData("ConstrainedUnmanaged")]
    [InlineData("ConstrainedStruct")]
    public void Owner_interface_multiple_bindings_reject_unmanaged_struct_constraint_mismatch(string methodName)
    {
        var sourceId = MethodId(typeof(IXmlInterfaceMultiSource<,>).GetMethod(methodName));
        var destinationId = MethodId(typeof(IXmlInterfaceMultiLeft<,>).GetMethod(methodName));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TElement")))),
            Member(destinationId, new XElement("summary", Inheritdoc(sourceId))));

        var exception = Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(xml.Path, includeTestAssembly: true));

        Assert.Contains("ambiguous", exception.Message);
        Assert.Contains(destinationId, exception.Message);
    }

    [Fact]
    public void Owner_interface_multiple_bindings_allow_equal_unmanaged_constraints()
    {
        var sourceId = MethodId(typeof(IXmlInterfaceMultiSource<,>).GetMethod("BothUnmanaged"));
        var destinationId = MethodId(typeof(IXmlInterfaceMultiLeft<,>).GetMethod("BothUnmanaged"));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TElement")))),
            Member(destinationId, new XElement("summary", Inheritdoc(sourceId))));

        var summary = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: true), destinationId).Element("summary");

        Assert.Equal("TLeft", (string)summary.Element("typeparamref").Attribute("name"));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Owner_interface_multiple_bindings_filter_implicit_candidates_by_complete_signature(bool property, bool genericReference)
    {
        var wrongType = typeof(IXmlAImplicitWrong<,>);
        var rightType = typeof(IXmlZImplicitRight<,>);
        var destinationType = typeof(IXmlImplicitDestination<,>);
        var wrongId = property ? XmlCommentsNodeNameHelper.GetMemberNameForFieldOrProperty(wrongType.GetProperty("Value")) : MethodId(wrongType.GetMethod("Choose"));
        var rightId = property ? XmlCommentsNodeNameHelper.GetMemberNameForFieldOrProperty(rightType.GetProperty("Value")) : MethodId(rightType.GetMethod("Choose"));
        var destinationId = property ? XmlCommentsNodeNameHelper.GetMemberNameForFieldOrProperty(destinationType.GetProperty("Value")) : MethodId(destinationType.GetMethod("Choose"));
        using var xml = new TempXmlFile(
            Member(wrongId, new XElement("summary", "错误来源", genericReference ? new XElement("typeparamref", new XAttribute("name", "TElement")) : null)),
            Member(rightId, new XElement("summary", "正确来源", genericReference ? new XElement("typeparamref", new XAttribute("name", "TElement")) : null)),
            Member(destinationId, new XElement("summary", new XElement("inheritdoc"))));

        var summary = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: true), destinationId).Element("summary");

        Assert.Contains("正确来源", summary.Value);
        Assert.DoesNotContain("错误来源", summary.Value);
        if (genericReference)
            Assert.Equal("TLeft", (string)summary.Element("typeparamref").Attribute("name"));
    }

    [Fact]
    public void Owner_interface_multiple_bindings_reject_multiple_implicit_source_definitions()
    {
        var firstId = MethodId(typeof(IXmlAImplicitMatching<>).GetMethod("Choose"));
        var secondId = MethodId(typeof(IXmlZImplicitRight<,>).GetMethod("Choose"));
        var destinationId = MethodId(typeof(IXmlImplicitAmbiguous<,>).GetMethod("Choose"));
        using var xml = new TempXmlFile(
            Member(firstId, new XElement("summary", "第一个来源")),
            Member(secondId, new XElement("summary", "第二个来源")),
            Member(destinationId, new XElement("summary", new XElement("inheritdoc"))));

        var exception = Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(xml.Path, includeTestAssembly: true));

        Assert.Contains("ambiguous", exception.Message);
        Assert.Contains(destinationId, exception.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Owner_interface_multiple_bindings_use_explicit_or_only_available_source(bool explicitCref)
    {
        var firstId = MethodId(typeof(IXmlAImplicitMatching<>).GetMethod("Choose"));
        var secondId = MethodId(typeof(IXmlZImplicitRight<,>).GetMethod("Choose"));
        var destinationId = MethodId(typeof(IXmlImplicitAmbiguous<,>).GetMethod("Choose"));
        using var xml = new TempXmlFile(
            explicitCref ? Member(firstId, new XElement("summary", "第一个来源")) : null,
            Member(secondId, new XElement("summary", "第二个来源", new XElement("typeparamref", new XAttribute("name", "TElement")))),
            Member(destinationId, new XElement("summary", explicitCref ? Inheritdoc(secondId) : new XElement("inheritdoc"))));

        var summary = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: true), destinationId).Element("summary");

        Assert.Contains("第二个来源", summary.Value);
        Assert.Equal("TLeft", (string)summary.Element("typeparamref").Attribute("name"));
    }

    [Fact]
    public void Owner_interface_multiple_bindings_reach_the_real_swagger_property_schema()
    {
        var sourceId = XmlCommentsNodeNameHelper.GetMemberNameForFieldOrProperty(typeof(IXmlInterfaceMultiSource<,>).GetProperty("Value"));
        var destinationId = XmlCommentsNodeNameHelper.GetMemberNameForFieldOrProperty(typeof(IXmlInterfaceMultiLeft<,>).GetProperty("Value"));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", "元素 ", new XElement("typeparamref", new XAttribute("name", "TElement")))),
            Member(destinationId, new XElement("summary", new XElement("inheritdoc"))));
        using var provider = CreateStandaloneProvider(options => options.IncludeXmlCommentsFromAssemblies(configuration =>
        {
            configuration.Assemblies.Add(typeof(XmlCommentsTests).Assembly);
            configuration.XmlPaths.Add(xml.Path);
            configuration.IgnoreMissingFiles = true;
        }));
        var repository = new SchemaRepository();
        var schema = provider.GetRequiredService<ISchemaGenerator>().GenerateSchema(typeof(IXmlInterfaceMultiLeft<int, string>), repository);
        var model = schema.Reference == null ? schema : repository.Schemas[schema.Reference.Id];

        Assert.Contains("TLeft", model.Properties["value"].Description);
        Assert.DoesNotContain("TElement", model.Properties["value"].Description);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Owner_interface_multiple_bindings_match_a_public_default_redeclaration(bool explicitCref)
    {
        var sourceId = MethodId(typeof(IXmlInterfaceMultiSource<,>).GetMethod("Echo"));
        var destinationId = MethodId(typeof(IXmlInterfaceMultiDefault<,>).GetMethod("Echo"));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TElement")))),
            Member(destinationId, new XElement("summary", explicitCref ? Inheritdoc(sourceId) : new XElement("inheritdoc"))));

        var summary = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: true), destinationId).Element("summary");

        Assert.Equal("TLeft", (string)summary.Element("typeparamref").Attribute("name"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Owner_interface_multiple_bindings_reject_duplicate_or_nonvirtual_declarations(bool nonvirtual)
    {
        var sourceId = MethodId(typeof(IXmlInterfaceMultiSource<,>).GetMethod("Echo"));
        var destinationType = nonvirtual ? typeof(IXmlInterfaceMultiSealed<,>) : typeof(IXmlInterfaceMultiSame<>);
        var destinationId = MethodId(destinationType.GetMethod("Echo"));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TElement")))),
            Member(destinationId, new XElement("summary", Inheritdoc(sourceId))));

        var exception = Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(xml.Path, includeTestAssembly: true));

        Assert.Contains("ambiguous", exception.Message);
        Assert.Contains(destinationId, exception.Message);
    }

    [Theory]
    [InlineData("Shared")]
    [InlineData("Different")]
    [InlineData("Value")]
    public void Owner_interface_multiple_bindings_reject_ambiguous_or_incomplete_redeclarations(string memberName)
    {
        var sourceType = typeof(IXmlInterfaceMultiSource<,>);
        var destinationType = memberName == "Value" ? typeof(IXmlInterfaceMultiReadOnly<,>) : typeof(IXmlInterfaceMultiLeft<,>);
        var sourceId = memberName == "Value"
            ? XmlCommentsNodeNameHelper.GetMemberNameForFieldOrProperty(sourceType.GetProperty("Value"))
            : MethodId(sourceType.GetMethod(memberName == "Different" ? "Echo" : memberName));
        var destinationId = memberName == "Value"
            ? XmlCommentsNodeNameHelper.GetMemberNameForFieldOrProperty(destinationType.GetProperty("Value"))
            : MethodId(destinationType.GetMethod(memberName));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TElement")))),
            Member(destinationId, new XElement("summary", Inheritdoc(sourceId))));

        var exception = Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(xml.Path, includeTestAssembly: true));

        Assert.Contains("ambiguous", exception.Message);
        Assert.Contains(destinationId, exception.Message);
        Assert.Contains("line", exception.Message);
    }

    [Fact]
    public void Owner_interface_multiple_bindings_reject_a_selected_concrete_argument()
    {
        var sourceId = MethodId(typeof(IXmlInterfaceMultiSource<,>).GetMethod("Echo"));
        var destinationId = MethodId(typeof(IXmlInterfaceMultiLeft<,>).GetMethod("Echo"));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TMarker")))),
            Member(destinationId, new XElement("summary", Inheritdoc(sourceId))));

        var exception = Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(xml.Path, includeTestAssembly: true));

        Assert.Contains("TMarker", exception.Message);
        Assert.Contains("Cannot map", exception.Message);
        Assert.DoesNotContain("ambiguous", exception.Message);
    }

    [Fact]
    public void Owner_multiple_bindings_keep_a_shared_implementation_ambiguous()
    {
        var sourceId = MethodId(typeof(IXmlOwnerMultiContract<,>).GetMethod("Common"));
        var destinationId = MethodId(typeof(XmlOwnerMultiImplementation<,>).GetMethod("Common"));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TElement")))),
            Member(destinationId, new XElement("summary", Inheritdoc(sourceId))));

        var exception = Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(xml.Path, includeTestAssembly: true));

        Assert.Contains("ambiguous", exception.Message);
        Assert.Contains(destinationId, exception.Message);
        Assert.Contains("line", exception.Message);
    }

    [Fact]
    public void Owner_multiple_bindings_keep_a_shared_property_ambiguous()
    {
        var sourceId = XmlCommentsNodeNameHelper.GetMemberNameForFieldOrProperty(typeof(IXmlOwnerMultiContract<,>).GetProperty("Value"));
        var destinationId = XmlCommentsNodeNameHelper.GetMemberNameForFieldOrProperty(typeof(XmlOwnerMultiSharedProperty<>).GetProperty("Value"));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TElement")))),
            Member(destinationId, new XElement("summary", Inheritdoc(sourceId))));

        var exception = Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(xml.Path, includeTestAssembly: true));

        Assert.Contains("ambiguous", exception.Message);
        Assert.Contains(destinationId, exception.Message);
        Assert.Contains("line", exception.Message);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Owner_multiple_bindings_handle_unimplemented_abstract_interface_members(bool implicitTarget, bool localOverride)
    {
        var assembly = System.Reflection.Emit.AssemblyBuilder.DefineDynamicAssembly(
            new AssemblyName("XmlOwnerAbstract" + Guid.NewGuid().ToString("N")), System.Reflection.Emit.AssemblyBuilderAccess.Run);
        var module = assembly.DefineDynamicModule("XmlOwnerAbstract");
        var type = module.DefineType("AbstractOwner", TypeAttributes.Public | TypeAttributes.Abstract);
        var arguments = type.DefineGenericParameters("TLeft", "TRight");
        type.AddInterfaceImplementation(typeof(IXmlOwnerMultiContract<,>).MakeGenericType(arguments[0], typeof(int)));
        type.AddInterfaceImplementation(typeof(IXmlOwnerMultiContract<,>).MakeGenericType(arguments[1], typeof(string)));
        var method = type.DefineMethod("Unrelated", MethodAttributes.Public, typeof(void), Type.EmptyTypes);
        method.GetILGenerator().Emit(System.Reflection.Emit.OpCodes.Ret);
        var destinationType = type.CreateType();
        var sourceId = MethodId(typeof(IXmlOwnerMultiContract<,>).GetMethod("Echo"));
        var destinationId = MethodId(destinationType.GetMethod("Unrelated"));
        var placeholder = implicitTarget ? new XElement("inheritdoc") : Inheritdoc(sourceId);
        var destinationContent = localOverride
            ? new[] { new XElement("summary", "本地说明"), placeholder }
            : new[] { new XElement("summary", placeholder) };
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TElement")))),
            Member(destinationId, destinationContent));
        var options = new SwaggerXmlCommentsOptions { IgnoreMissingFiles = true };
        options.Assemblies.Add(typeof(XmlCommentsTests).Assembly);
        options.Assemblies.Add(assembly);
        options.XmlPaths.Add(xml.Path);

        if (localOverride)
        {
            var document = XmlCommentsDocumentBuilder.CreateXPathDocument(options.Snapshot());
            Assert.Equal("本地说明", ReadMember(document, destinationId).Element("summary").Value);
        }
        else
        {
            var exception = Assert.Throws<InvalidOperationException>(() => XmlCommentsDocumentBuilder.CreateXPathDocument(options.Snapshot()));
            Assert.Contains(implicitTarget ? "not found" : "ambiguous", exception.Message);
            Assert.Contains(destinationId, exception.Message);
            Assert.Contains(xml.Path, exception.Message);
            Assert.Contains("line", exception.Message);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Owner_multiple_bindings_follow_an_inherited_override(bool property, bool explicitCref)
    {
        var sourceType = typeof(IXmlOwnerMultiContract<,>);
        var destinationType = typeof(XmlOwnerMultiDerived<,>);
        var sourceId = property
            ? XmlCommentsNodeNameHelper.GetMemberNameForFieldOrProperty(sourceType.GetProperty("Value"))
            : MethodId(sourceType.GetMethod("Echo"));
        var destinationId = property
            ? XmlCommentsNodeNameHelper.GetMemberNameForFieldOrProperty(destinationType.GetProperty("Value"))
            : MethodId(destinationType.GetMethod("Echo"));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TElement")))),
            Member(destinationId, new XElement("summary", explicitCref ? Inheritdoc(sourceId) : new XElement("inheritdoc"))));

        var destination = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: true), destinationId);

        Assert.Equal("TLeft", (string)destination.Element("summary").Element("typeparamref").Attribute("name"));
    }

    [Fact]
    public void Owner_multiple_bindings_do_not_match_a_different_interface_member()
    {
        var sourceId = MethodId(typeof(IXmlOwnerMultiContract<,>).GetMethod("Common"));
        var destinationId = MethodId(typeof(XmlOwnerMultiImplementation<,>).GetMethod("Echo"));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TElement")))),
            Member(destinationId, new XElement("summary", Inheritdoc(sourceId))));

        var exception = Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(xml.Path, includeTestAssembly: true));

        Assert.Contains("ambiguous", exception.Message);
        Assert.Contains(destinationId, exception.Message);
        Assert.Contains("line", exception.Message);
    }

    [Fact]
    public void Owner_multiple_bindings_reject_a_selected_concrete_argument()
    {
        var sourceId = MethodId(typeof(IXmlOwnerMultiContract<,>).GetMethod("Echo"));
        var destinationId = MethodId(typeof(XmlOwnerMultiImplementation<,>).GetMethod("Echo"));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TMarker")))),
            Member(destinationId, new XElement("summary", Inheritdoc(sourceId))));

        var exception = Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(xml.Path, includeTestAssembly: true));

        Assert.Contains("TMarker", exception.Message);
        Assert.Contains("Cannot map", exception.Message);
        Assert.DoesNotContain("ambiguous", exception.Message);
        Assert.Contains(destinationId, exception.Message);
        Assert.Contains("line", exception.Message);
    }

    [Fact]
    public void Owner_multiple_bindings_reach_the_real_swagger_property_schema()
    {
        var sourceId = XmlCommentsNodeNameHelper.GetMemberNameForFieldOrProperty(typeof(IXmlOwnerMultiContract<,>).GetProperty("Value"));
        var destinationId = XmlCommentsNodeNameHelper.GetMemberNameForFieldOrProperty(typeof(XmlOwnerMultiImplementation<,>).GetProperty("Value"));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", "元素 ", new XElement("typeparamref", new XAttribute("name", "TElement")))),
            Member(destinationId, new XElement("summary", new XElement("inheritdoc"))));
        using var provider = CreateStandaloneProvider(options => options.IncludeXmlCommentsFromAssemblies(configuration =>
        {
            configuration.Assemblies.Add(typeof(XmlCommentsTests).Assembly);
            configuration.XmlPaths.Add(xml.Path);
            configuration.IgnoreMissingFiles = true;
        }));
        var repository = new SchemaRepository();
        var schema = provider.GetRequiredService<ISchemaGenerator>().GenerateSchema(typeof(XmlOwnerMultiImplementation<int, string>), repository);
        var model = schema.Reference == null ? schema : repository.Schemas[schema.Reference.Id];

        Assert.Contains("TLeft", model.Properties["value"].Description);
        Assert.DoesNotContain("TElement", model.Properties["value"].Description);
    }

    [Fact]
    public void Owner_generic_reference_cannot_be_shadowed_by_destination_method_parameter()
    {
        var sourceId = MethodId(typeof(XmlOwnerGenericBase<,>).GetMethod("Get"));
        var destinationId = MethodId(typeof(XmlOwnerGenericDestinationShadow<,>).GetMethod("Get"));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TSecond")))),
            Member(destinationId, new XElement("summary", Inheritdoc(sourceId))));

        var exception = Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(xml.Path, includeTestAssembly: true));

        Assert.Contains("TLeft", exception.Message);
        Assert.Contains("shadow", exception.Message);
        Assert.Contains(destinationId, exception.Message);
        Assert.Contains("line", exception.Message);
    }

    [Fact]
    public void Owner_generic_method_scope_takes_precedence_over_a_shadowed_source_type_parameter()
    {
        var sourceId = MethodId(typeof(XmlOwnerGenericSourceShadow<>).GetMethod("Get"));
        var destinationId = MethodId(typeof(XmlOwnerGenericSourceShadowDestination<>).GetMethod("Get"));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "T")))),
            Member(destinationId, new XElement("summary", Inheritdoc(sourceId))));

        var destination = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: true), destinationId);

        Assert.Equal("TCurrent", (string)destination.Element("summary").Element("typeparamref").Attribute("name"));
    }

    [Fact]
    public void Owner_generic_unrecognized_xml_keeps_names_without_reflection()
    {
        var sourceId = MethodId(typeof(XmlOwnerGenericBase<,>).GetMethod("Get"));
        var destinationId = MethodId(typeof(XmlOwnerGenericReordered<,>).GetMethod("Get"));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TFirst")))),
            Member(destinationId, new XElement("summary", Inheritdoc(sourceId))));

        var destination = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: false), destinationId);

        Assert.Equal("TFirst", (string)destination.Element("summary").Element("typeparamref").Attribute("name"));
    }

    [Fact]
    public void Owner_generic_single_reflection_member_keeps_the_original_reference()
    {
        var sourceId = MethodId(typeof(XmlOwnerGenericBase<,>).GetMethod("Get"));
        const string destinationId = "M:XmlOnly.OwnerDestination";
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TFirst")))),
            Member(destinationId, new XElement("summary", Inheritdoc(sourceId))));

        var destination = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: true), destinationId);

        Assert.Equal("TFirst", (string)destination.Element("summary").Element("typeparamref").Attribute("name"));
    }

    [Fact]
    public void Owner_generic_unrecognized_reference_keeps_its_original_name()
    {
        var sourceId = MethodId(typeof(XmlOwnerGenericBase<,>).GetMethod("Get"));
        var destinationId = MethodId(typeof(XmlOwnerGenericReordered<,>).GetMethod("Get"));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "Unknown")))),
            Member(destinationId, new XElement("summary", Inheritdoc(sourceId))));

        var destination = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: true), destinationId);

        Assert.Equal("Unknown", (string)destination.Element("summary").Element("typeparamref").Attribute("name"));
    }

    [Fact]
    public void Owner_generic_explicit_field_references_follow_inherited_arguments()
    {
        var sourceField = typeof(XmlOwnerGenericBase<,>).GetField("Field", BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
        var destinationField = typeof(XmlOwnerGenericReordered<,>).GetField("Field", BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
        var sourceId = XmlCommentsNodeNameHelper.GetMemberNameForFieldOrProperty(sourceField);
        var destinationId = XmlCommentsNodeNameHelper.GetMemberNameForFieldOrProperty(destinationField);
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TFirst")))),
            Member(destinationId, new XElement("summary", Inheritdoc(sourceId))));

        var destination = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: true), destinationId);

        Assert.Equal("TRight", (string)destination.Element("summary").Element("typeparamref").Attribute("name"));
    }

    [Fact]
    public void Owner_generic_method_reference_can_shadow_destination_owner_parameter()
    {
        var sourceId = MethodId(typeof(XmlOwnerGenericBase<,>).GetMethod("Get"));
        var destinationId = MethodId(typeof(XmlOwnerGenericDestinationShadow<,>).GetMethod("Get"));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TMethod")))),
            Member(destinationId, new XElement("summary", Inheritdoc(sourceId))));

        var destination = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: true), destinationId);

        Assert.Equal("TLeft", (string)destination.Element("summary").Element("typeparamref").Attribute("name"));
    }

    [Fact]
    public void Owner_generic_unrelated_members_do_not_guess_renamed_type_parameters_by_position()
    {
        var sourceId = MethodId(typeof(XmlOwnerGenericUnrelatedSource<>).GetMethod("Get"));
        var destinationId = MethodId(typeof(XmlOwnerGenericUnrelatedDestination<>).GetMethod("Get"));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TSource")))),
            Member(destinationId, new XElement("summary", Inheritdoc(sourceId))));

        var exception = Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(xml.Path, includeTestAssembly: true));

        Assert.Contains("TSource", exception.Message);
        Assert.Contains("Cannot map", exception.Message);
        Assert.Contains(destinationId, exception.Message);
        Assert.Contains("line", exception.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Owner_generic_reference_renames_are_charged_before_copying(bool memberLevel)
    {
        var assembly = System.Reflection.Emit.AssemblyBuilder.DefineDynamicAssembly(
            new AssemblyName("XmlOwnerBudget" + Guid.NewGuid().ToString("N")), System.Reflection.Emit.AssemblyBuilderAccess.Run);
        var module = assembly.DefineDynamicModule("XmlOwnerBudget");
        var sourceType = module.DefineType("OwnerSource", TypeAttributes.Public);
        var sourceArgument = sourceType.DefineGenericParameters("T")[0];
        var sourceMethod = sourceType.DefineMethod("Get", MethodAttributes.Public | MethodAttributes.Virtual, typeof(void), Type.EmptyTypes);
        sourceMethod.GetILGenerator().Emit(System.Reflection.Emit.OpCodes.Ret);
        var createdSource = sourceType.CreateType();
        var destinationType = module.DefineType("OwnerDestination", TypeAttributes.Public);
        var destinationArgument = destinationType.DefineGenericParameters(new string('y', 10000))[0];
        destinationType.SetParent(createdSource.MakeGenericType(destinationArgument));
        var destinationMethod = destinationType.DefineMethod("Get", MethodAttributes.Public | MethodAttributes.Virtual, typeof(void), Type.EmptyTypes);
        destinationMethod.GetILGenerator().Emit(System.Reflection.Emit.OpCodes.Ret);
        var createdDestination = destinationType.CreateType();
        var sourceId = MethodId(createdSource.GetMethod("Get"));
        var destinationId = MethodId(createdDestination.GetMethod("Get"));
        var references = Enumerable.Range(0, 410).Select(_ => new XElement("typeparamref", new XAttribute("name", sourceArgument.Name)));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", references)),
            Member(destinationId, memberLevel ? Inheritdoc(sourceId) : new XElement("summary", Inheritdoc(sourceId))));
        var options = new SwaggerXmlCommentsOptions { IgnoreMissingFiles = true };
        options.Assemblies.Add(assembly);
        options.XmlPaths.Add(xml.Path);

        var exception = Assert.Throws<InvalidOperationException>(() => XmlCommentsDocumentBuilder.CreateXPathDocument(options.Snapshot()));

        Assert.Contains("inheritdoc expansion", exception.Message);
        Assert.Contains("character", exception.Message);
        Assert.Contains(destinationId, exception.Message);
        Assert.Contains("line", exception.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Additional_inherited_generic_types_follow_actual_reordered_arguments(bool memberLevel)
    {
        var sourceId = TypeId(typeof(XmlGenericInheritanceBase<,>));
        var destinationId = TypeId(typeof(XmlGenericReordered<,>));
        var inherited = memberLevel
            ? new[] { new XElement("inheritdoc") }
            : new[]
            {
                new XElement("typeparam", new XAttribute("name", "TLeft"), new XElement("inheritdoc")),
                new XElement("typeparam", new XAttribute("name", "TRight"), new XElement("inheritdoc"))
            };
        using var xml = new TempXmlFile(
            Member(sourceId,
                new XElement("typeparam", new XAttribute("name", "TFirst"), "第一个 ",
                    new XElement("typeparamref", new XAttribute("name", "TFirst"))),
                new XElement("typeparam", new XAttribute("name", "TSecond"), "第二个 ",
                    new XElement("typeparamref", new XAttribute("name", "TSecond")))),
            Member(destinationId, inherited));

        var destination = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: true), destinationId);
        var left = destination.Elements("typeparam").Single(element => (string)element.Attribute("name") == "TLeft");
        var right = destination.Elements("typeparam").Single(element => (string)element.Attribute("name") == "TRight");

        Assert.Equal("第二个", left.Value.Trim());
        Assert.Equal("TLeft", (string)left.Element("typeparamref").Attribute("name"));
        Assert.Equal("第一个", right.Value.Trim());
        Assert.Equal("TRight", (string)right.Element("typeparamref").Attribute("name"));
    }

    [Fact]
    public void Additional_inherited_generic_types_select_the_unclosed_argument()
    {
        var sourceId = TypeId(typeof(XmlGenericInheritanceBase<,>));
        var destinationId = TypeId(typeof(XmlGenericClosed<>));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("typeparam", new XAttribute("name", "TFirst"), "已闭合"),
                new XElement("typeparam", new XAttribute("name", "TSecond"), "未闭合 ",
                    new XElement("typeparamref", new XAttribute("name", "TSecond")))),
            Member(destinationId, new XElement("typeparam", new XAttribute("name", "TLeft"), new XElement("inheritdoc"))));

        var parameter = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: true), destinationId).Element("typeparam");

        Assert.Equal("未闭合", parameter.Value.Trim());
        Assert.Equal("TLeft", (string)parameter.Element("typeparamref").Attribute("name"));
    }

    [Fact]
    public void Additional_member_inheritdoc_omits_sections_for_closed_type_arguments()
    {
        var sourceId = TypeId(typeof(XmlGenericInheritanceBase<,>));
        var destinationId = TypeId(typeof(XmlGenericClosed<>));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("typeparam", new XAttribute("name", "TFirst"), "已闭合"),
                new XElement("typeparam", new XAttribute("name", "TSecond"), "未闭合")),
            Member(destinationId, new XElement("inheritdoc")));

        var parameter = Assert.Single(ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: true), destinationId).Elements("typeparam"));

        Assert.Equal("TLeft", (string)parameter.Attribute("name"));
        Assert.Equal("未闭合", parameter.Value.Trim());
    }

    [Fact]
    public void Additional_inherited_reference_to_a_closed_type_argument_fails_with_a_location()
    {
        var sourceId = TypeId(typeof(XmlGenericInheritanceBase<,>));
        var destinationId = TypeId(typeof(XmlGenericClosed<>));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TFirst")))),
            Member(destinationId, new XElement("summary", new XElement("inheritdoc"))));

        var exception = Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(xml.Path, includeTestAssembly: true));

        Assert.Contains("TFirst", exception.Message);
        Assert.Contains("Cannot map", exception.Message);
        Assert.Contains(destinationId, exception.Message);
        Assert.Contains("line", exception.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Additional_inherited_type_parameter_with_multiple_sources_is_rejected(bool memberLevel)
    {
        var sourceId = TypeId(typeof(XmlGenericInheritanceBase<,>));
        var destinationId = TypeId(typeof(XmlGenericAmbiguous<>));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("typeparam", new XAttribute("name", "TFirst"), "第一个"),
                new XElement("typeparam", new XAttribute("name", "TSecond"), "第二个")),
            Member(destinationId, memberLevel ? new XElement("inheritdoc") :
                new XElement("typeparam", new XAttribute("name", "TLeft"), new XElement("inheritdoc"))));

        var exception = Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(xml.Path, includeTestAssembly: true));

        Assert.Contains("typeparam", exception.Message);
        Assert.Contains(destinationId, exception.Message);
        Assert.Contains("line", exception.Message);
    }

    [Fact]
    public void Additional_multiple_bindings_of_the_same_generic_interface_are_rejected()
    {
        var sourceId = TypeId(typeof(IXmlGenericMultipleContract<>));
        var destinationId = TypeId(typeof(XmlGenericMultipleBindings));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "T")))),
            Member(destinationId, new XElement("summary", new XElement("inheritdoc"))));

        var exception = Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(xml.Path, includeTestAssembly: true));

        Assert.Contains("ambiguous", exception.Message);
        Assert.Contains(destinationId, exception.Message);
        Assert.Contains("line", exception.Message);
    }

    [Fact]
    public void Additional_nested_generic_parameter_with_shadowed_source_name_is_ambiguous()
    {
        var sourceId = TypeId(typeof(XmlGenericShadowing<>.Inner<>));
        var destinationId = TypeId(typeof(XmlGenericTypeDestination<,>));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("typeparam", new XAttribute("name", "T"), "无法区分")),
            Member(destinationId, new XElement("typeparam", new XAttribute("name", "TSecond"), Inheritdoc(sourceId))));

        var exception = Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(xml.Path, includeTestAssembly: true));

        Assert.Contains("ambiguous", exception.Message);
        Assert.Contains(destinationId, exception.Message);
        Assert.Contains("line", exception.Message);
    }

    [Fact]
    public void Additional_xml_only_type_parameters_match_names_instead_of_source_order()
    {
        const string sourceId = "M:XmlOnly.GenericSource";
        const string destinationId = "M:XmlOnly.GenericDestination";
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("typeparam", new XAttribute("name", "T"), "源 T"),
                new XElement("typeparam", new XAttribute("name", "U"), "源 U")),
            Member(destinationId, new XElement("typeparam", new XAttribute("name", "U"), Inheritdoc(sourceId)),
                new XElement("typeparam", new XAttribute("name", "T"), Inheritdoc(sourceId))));

        var destination = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: false), destinationId);

        Assert.Equal("源 U", destination.Elements("typeparam").Single(element => (string)element.Attribute("name") == "U").Value.Trim());
        Assert.Equal("源 T", destination.Elements("typeparam").Single(element => (string)element.Attribute("name") == "T").Value.Trim());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Additional_type_parameter_inheritdoc_does_not_guess_for_nongeneric_methods(bool nongenericSource)
    {
        var sourceType = nongenericSource ? typeof(XmlCommentsResponseSource) : typeof(XmlGenericMethodSource);
        var destinationType = nongenericSource ? typeof(XmlGenericMethodDestination) : typeof(XmlCommentsResponseDestination);
        var sourceId = MethodId(sourceType.GetMethod("Get"));
        var destinationId = MethodId(destinationType.GetMethod("Get"));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("typeparam", new XAttribute("name", "TFirst"), "源类型")),
            Member(destinationId, new XElement("typeparam", new XAttribute("name", "TFirst"), Inheritdoc(sourceId))));

        var exception = Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(xml.Path, includeTestAssembly: true));

        Assert.Contains("<typeparam>", exception.Message);
        Assert.Contains("found 0", exception.Message);
        Assert.Contains("line", exception.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Additional_type_parameter_reference_renames_are_charged_before_copying(bool memberLevel)
    {
        var assembly = System.Reflection.Emit.AssemblyBuilder.DefineDynamicAssembly(
            new AssemblyName("XmlTypeRefBudget" + Guid.NewGuid().ToString("N")), System.Reflection.Emit.AssemblyBuilderAccess.Run);
        var module = assembly.DefineDynamicModule("XmlTypeRefBudget");
        var sourceId = MethodId(CreateBudgetMethod(module, "Source", new[] { "T" }, true));
        var destinationId = MethodId(CreateBudgetMethod(module, "Destination", new[] { new string('y', 10000) }, true));
        var references = Enumerable.Range(0, 410).Select(_ => new XElement("typeparamref", new XAttribute("name", "T")));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", references)),
            Member(destinationId, memberLevel ? Inheritdoc(sourceId) : new XElement("summary", Inheritdoc(sourceId))));
        var options = new SwaggerXmlCommentsOptions { IgnoreMissingFiles = true };
        options.Assemblies.Add(assembly);
        options.XmlPaths.Add(xml.Path);

        var exception = Assert.Throws<InvalidOperationException>(() => XmlCommentsDocumentBuilder.CreateXPathDocument(options.Snapshot()));

        Assert.Contains("inheritdoc expansion", exception.Message);
        Assert.Contains("character", exception.Message);
        Assert.Contains(destinationId, exception.Message);
        Assert.Contains("line", exception.Message);
    }

    [Fact]
    public void Nested_inheritdoc_preserves_local_fragments_xml_markup_and_sources_while_remapping_parameter_references()
    {
        var sourceId = MethodId(typeof(XmlCommentsParameterSource).GetMethod(nameof(XmlCommentsParameterSource.Get)));
        var destinationId = MethodId(typeof(XmlCommentsParameterDestination).GetMethod(nameof(XmlCommentsParameterDestination.Get)));
        using var xml = new TempXmlFile(
            Member(sourceId,
                new XElement("summary", "源摘要 ", new XElement("paramref", new XAttribute("name", "x")),
                    new XElement("see", new XAttribute("cref", "T:System.String")), new XElement("c", "x"), new XCData(" <原文> ")),
                new XElement("param", new XAttribute("name", "x"), "源参数 ", new XElement("paramref", new XAttribute("name", "x"))),
                new XElement("returns", "源返回 ", new XElement("paramref", new XAttribute("name", "x")))),
            Member(destinationId,
                new XElement("summary", "本地前 ", new XElement("paramref", new XAttribute("name", "x")),
                    Inheritdoc(sourceId), " 本地后"),
                new XElement("param", new XAttribute("name", "y"), "参数前 ", Inheritdoc(sourceId), " 参数后"),
                new XElement("returns", "返回前 ", Inheritdoc(sourceId), " 返回后")));

        var document = CreateMergedDocument(xml.Path, includeTestAssembly: true);
        var destination = ReadMember(document, destinationId);
        var source = ReadMember(document, sourceId);

        Assert.Equal(new[] { "x", "y" }, destination.Element("summary").Elements("paramref").Select(element => (string)element.Attribute("name")));
        Assert.StartsWith("本地前 ", destination.Element("summary").Value);
        Assert.EndsWith(" 本地后", destination.Element("summary").Value);
        Assert.Equal("T:System.String", (string)destination.Element("summary").Element("see").Attribute("cref"));
        Assert.Equal("x", destination.Element("summary").Element("c").Value);
        Assert.Contains(" <原文> ", destination.Element("summary").Value);
        Assert.Equal("y", (string)destination.Element("param").Attribute("name"));
        Assert.Equal("y", (string)destination.Element("param").Element("paramref").Attribute("name"));
        Assert.Equal("参数前 源参数  参数后", destination.Element("param").Value);
        Assert.Equal("y", (string)destination.Element("returns").Element("paramref").Attribute("name"));
        Assert.Equal("返回前 源返回  返回后", destination.Element("returns").Value);
        Assert.All(source.Descendants("paramref"), element => Assert.Equal("x", (string)element.Attribute("name")));
        Assert.Empty(destination.Descendants("inheritdoc"));
    }

    [Fact]
    public async Task Nested_inheritdoc_is_consumed_by_real_swagger_for_implicit_and_explicit_targets()
    {
        var crefSource = MethodId(typeof(IXmlCommentsCrefSource).GetMethod(nameof(IXmlCommentsCrefSource.Find)));
        using var xml = new TempXmlFile(
            Member(MethodId(typeof(IXmlCommentsContract).GetMethod(nameof(IXmlCommentsContract.Get))),
                new XElement("summary", "接口摘要"),
                new XElement("param", new XAttribute("name", "contractValue"), "接口参数")),
            Member(MethodId(typeof(XmlCommentsBaseController).GetMethod(nameof(XmlCommentsBaseController.Get))),
                new XElement("summary", "基类摘要"),
                new XElement("param", new XAttribute("name", "sourceId"), "基类参数")),
            Member(crefSource, new XElement("summary", "指定摘要"),
                new XElement("param", new XAttribute("name", "crefValue"), "指定参数")),
            Member(MethodId(typeof(XmlCommentsInterfaceController).GetMethod(nameof(XmlCommentsInterfaceController.Get))),
                new XElement("summary", "前 ", new XElement("inheritdoc"), " 后"),
                new XElement("param", new XAttribute("name", "implementationValue"), "前 ", new XElement("inheritdoc"), " 后")),
            Member(MethodId(typeof(XmlCommentsDerivedController).GetMethod(nameof(XmlCommentsDerivedController.Get))),
                new XElement("summary", "前 ", new XElement("inheritdoc"), " 后"),
                new XElement("param", new XAttribute("name", "currentId"), "前 ", new XElement("inheritdoc"), " 后")),
            Member(MethodId(typeof(XmlCommentsCrefController).GetMethod(nameof(XmlCommentsCrefController.Find))),
                new XElement("summary", "前 ", Inheritdoc(crefSource), " 后"),
                new XElement("param", new XAttribute("name", "currentValue"), "前 ", Inheritdoc(crefSource), " 后")));

        var document = await GenerateDocumentAsync(xml.Path);

        AssertOperation(document, "/xml-comments-interface", "前 接口摘要 后", "implementationValue", "前 接口参数 后");
        AssertOperation(document, "/xml-comments-base", "前 基类摘要 后", "currentId", "前 基类参数 后");
        AssertOperation(document, "/xml-comments-cref", "前 指定摘要 后", "currentValue", "前 指定参数 后");
    }

    [Fact]
    public void Nested_xml_only_inheritdoc_matches_parameter_names_instead_of_xml_order()
    {
        const string sourceId = "M:XmlOnly.Source";
        const string destinationId = "M:XmlOnly.Destination";
        using var xml = new TempXmlFile(
            Member(sourceId,
                new XElement("summary", new XElement("paramref", new XAttribute("name", "x"))),
                new XElement("param", new XAttribute("name", "x"), "源 x"),
                new XElement("param", new XAttribute("name", "y"), "源 y")),
            Member(destinationId,
                new XElement("summary", Inheritdoc(sourceId)),
                new XElement("param", new XAttribute("name", "y"), Inheritdoc(sourceId)),
                new XElement("param", new XAttribute("name", "x"), Inheritdoc(sourceId))));

        var destination = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: false), destinationId);

        Assert.Equal("源 y", destination.Elements("param").Single(element => (string)element.Attribute("name") == "y").Value.Trim());
        Assert.Equal("源 x", destination.Elements("param").Single(element => (string)element.Attribute("name") == "x").Value.Trim());
        Assert.Equal("x", (string)destination.Element("summary").Element("paramref").Attribute("name"));
    }

    [Fact]
    public void Nested_xml_only_inheritdoc_does_not_guess_renamed_parameters()
    {
        const string sourceId = "M:XmlOnly.Source";
        const string destinationId = "M:XmlOnly.Destination";
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("param", new XAttribute("name", "x"), "源 x")),
            Member(destinationId, new XElement("param", new XAttribute("name", "y"), Inheritdoc(sourceId))));

        var exception = Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(xml.Path, includeTestAssembly: false));

        Assert.Contains("<param>", exception.Message);
        Assert.Contains("'y'", exception.Message);
        Assert.Contains("found 0", exception.Message);
        Assert.Contains(sourceId, exception.Message);
        Assert.Contains(destinationId, exception.Message);
        Assert.Contains("line", exception.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Nested_reflected_parameter_inheritdoc_does_not_fall_back_to_xml_names_for_parameterless_methods(bool parameterlessSource)
    {
        var sourceType = parameterlessSource ? typeof(XmlCommentsResponseSource) : typeof(XmlCommentsParameterSource);
        var destinationType = parameterlessSource ? typeof(XmlCommentsParameterDestination) : typeof(XmlCommentsResponseDestination);
        var sourceId = MethodId(sourceType.GetMethod("Get"));
        var destinationId = MethodId(destinationType.GetMethod("Get"));
        var parameterName = parameterlessSource ? "y" : "x";
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("param", new XAttribute("name", parameterName), "源参数")),
            Member(destinationId, new XElement("param", new XAttribute("name", parameterName), Inheritdoc(sourceId))));

        var exception = Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(xml.Path, includeTestAssembly: true));

        Assert.Contains("<param>", exception.Message);
        Assert.Contains("found 0", exception.Message);
        Assert.Contains(sourceId, exception.Message);
        Assert.Contains(destinationId, exception.Message);
        Assert.Contains("line", exception.Message);
    }

    [Theory]
    [InlineData("summary", 0)]
    [InlineData("summary", 2)]
    [InlineData("param", 0)]
    [InlineData("param", 2)]
    [InlineData("returns", 0)]
    [InlineData("returns", 2)]
    public void Nested_inheritdoc_requires_one_matching_source_section(string sectionName, int count)
    {
        const string sourceId = "M:XmlOnly.Source";
        const string destinationId = "M:XmlOnly.Destination";
        var sourceSections = Enumerable.Range(0, count).Select(_ => new XElement(sectionName,
            sectionName == "param" ? new XAttribute("name", "x") : null, "源节"));
        using var xml = new TempXmlFile(
            Member(sourceId, sourceSections),
            Member(destinationId, new XElement(sectionName,
                sectionName == "param" ? new XAttribute("name", "x") : null, Inheritdoc(sourceId))));

        var exception = Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(xml.Path, includeTestAssembly: false));

        Assert.Contains("<" + sectionName + ">", exception.Message);
        Assert.Contains("found " + count, exception.Message);
        Assert.Contains(sourceId, exception.Message);
        Assert.Contains(destinationId, exception.Message);
        Assert.Contains("file", exception.Message);
        Assert.Contains("line", exception.Message);
    }

    [Fact]
    public void Member_inheritdoc_remaps_parameter_references_in_copied_sections_only()
    {
        var sourceId = MethodId(typeof(XmlCommentsParameterSource).GetMethod(nameof(XmlCommentsParameterSource.Get)));
        var destinationId = MethodId(typeof(XmlCommentsParameterDestination).GetMethod(nameof(XmlCommentsParameterDestination.Get)));
        using var xml = new TempXmlFile(
            Member(sourceId,
                new XElement("summary", new XElement("paramref", new XAttribute("name", "x"))),
                new XElement("param", new XAttribute("name", "x"), new XElement("paramref", new XAttribute("name", "x"))),
                new XElement("returns", new XElement("paramref", new XAttribute("name", "x")))),
            Member(destinationId,
                new XElement("remarks", new XElement("paramref", new XAttribute("name", "x"))),
                Inheritdoc(sourceId)));

        var document = CreateMergedDocument(xml.Path, includeTestAssembly: true);
        var destination = ReadMember(document, destinationId);

        Assert.All(new[] { "summary", "param", "returns" }, section =>
            Assert.Equal("y", (string)destination.Element(section).Element("paramref").Attribute("name")));
        Assert.Equal("y", (string)destination.Element("param").Attribute("name"));
        Assert.Equal("x", (string)destination.Element("remarks").Element("paramref").Attribute("name"));
        Assert.All(ReadMember(document, sourceId).Descendants("paramref"), element => Assert.Equal("x", (string)element.Attribute("name")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Inheritdoc_parameter_name_swaps_map_each_copied_reference_once(bool nested)
    {
        var sourceId = MethodId(typeof(XmlCommentsSwappedParameterSource).GetMethod(nameof(XmlCommentsSwappedParameterSource.Get)));
        var destinationId = MethodId(typeof(XmlCommentsSwappedParameterDestination).GetMethod(nameof(XmlCommentsSwappedParameterDestination.Get)));
        var sourceSummary = new XElement("summary", new XElement("paramref", new XAttribute("name", "a")),
            new XElement("paramref", new XAttribute("name", "b")));
        var destinationContent = nested
            ? new[]
            {
                new XElement("summary", "本地 ", new XElement("paramref", new XAttribute("name", "a")), Inheritdoc(sourceId)),
                new XElement("param", new XAttribute("name", "b"), "参数 ", Inheritdoc(sourceId)),
                new XElement("param", new XAttribute("name", "a"), "参数 ", Inheritdoc(sourceId))
            }
            : new[] { Inheritdoc(sourceId) };
        using var xml = new TempXmlFile(
            Member(sourceId, sourceSummary,
                new XElement("param", new XAttribute("name", "a"), "源 a ", new XElement("paramref", new XAttribute("name", "a")),
                    new XElement("paramref", new XAttribute("name", "b"))),
                new XElement("param", new XAttribute("name", "b"), "源 b ", new XElement("paramref", new XAttribute("name", "a")),
                    new XElement("paramref", new XAttribute("name", "b")))),
            Member(destinationId, destinationContent));

        var document = CreateMergedDocument(xml.Path, includeTestAssembly: true);
        var destination = ReadMember(document, destinationId);

        Assert.Equal(nested ? new[] { "a", "b", "a" } : new[] { "b", "a" },
            destination.Element("summary").Elements("paramref").Select(element => (string)element.Attribute("name")));
        foreach (var parameter in destination.Elements("param"))
        {
            Assert.Equal(new[] { "b", "a" }, parameter.Elements("paramref").Select(element => (string)element.Attribute("name")));
            var sourceName = (string)parameter.Attribute("name") == "b" ? "a" : "b";
            Assert.Equal((nested ? "参数 " : string.Empty) + "源 " + sourceName, parameter.Value.Trim());
        }
        Assert.Equal(new[] { "a", "b" }, ReadMember(document, sourceId).Element("summary").Elements("paramref").Select(element => (string)element.Attribute("name")));
    }

    [Fact]
    public void Nested_and_member_inheritdoc_compose_chained_sources_without_overwriting_local_sections()
    {
        var sourceId = MethodId(typeof(XmlCommentsParameterSource).GetMethod(nameof(XmlCommentsParameterSource.Get)));
        var bridgeId = MethodId(typeof(XmlCommentsParameterDestination).GetMethod(nameof(XmlCommentsParameterDestination.Get)));
        var destinationId = MethodId(typeof(XmlCommentsCrefController).GetMethod(nameof(XmlCommentsCrefController.Find)));
        using var xml = new TempXmlFile(
            Member(sourceId,
                new XElement("summary", "根摘要", new XElement("paramref", new XAttribute("name", "x"))),
                new XElement("param", new XAttribute("name", "x"), "根参数", new XElement("paramref", new XAttribute("name", "x"))),
                new XElement("returns", "根返回", new XElement("paramref", new XAttribute("name", "x"))),
                new XElement("response", new XAttribute("code", "200"), "源 200"),
                new XElement("response", new XAttribute("code", "400"), "源 400")),
            Member(bridgeId, Inheritdoc(sourceId),
                new XElement("summary", "桥前 ", Inheritdoc(sourceId), " 桥后"),
                new XElement("param", new XAttribute("name", "y"), "桥参数 ", Inheritdoc(sourceId))),
            Member(destinationId, Inheritdoc(bridgeId),
                new XElement("summary", "本地前 ", Inheritdoc(bridgeId), " 本地后"),
                new XElement("param", new XAttribute("name", "currentValue"), "本地参数 ", Inheritdoc(bridgeId)),
                new XElement("response", new XAttribute("code", "200"), "本地 200")));

        var document = CreateMergedDocument(xml.Path, includeTestAssembly: true);
        var destination = ReadMember(document, destinationId);

        Assert.Equal("本地前 桥前 根摘要 桥后 本地后", destination.Element("summary").Value);
        Assert.Equal("本地参数 桥参数 根参数", destination.Element("param").Value);
        Assert.All(destination.Descendants("paramref"), element => Assert.Equal("currentValue", (string)element.Attribute("name")));
        Assert.Equal("根返回", destination.Element("returns").Value);
        Assert.Equal("本地 200", destination.Elements("response").Single(element => (string)element.Attribute("code") == "200").Value);
        Assert.Equal("源 400", destination.Elements("response").Single(element => (string)element.Attribute("code") == "400").Value);
        Assert.All(ReadMember(document, bridgeId).Descendants("paramref"), element => Assert.Equal("y", (string)element.Attribute("name")));
        Assert.All(ReadMember(document, sourceId).Descendants("paramref"), element => Assert.Equal("x", (string)element.Attribute("name")));
    }

    [Theory]
    [InlineData("summary", "select")]
    [InlineData("summary", "path")]
    [InlineData("param", "select")]
    [InlineData("param", "path")]
    [InlineData("returns", "select")]
    [InlineData("returns", "path")]
    public void Nested_inheritdoc_selectors_remain_unsupported(string section, string attributeName)
    {
        using var xml = new TempXmlFile(Member("M:XmlOnly.Destination", new XElement(section,
            new XElement("inheritdoc", new XAttribute(attributeName, "//summary")))));

        var exception = Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(xml.Path, includeTestAssembly: false));

        Assert.Contains($"selector '{attributeName}'", exception.Message);
        Assert.Contains("file", exception.Message);
        Assert.Contains("line", exception.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Nested_inheritdoc_content_remains_unsupported(bool childElement)
    {
        using var xml = new TempXmlFile(Member("M:XmlOnly.Destination", new XElement("summary",
            new XElement("inheritdoc", childElement ? new XElement("c", "text") : "text"))));

        var exception = Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(xml.Path, includeTestAssembly: false));

        Assert.Contains("content of <inheritdoc> is not supported", exception.Message);
        Assert.Contains("line", exception.Message);
    }

    [Fact]
    public void All_inheritdoc_placeholders_are_validated_before_resolving_any_target()
    {
        using var xml = new TempXmlFile(Member("M:XmlOnly.Destination", Inheritdoc("M:Missing.Target"),
            new XElement("summary", new XElement("inheritdoc", new XAttribute("path", "//summary")))));

        var exception = Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(xml.Path, includeTestAssembly: false));

        Assert.Contains("selector 'path'", exception.Message);
        Assert.DoesNotContain("was not found", exception.Message);
        Assert.Contains("line", exception.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Nested_and_mixed_inheritdoc_cycles_keep_the_existing_member_cycle_diagnostic(bool memberLevel)
    {
        const string first = "M:XmlOnly.First";
        const string second = "M:XmlOnly.Second";
        using var xml = new TempXmlFile(
            Member(first, new XElement("summary", Inheritdoc(second))),
            Member(second, memberLevel ? Inheritdoc(first) : new XElement("summary", Inheritdoc(first))));

        var exception = Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(xml.Path, includeTestAssembly: false));

        Assert.Contains("Circular inheritdoc", exception.Message);
        Assert.Contains(first, exception.Message);
        Assert.Contains(second, exception.Message);
        Assert.Contains("line", exception.Message);
    }

    [Fact]
    public void Nested_missing_cref_target_keeps_the_existing_member_and_location_diagnostic()
    {
        using var xml = new TempXmlFile(Member("M:XmlOnly.Destination", new XElement("returns", Inheritdoc("M:Missing.Target"))));

        var exception = Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(xml.Path, includeTestAssembly: false));

        Assert.Contains("M:Missing.Target", exception.Message);
        Assert.Contains("M:XmlOnly.Destination", exception.Message);
        Assert.Contains("line", exception.Message);
    }

    [Fact]
    public void Disabled_inheritdoc_resolution_keeps_nested_placeholders_unchanged()
    {
        using var xml = new TempXmlFile(Member("M:XmlOnly.Destination", new XElement("summary", Inheritdoc("M:Missing.Target"))));
        var options = CreateOptions(xml.Path);
        options.ResolveInheritdoc = false;

        var document = XmlCommentsDocumentBuilder.CreateXPathDocument(options.Snapshot());

        Assert.Equal("M:Missing.Target", (string)ReadMember(document, "M:XmlOnly.Destination").Element("summary").Element("inheritdoc").Attribute("cref"));
    }

    [Fact]
    public void Inheritdoc_limits_repeated_nested_expansion_before_copying_an_unbounded_tree()
    {
        var members = new System.Collections.Generic.List<XElement>
        {
            Member("M:Budget.0", new XElement("summary", new XElement("c")))
        };
        for (var index = 1; index <= 16; index++)
        {
            var source = $"M:Budget.{index - 1}";
            members.Add(Member($"M:Budget.{index}", new XElement("summary", Inheritdoc(source), Inheritdoc(source))));
        }
        using var xml = new TempXmlFile(members.ToArray());

        var exception = Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(xml.Path, includeTestAssembly: false));

        Assert.Contains("inheritdoc expansion", exception.Message);
        Assert.Contains("node", exception.Message);
        Assert.Contains("M:Budget.", exception.Message);
        Assert.Contains("file", exception.Message);
        Assert.Contains("line", exception.Message);
    }

    [Fact]
    public void Inheritdoc_limits_share_character_budget_across_nested_and_member_copies()
    {
        using var xml = new TempXmlFile(
            Member("M:Budget.Source", new XElement("summary", new string('x', 2_100_000))),
            Member("M:Budget.Nested", new XElement("summary", Inheritdoc("M:Budget.Source"))),
            Member("M:Budget.Member", Inheritdoc("M:Budget.Nested")));

        var exception = Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(xml.Path, includeTestAssembly: false));

        Assert.Contains("inheritdoc expansion", exception.Message);
        Assert.Contains("character", exception.Message);
        Assert.Contains("M:Budget.Member", exception.Message);
        Assert.Contains("file", exception.Message);
        Assert.Contains("line", exception.Message);
    }

    [Fact]
    public void Inheritdoc_limits_deep_unresolved_chains_with_a_locatable_diagnostic()
    {
        var members = Enumerable.Range(0, 130)
            .Select(index => Member($"M:Depth.{index}", new XElement("summary",
                index == 129 ? (object)"leaf" : Inheritdoc($"M:Depth.{index + 1}"))))
            .ToArray();
        using var xml = new TempXmlFile(members);

        var exception = Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(xml.Path, includeTestAssembly: false));

        Assert.Contains("inheritdoc", exception.Message);
        Assert.Contains("depth", exception.Message);
        Assert.Contains("M:Depth.", exception.Message);
        Assert.Contains("file", exception.Message);
        Assert.Contains("line", exception.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Inheritdoc_limits_include_parameter_names_after_reflection_remapping(bool memberLevel)
    {
        var assembly = System.Reflection.Emit.AssemblyBuilder.DefineDynamicAssembly(
            new AssemblyName("XmlBudget" + Guid.NewGuid().ToString("N")), System.Reflection.Emit.AssemblyBuilderAccess.Run);
        var module = assembly.DefineDynamicModule("XmlBudget");
        var sourceMethod = CreateBudgetMethod(module, "Source", "a");
        var destinationMethod = CreateBudgetMethod(module, "Destination", new string('y', 10000));
        var sourceId = MethodId(sourceMethod);
        var destinationId = MethodId(destinationMethod);
        var references = Enumerable.Range(0, 500).Select(_ => new XElement("paramref", new XAttribute("name", "a")));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", references)),
            Member(destinationId, memberLevel ? Inheritdoc(sourceId) : new XElement("summary", Inheritdoc(sourceId))));
        var options = new SwaggerXmlCommentsOptions { IgnoreMissingFiles = true };
        options.Assemblies.Add(assembly);
        options.XmlPaths.Add(xml.Path);

        var exception = Assert.Throws<InvalidOperationException>(() => XmlCommentsDocumentBuilder.CreateXPathDocument(options.Snapshot()));

        Assert.Contains("inheritdoc expansion", exception.Message);
        Assert.Contains("character", exception.Message);
        Assert.Contains(destinationId, exception.Message);
        Assert.Contains("line", exception.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Inheritdoc_limits_include_member_parameter_or_typeparameter_names_after_mapping(bool generic)
    {
        var assembly = System.Reflection.Emit.AssemblyBuilder.DefineDynamicAssembly(
            new AssemblyName("XmlRootBudget" + Guid.NewGuid().ToString("N")), System.Reflection.Emit.AssemblyBuilderAccess.Run);
        var module = assembly.DefineDynamicModule("XmlRootBudget");
        var sourceNames = Enumerable.Range(0, 410).Select(index => "a" + index).ToArray();
        var longPrefix = new string('y', 10000);
        var destinationNames = Enumerable.Range(0, 410).Select(index => longPrefix + index).ToArray();
        var sourceId = MethodId(CreateBudgetMethod(module, "SourceMany", sourceNames, generic));
        var destinationId = MethodId(CreateBudgetMethod(module, "DestinationMany", destinationNames, generic));
        var sectionName = generic ? "typeparam" : "param";
        using var xml = new TempXmlFile(
            Member(sourceId, sourceNames.Select(name => new XElement(sectionName, new XAttribute("name", name), "doc"))),
            Member(destinationId, Inheritdoc(sourceId)));
        var options = new SwaggerXmlCommentsOptions { IgnoreMissingFiles = true };
        options.Assemblies.Add(assembly);
        options.XmlPaths.Add(xml.Path);

        var exception = Assert.Throws<InvalidOperationException>(() => XmlCommentsDocumentBuilder.CreateXPathDocument(options.Snapshot()));

        Assert.Contains("inheritdoc expansion", exception.Message);
        Assert.Contains("character", exception.Message);
        Assert.Contains(destinationId, exception.Message);
    }

    private static MethodInfo CreateBudgetMethod(System.Reflection.Emit.ModuleBuilder module, string typeName, string parameterName)
    {
        var type = module.DefineType(typeName, TypeAttributes.Public);
        var method = type.DefineMethod("Get", MethodAttributes.Public | MethodAttributes.Static,
            typeof(void), new[] { typeof(string) });
        method.DefineParameter(1, ParameterAttributes.None, parameterName);
        method.GetILGenerator().Emit(System.Reflection.Emit.OpCodes.Ret);
        return type.CreateType().GetMethod("Get");
    }

    private static MethodInfo CreateBudgetMethod(System.Reflection.Emit.ModuleBuilder module, string typeName, string[] names, bool generic)
    {
        var type = module.DefineType(typeName, TypeAttributes.Public);
        var arguments = generic ? Type.EmptyTypes : Enumerable.Repeat(typeof(string), names.Length).ToArray();
        var method = type.DefineMethod("Get", MethodAttributes.Public | MethodAttributes.Static, typeof(void), arguments);
        if (generic)
            method.DefineGenericParameters(names);
        else
            for (var index = 0; index < names.Length; index++)
                method.DefineParameter(index + 1, ParameterAttributes.None, names[index]);
        method.GetILGenerator().Emit(System.Reflection.Emit.OpCodes.Ret);
        return type.CreateType().GetMethod("Get");
    }

    private static XElement Inheritdoc(string source) => new("inheritdoc", new XAttribute("cref", source));

    private static XElement ReadMember(XPathDocument document, string name)
    {
        using var reader = document.CreateNavigator().SelectSingleNode($"/doc/members/member[@name='{name}']").ReadSubtree();
        return XElement.Load(reader);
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

public sealed class XmlCommentsSwappedParameterSource
{
    public string Get(string a, string b) => a + b;
}

public sealed class XmlCommentsSwappedParameterDestination
{
    public string Get(string b, string a) => a + b;
}

public sealed class XmlGenericMethodSource
{
    public void Get<TFirst, TSecond>() { }
}

public sealed class XmlGenericMethodDestination
{
    public void Get<TSecond, TFirst>() { }
}

public sealed class XmlGenericContainerSource<TContainer>
{
    public void Get<TSource>() { }
}

public sealed class XmlGenericContainerDestination<TContainer>
{
    public void Get<TTarget>() { }
}

public class XmlOwnerGenericBase<TFirst, TSecond>
{
    public object Field;
    public virtual void Get<TMethod>() { }
    public virtual object Value => null;
}

public sealed class XmlOwnerGenericReordered<TLeft, TRight> : XmlOwnerGenericBase<TRight, TLeft>
{
    public new object Field;
    public override void Get<TCurrent>() { }
    public override object Value => null;
}

public class XmlOwnerGenericMiddle<TLeft, TRight> : XmlOwnerGenericBase<TRight, TLeft> { }

public sealed class XmlOwnerGenericTwoLevels<TLeft, TRight> : XmlOwnerGenericMiddle<TRight, TLeft>
{
    public override void Get<TCurrent>() { }
}

public sealed class XmlOwnerGenericClosed<TLeft> : XmlOwnerGenericBase<string, TLeft>
{
    public override void Get<TCurrent>() { }
}

public sealed class XmlOwnerGenericComposite<TLeft> : XmlOwnerGenericBase<System.Collections.Generic.List<TLeft>, TLeft>
{
    public override void Get<TCurrent>() { }
}

public interface IXmlOwnerGenericContract<TFirst, TSecond>
{
    void Get();
    object Value { get; }
}

public sealed class XmlOwnerGenericContractImplementation<TLeft, TRight> : IXmlOwnerGenericContract<TRight, TLeft>
{
    public void Get() { }
    public object Value => null;
}

public sealed class XmlOwnerGenericExplicitContract<TLeft, TRight> : IXmlOwnerGenericContract<TRight, TLeft>
{
    void IXmlOwnerGenericContract<TRight, TLeft>.Get() { }
    object IXmlOwnerGenericContract<TRight, TLeft>.Value => null;
}

public interface IXmlOwnerGenericMultiple<T>
{
    void Get();
}

public sealed class XmlOwnerGenericMultiple : IXmlOwnerGenericMultiple<int>, IXmlOwnerGenericMultiple<string>
{
    public void Get() { }
}

public interface IXmlInterfaceMultiSource<TElement, TMarker>
{
    TElement Echo(TElement sourceValue);
    TElement Value { get; set; }
    TElement this[TElement sourceIndex] { get; set; }
    TMethod Mix<TMethod>(TElement sourceValue, TMethod sourceHint);
    TElement ReturnOnly();
    void ByRef(ref TElement sourceValue);
    TMethod Constrained<TMethod>(TElement sourceValue) where TMethod : class;
    TMethod ConstrainedSame<TMethod>(TElement sourceValue) where TMethod : IComparable<TElement>;
    TMethod ConstrainedMarker<TMethod>(TElement sourceValue) where TMethod : IComparable<TMarker>;
    TMethod ConstrainedUnmanaged<TMethod>(TElement sourceValue) where TMethod : unmanaged;
    TMethod ConstrainedStruct<TMethod>(TElement sourceValue) where TMethod : struct;
    TMethod BothUnmanaged<TMethod>(TElement sourceValue) where TMethod : unmanaged;
    void Shared();
}

public interface IXmlInterfaceMultiLeft<TLeft, TRight> :
    IXmlInterfaceMultiSource<TLeft, int>, IXmlInterfaceMultiSource<TRight, string>
{
    new TLeft Echo(TLeft destinationValue);
    new TLeft Value { get; set; }
    new TLeft this[TLeft destinationIndex] { get; set; }
    new TRenamed Mix<TRenamed>(TLeft destinationValue, TRenamed destinationHint);
    new TLeft ReturnOnly();
    new void ByRef(ref TLeft destinationValue);
    new TRenamed Constrained<TRenamed>(TLeft destinationValue) where TRenamed : struct;
    new TRenamed ConstrainedSame<TRenamed>(TLeft destinationValue) where TRenamed : IComparable<TLeft>;
    new TRenamed ConstrainedMarker<TRenamed>(TLeft destinationValue) where TRenamed : IComparable<TLeft>;
    new TRenamed ConstrainedUnmanaged<TRenamed>(TLeft destinationValue) where TRenamed : struct;
    new TRenamed ConstrainedStruct<TRenamed>(TLeft destinationValue) where TRenamed : unmanaged;
    new TRenamed BothUnmanaged<TRenamed>(TLeft destinationValue) where TRenamed : unmanaged;
    new void Shared();
    void Different(TLeft destinationValue);
}

public interface IXmlInterfaceMultiRight<TLeft, TRight> :
    IXmlInterfaceMultiSource<TLeft, int>, IXmlInterfaceMultiSource<TRight, string>
{
    new TRight Echo(TRight destinationValue);
    new TRight Value { get; set; }
}

public interface IXmlInterfaceMultiOverloadSource<TElement, TMarker>
{
    TElement this[TElement sourceIndex] { get; set; }
    string this[int sourceIndex] { get; set; }
}

public interface IXmlInterfaceMultiOverload<TLeft, TRight> :
    IXmlInterfaceMultiOverloadSource<TLeft, int>, IXmlInterfaceMultiOverloadSource<TRight, string>
{
    new string this[int destinationIndex] { get; set; }
    new TLeft this[TLeft destinationIndex] { get; set; }
}

public interface IXmlInterfaceMultiShapeSource<TElement, TMarker>
{
    TElement this[Dictionary<string, List<TElement[]>> sourceMap, TElement[,] sourceGrid, int[] sourceNumbers] { get; set; }
    TElement this[string sourceIndex, TElement[,] sourceGrid] { set; }
    TElement this[XmlIndexedOuter<TElement>.Inner<string> sourceNested] { get; set; }
}

public interface IXmlInterfaceMultiShape<TLeft, TRight> :
    IXmlInterfaceMultiShapeSource<TLeft, int>, IXmlInterfaceMultiShapeSource<TRight, string>
{
    new TLeft this[Dictionary<string, List<TLeft[]>> destinationMap, TLeft[,] destinationGrid, int[] destinationNumbers] { get; set; }
    new TLeft this[string destinationIndex, TLeft[,] destinationGrid] { set; }
    new TLeft this[XmlIndexedOuter<TLeft>.Inner<string> destinationNested] { get; set; }
}

public class XmlIndexedOuter<T>
{
    public class Inner<TValue> { }
}

public abstract class XmlIndexerBase
{
    public abstract string this[int sourceIndex] { get; set; }
}

public class XmlIndexerDerived : XmlIndexerBase
{
    public override string this[int destinationIndex] { get => ""; set { } }
}

public interface IXmlAImplicitWrong<TElement, TMarker>
{
    string Choose();
    TElement Value { get; }
}

public interface IXmlZImplicitRight<TElement, TMarker>
{
    TElement Choose();
    TElement Value { get; set; }
}

public interface IXmlImplicitDestination<TLeft, TRight> :
    IXmlAImplicitWrong<TLeft, int>, IXmlAImplicitWrong<TRight, string>,
    IXmlZImplicitRight<TLeft, int>, IXmlZImplicitRight<TRight, string>
{
    new TLeft Choose();
    new TLeft Value { get; set; }
}

public interface IXmlAImplicitMatching<TElement>
{
    TElement Choose();
}

public interface IXmlImplicitAmbiguous<TLeft, TRight> :
    IXmlAImplicitMatching<TLeft>, IXmlZImplicitRight<TLeft, int>, IXmlZImplicitRight<TRight, string>
{
    new TLeft Choose();
}

public interface IXmlInterfaceMultiReadOnly<TLeft, TRight> :
    IXmlInterfaceMultiSource<TLeft, int>, IXmlInterfaceMultiSource<TRight, string>
{
    new TLeft Value { get; }
}

public interface IXmlInterfaceMultiSame<TValue> :
    IXmlInterfaceMultiSource<TValue, int>, IXmlInterfaceMultiSource<TValue, string>
{
    new TValue Echo(TValue destinationValue);
}

public interface IXmlInterfaceMultiDefault<TLeft, TRight> :
    IXmlInterfaceMultiSource<TLeft, int>, IXmlInterfaceMultiSource<TRight, string>
{
    new TLeft Echo(TLeft destinationValue) => destinationValue;
}

public interface IXmlInterfaceMultiSealed<TLeft, TRight> :
    IXmlInterfaceMultiSource<TLeft, int>, IXmlInterfaceMultiSource<TRight, string>
{
    new sealed TLeft Echo(TLeft destinationValue) => destinationValue;
}

public interface IXmlOwnerMultiContract<TElement, TMarker>
{
    TElement Echo(TElement value);
    TElement Value { get; set; }
    void Common();
}

public sealed class XmlOwnerMultiImplementation<TLeft, TRight> :
    IXmlOwnerMultiContract<TLeft, int>, IXmlOwnerMultiContract<TRight, string>
{
    public TLeft Echo(TLeft value) => value;
    public TLeft Value { get; set; }
    TRight IXmlOwnerMultiContract<TRight, string>.Echo(TRight value) => value;
    TRight IXmlOwnerMultiContract<TRight, string>.Value { get => default; set { } }
    public void Common() { }
}

public sealed class XmlOwnerMultiSharedProperty<TValue> :
    IXmlOwnerMultiContract<TValue, int>, IXmlOwnerMultiContract<TValue, string>
{
    public TValue Echo(TValue value) => value;
    public TValue Value { get; set; }
    public void Common() { }
}

public class XmlOwnerMultiBase<TLeft, TRight> :
    IXmlOwnerMultiContract<TLeft, int>, IXmlOwnerMultiContract<TRight, string>
{
    public virtual TLeft Echo(TLeft value) => value;
    public virtual TLeft Value { get; set; }
    TRight IXmlOwnerMultiContract<TRight, string>.Echo(TRight value) => value;
    TRight IXmlOwnerMultiContract<TRight, string>.Value { get => default; set { } }
    public void Common() { }
}

public sealed class XmlOwnerMultiDerived<TLeft, TRight> : XmlOwnerMultiBase<TLeft, TRight>
{
    public override TLeft Echo(TLeft value) => value;
    public override TLeft Value { get; set; }
}

public sealed class XmlOwnerGenericDestinationShadow<TLeft, TRight> : XmlOwnerGenericBase<TRight, TLeft>
{
#pragma warning disable CS0693
    public override void Get<TLeft>() { }
#pragma warning restore CS0693
}

public class XmlOwnerGenericSourceShadow<T>
{
#pragma warning disable CS0693
    public virtual void Get<T>() { }
#pragma warning restore CS0693
}

public sealed class XmlOwnerGenericSourceShadowDestination<TDestination> : XmlOwnerGenericSourceShadow<TDestination>
{
    public override void Get<TCurrent>() { }
}

public sealed class XmlOwnerGenericUnrelatedSource<TSource>
{
    public void Get() { }
}

public sealed class XmlOwnerGenericUnrelatedDestination<TTarget>
{
    public void Get() { }
}

public sealed class XmlGenericTypeSource<TFirst, TSecond> { }

public sealed class XmlGenericTypeDestination<TSecond, TFirst> { }

public class XmlGenericInheritanceBase<TFirst, TSecond> { }

public sealed class XmlGenericReordered<TLeft, TRight> : XmlGenericInheritanceBase<TRight, TLeft> { }

public sealed class XmlGenericClosed<TLeft> : XmlGenericInheritanceBase<string, TLeft> { }

public sealed class XmlGenericAmbiguous<TLeft> : XmlGenericInheritanceBase<TLeft, TLeft> { }

public interface IXmlGenericMultipleContract<T> { }

public sealed class XmlGenericMultipleBindings : IXmlGenericMultipleContract<int>, IXmlGenericMultipleContract<string> { }

public class XmlGenericShadowing<T>
{
#pragma warning disable CS0693
    public sealed class Inner<T> { }
#pragma warning restore CS0693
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
