extern alias externfixtures;

using System;
using System.Linq;
using System.Reflection;
using System.Xml.Linq;
using Bing.Swashbuckle;
using Bing.Swashbuckle.XmlComments;
using Swashbuckle.AspNetCore.SwaggerGen;
using Xunit;

namespace Bing.Extensions.Swashbuckle.Tests;

public sealed partial class XmlCommentsTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Explicit_interface_indexer_uses_compiler_id_and_maps_parameter_names(bool explicitCref, bool memberLevel)
    {
        const string sourceId = "P:Bing.Extensions.Swashbuckle.Tests.IXmlExplicitSimple.Item(System.Int32)";
        const string destinationId = "P:Bing.Extensions.Swashbuckle.Tests.XmlExplicitSimple.Bing#Extensions#Swashbuckle#Tests#IXmlExplicitSimple#Item(System.Int32)";
        XElement Placeholder() => explicitCref ? Inheritdoc(sourceId) : new XElement("inheritdoc");
        var destinationContent = memberLevel
            ? new[] { Placeholder() }
            : new[] { new XElement("summary", Placeholder()), new XElement("param", new XAttribute("name", "destinationIndex"), Placeholder()) };
        using var xml = new TempXmlFile(
            Member(sourceId,
                new XElement("summary", "来源 ", new XElement("paramref", new XAttribute("name", "sourceIndex"))),
                new XElement("param", new XAttribute("name", "sourceIndex"), "索引说明")),
            Member(destinationId, destinationContent));

        var destination = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: true), destinationId);

        Assert.Equal("destinationIndex", (string)destination.Element("summary").Element("paramref").Attribute("name"));
        var parameter = Assert.Single(destination.Elements("param"));
        Assert.Equal("destinationIndex", (string)parameter.Attribute("name"));
        Assert.Equal("索引说明", parameter.Value.Trim());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Explicit_interface_property_uses_compiler_id_and_maps_generic_owner(bool explicitCref, bool memberLevel)
    {
        const string sourceId = "P:Bing.Extensions.Swashbuckle.Tests.IXmlExplicitPropertySource`2.Value";
        const string destinationId = "P:Bing.Extensions.Swashbuckle.Tests.XmlExplicitPropertyDestination`2.Bing#Extensions#Swashbuckle#Tests#IXmlExplicitPropertySource{TRight,TLeft}#Value";
        var placeholder = explicitCref ? Inheritdoc(sourceId) : new XElement("inheritdoc");
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TFirst")))),
            Member(destinationId, memberLevel ? placeholder : new XElement("summary", placeholder)));

        var summary = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: true), destinationId).Element("summary");

        Assert.Equal("TRight", (string)summary.Element("typeparamref").Attribute("name"));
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
    public void Explicit_generic_indexer_selects_the_implemented_binding(bool right, bool explicitCref, bool memberLevel)
    {
        const string sourceId = "P:Bing.Extensions.Swashbuckle.Tests.IXmlExplicitIndexerSource`2.Item(`0)";
        const string leftId = "P:Bing.Extensions.Swashbuckle.Tests.XmlExplicitIndexerDestination`2.Bing#Extensions#Swashbuckle#Tests#IXmlExplicitIndexerSource{TLeft,System#Int32}#Item(`0)";
        const string rightId = "P:Bing.Extensions.Swashbuckle.Tests.XmlExplicitIndexerDestination`2.Bing#Extensions#Swashbuckle#Tests#IXmlExplicitIndexerSource{TRight,System#String}#Item(`1)";
        var destinationId = right ? rightId : leftId;
        var destinationName = right ? "rightIndex" : "leftIndex";
        XElement Placeholder() => explicitCref ? Inheritdoc(sourceId) : new XElement("inheritdoc");
        var destinationContent = memberLevel
            ? new[] { Placeholder() }
            : new[] { new XElement("summary", Placeholder()), new XElement("param", new XAttribute("name", destinationName), Placeholder()) };
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TElement")),
                    new XElement("paramref", new XAttribute("name", "sourceIndex"))),
                new XElement("param", new XAttribute("name", "sourceIndex"), "泛型索引")),
            Member(destinationId, destinationContent));

        var destination = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: true), destinationId);

        Assert.Equal(right ? "TRight" : "TLeft", (string)destination.Element("summary").Element("typeparamref").Attribute("name"));
        Assert.Equal(destinationName, (string)destination.Element("summary").Element("paramref").Attribute("name"));
        Assert.Equal(destinationName, (string)Assert.Single(destination.Elements("param")).Attribute("name"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Explicit_indexer_overloads_select_the_compiler_signature(bool right)
    {
        const string sourceId = "P:Bing.Extensions.Swashbuckle.Tests.IXmlExplicitIndexerSource`2.Item(System.Int32)";
        const string otherId = "P:Bing.Extensions.Swashbuckle.Tests.IXmlExplicitIndexerSource`2.Item(`0)";
        const string leftId = "P:Bing.Extensions.Swashbuckle.Tests.XmlExplicitIndexerDestination`2.Bing#Extensions#Swashbuckle#Tests#IXmlExplicitIndexerSource{TLeft,System#Int32}#Item(System.Int32)";
        const string rightId = "P:Bing.Extensions.Swashbuckle.Tests.XmlExplicitIndexerDestination`2.Bing#Extensions#Swashbuckle#Tests#IXmlExplicitIndexerSource{TRight,System#String}#Item(System.Int32)";
        var destinationId = right ? rightId : leftId;
        using var xml = new TempXmlFile(
            Member(otherId, new XElement("summary", "错误重载")),
            Member(sourceId, new XElement("summary", "数字重载", new XElement("paramref", new XAttribute("name", "sourceNumber"))),
                new XElement("param", new XAttribute("name", "sourceNumber"), "数字索引")),
            Member(destinationId, new XElement("inheritdoc")));

        var destination = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: true), destinationId);

        Assert.Contains("数字重载", destination.Element("summary").Value);
        Assert.Equal(right ? "rightNumber" : "leftNumber", (string)destination.Element("param").Attribute("name"));
        Assert.Equal(right ? "rightNumber" : "leftNumber", (string)destination.Element("summary").Element("paramref").Attribute("name"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Explicit_nested_generic_interface_indexer_maps_both_type_scopes(bool explicitCref)
    {
        const string sourceId = "P:Bing.Extensions.Swashbuckle.Tests.XmlExplicitIndexOuter`1.IInner`1.Item(`1)";
        const string destinationId = "P:Bing.Extensions.Swashbuckle.Tests.XmlExplicitNested`2.Bing#Extensions#Swashbuckle#Tests#XmlExplicitIndexOuter{TRight}#IInner{TLeft}#Item(`0)";
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TOuter")),
                    new XElement("typeparamref", new XAttribute("name", "TElement")),
                    new XElement("paramref", new XAttribute("name", "sourceIndex")))),
            Member(destinationId, explicitCref ? Inheritdoc(sourceId) : new XElement("inheritdoc")));

        var summary = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: true), destinationId).Element("summary");

        Assert.Equal(new[] { "TRight", "TLeft" }, summary.Elements("typeparamref").Select(element => (string)element.Attribute("name")));
        Assert.Equal("nestedIndex", (string)summary.Element("paramref").Attribute("name"));
    }

    [Fact]
    public void Explicit_indexer_keeps_a_unique_legacy_alias()
    {
        const string sourceId = "P:Bing.Extensions.Swashbuckle.Tests.IXmlExplicitSimple.Item(System.Int32)";
        const string destinationId = "P:Bing.Extensions.Swashbuckle.Tests.XmlExplicitSimple.Bing.Extensions.Swashbuckle.Tests.IXmlExplicitSimple.Item";
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("paramref", new XAttribute("name", "sourceIndex")))),
            Member(destinationId, new XElement("inheritdoc")));

        var summary = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: true), destinationId).Element("summary");

        Assert.Equal("destinationIndex", (string)summary.Element("paramref").Attribute("name"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Explicit_legacy_alias_remains_unique_when_an_assembly_is_registered_twice(bool isIndexer)
    {
        var sourceId = isIndexer
            ? "P:Bing.Extensions.Swashbuckle.Tests.IXmlExplicitSimple.Item(System.Int32)"
            : "P:Bing.Extensions.Swashbuckle.Tests.IXmlExplicitPropertySource`2.Value";
        var destinationType = isIndexer ? typeof(XmlExplicitSimple) : typeof(XmlExplicitPropertyDestination<,>);
        var property = destinationType.GetProperties(BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly).Single();
        var destinationId = XmlCommentsNodeNameHelper.GetMemberNameForFieldOrProperty(property);
        var reference = isIndexer
            ? new XElement("paramref", new XAttribute("name", "sourceIndex"))
            : new XElement("typeparamref", new XAttribute("name", "TFirst"));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", reference)),
            Member(destinationId, new XElement("inheritdoc")));
        var options = new SwaggerXmlCommentsOptions { IgnoreMissingFiles = true };
        options.Assemblies.Add(typeof(XmlCommentsTests).Assembly);
        options.Assemblies.Add(typeof(XmlCommentsTests).Assembly);
        options.XmlPaths.Add(xml.Path);

        var summary = ReadMember(XmlCommentsDocumentBuilder.CreateXPathDocument(options.Snapshot()), destinationId).Element("summary");

        Assert.Equal(isIndexer ? "destinationIndex" : "TRight", (string)summary.Elements().Single().Attribute("name"));
    }

    [Fact]
    public void Explicit_indexer_rejects_an_overloaded_legacy_alias_even_with_cref()
    {
        const string sourceId = "P:Bing.Extensions.Swashbuckle.Tests.IXmlExplicitIndexerSource`2.Item(`0)";
        const string destinationId = "P:Bing.Extensions.Swashbuckle.Tests.XmlExplicitIndexerDestination`2.Bing.Extensions.Swashbuckle.Tests.IXmlExplicitIndexerSource<TLeft,System.Int32>.Item";
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", "来源")),
            Member(destinationId, Inheritdoc(sourceId)));

        var exception = Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(xml.Path, includeTestAssembly: true));

        Assert.Contains("ambiguous", exception.Message);
        Assert.Contains(destinationId, exception.Message);
    }

    [Fact]
    public void Explicit_indexer_resolves_a_custom_interface_indexer_name()
    {
        const string sourceId = "P:Bing.Extensions.Swashbuckle.Tests.IXmlExplicitNamedIndexer.Lookup(System.Int32)";
        const string destinationId = "P:Bing.Extensions.Swashbuckle.Tests.XmlExplicitNamedIndexer.Bing#Extensions#Swashbuckle#Tests#IXmlExplicitNamedIndexer#Item(System.Int32)";
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("paramref", new XAttribute("name", "sourceNumber")))),
            Member(destinationId, new XElement("inheritdoc")));

        var summary = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: true), destinationId).Element("summary");

        Assert.Equal("destinationNumber", (string)summary.Element("paramref").Attribute("name"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Explicit_indexer_supports_composite_interface_arguments(bool explicitCref)
    {
        const string sourceId = "P:Bing.Extensions.Swashbuckle.Tests.IXmlExplicitShape`1.Item(`0)";
        const string destinationId = "P:Bing.Extensions.Swashbuckle.Tests.XmlExplicitComposite`1.Bing#Extensions#Swashbuckle#Tests#IXmlExplicitShape{System#Collections#Generic#Dictionary{System#String,System#Collections#Generic#List{TValue[,]}}}#Item(System.Collections.Generic.Dictionary{System.String,System.Collections.Generic.List{`0[0:,0:]}})";
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("paramref", new XAttribute("name", "sourceIndex")))),
            Member(destinationId, explicitCref ? Inheritdoc(sourceId) : new XElement("inheritdoc")));

        var summary = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: true), destinationId).Element("summary");

        Assert.Equal("compositeIndex", (string)summary.Element("paramref").Attribute("name"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Explicit_indexer_supports_nullable_value_type_arguments(bool explicitCref)
    {
        const string sourceId = "P:Bing.Extensions.Swashbuckle.Tests.IXmlExplicitShape`1.Item(`0)";
        const string destinationId = "P:Bing.Extensions.Swashbuckle.Tests.XmlExplicitNullable`1.Bing#Extensions#Swashbuckle#Tests#IXmlExplicitShape{TValue?}#Item(System.Nullable{`0})";
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("paramref", new XAttribute("name", "sourceIndex")))),
            Member(destinationId, explicitCref ? Inheritdoc(sourceId) : new XElement("inheritdoc")));

        var summary = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: true), destinationId).Element("summary");

        Assert.Equal("nullableIndex", (string)summary.Element("paramref").Attribute("name"));
    }

    [Fact]
    public void Explicit_indexer_compiler_id_can_be_the_cref_source()
    {
        const string sourceId = "P:Bing.Extensions.Swashbuckle.Tests.XmlExplicitSimple.Bing#Extensions#Swashbuckle#Tests#IXmlExplicitSimple#Item(System.Int32)";
        const string destinationId = "P:Bing.Extensions.Swashbuckle.Tests.XmlIndexerBase.Item(System.Int32)";
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("paramref", new XAttribute("name", "destinationIndex")))),
            Member(destinationId, Inheritdoc(sourceId)));

        var summary = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: true), destinationId).Element("summary");

        Assert.Equal("sourceIndex", (string)summary.Element("paramref").Attribute("name"));
    }

    [Fact]
    public void Explicit_inherited_indexer_prefers_compiler_id_over_legacy_alias()
    {
        const string sourceId = "P:Bing.Extensions.Swashbuckle.Tests.XmlExplicitBase`1.Bing#Extensions#Swashbuckle#Tests#IXmlExplicitShape{T}#Item(`0)";
        const string legacySourceId = "P:Bing.Extensions.Swashbuckle.Tests.XmlExplicitBase`1.Bing.Extensions.Swashbuckle.Tests.IXmlExplicitShape<T>.Item";
        const string destinationId = "P:Bing.Extensions.Swashbuckle.Tests.XmlExplicitDerived`1.Bing#Extensions#Swashbuckle#Tests#IXmlExplicitShape{T}#Item(`0)";
        using var xml = new TempXmlFile(
            Member(legacySourceId, new XElement("summary", "旧来源")),
            Member(sourceId, new XElement("summary", "编译器来源", new XElement("paramref", new XAttribute("name", "baseIndex")))),
            Member(destinationId, new XElement("inheritdoc")));

        var summary = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: true), destinationId).Element("summary");

        Assert.Contains("编译器来源", summary.Value);
        Assert.DoesNotContain("旧来源", summary.Value);
        Assert.Equal("derivedIndex", (string)summary.Element("paramref").Attribute("name"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Explicit_global_interface_indexer_uses_the_compiler_id(bool explicitCref)
    {
        const string sourceId = "P:Bing.Extensions.Swashbuckle.Tests.IXmlExplicitSimple.Item(System.Int32)";
        const string destinationId = "P:Bing.Extensions.Swashbuckle.Tests.XmlExplicitGlobal`1.Bing#Extensions#Swashbuckle#Tests#IXmlExplicitSimple#Item(System.Int32)";
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("paramref", new XAttribute("name", "sourceIndex")))),
            Member(destinationId, explicitCref ? Inheritdoc(sourceId) : new XElement("inheritdoc")));

        var summary = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: true), destinationId).Element("summary");

        Assert.Equal("globalIndex", (string)summary.Element("paramref").Attribute("name"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Explicit_global_interface_property_uses_the_compiler_id(bool explicitCref)
    {
        const string sourceId = "P:Bing.Extensions.Swashbuckle.Tests.IXmlExplicitPropertySource`2.Value";
        const string destinationId = "P:Bing.Extensions.Swashbuckle.Tests.XmlExplicitGlobal`1.Bing#Extensions#Swashbuckle#Tests#IXmlExplicitPropertySource{T,System#Int32}#Value";
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TFirst")))),
            Member(destinationId, explicitCref ? Inheritdoc(sourceId) : new XElement("inheritdoc")));

        var summary = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: true), destinationId).Element("summary");

        Assert.Equal("T", (string)summary.Element("typeparamref").Attribute("name"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Explicit_global_qualifier_in_generic_argument_uses_the_compiler_id(bool explicitCref)
    {
        const string sourceId = "P:Bing.Extensions.Swashbuckle.Tests.IXmlExplicitIndexerSource`2.Item(`0)";
        const string destinationId = "P:Bing.Extensions.Swashbuckle.Tests.XmlExplicitGlobalGeneric`1.Bing#Extensions#Swashbuckle#Tests#IXmlExplicitIndexerSource{T,System#String}#Item(`0)";
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TElement")),
                new XElement("paramref", new XAttribute("name", "sourceIndex")))),
            Member(destinationId, explicitCref ? Inheritdoc(sourceId) : new XElement("inheritdoc")));

        var summary = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: true), destinationId).Element("summary");

        Assert.Equal("T", (string)summary.Element("typeparamref").Attribute("name"));
        Assert.Equal("genericIndex", (string)summary.Element("paramref").Attribute("name"));
    }

    [Fact]
    public void Explicit_global_interface_indexer_keeps_its_legacy_reflection_alias()
    {
        const string sourceId = "P:Bing.Extensions.Swashbuckle.Tests.IXmlExplicitSimple.Item(System.Int32)";
        var property = typeof(XmlExplicitGlobal<>).GetProperties(BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Single(candidate => candidate.GetIndexParameters().Length == 1);
        var destinationId = XmlCommentsNodeNameHelper.GetMemberNameForFieldOrProperty(property);
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("paramref", new XAttribute("name", "sourceIndex")))),
            Member(destinationId, new XElement("inheritdoc")));

        var summary = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: true), destinationId).Element("summary");

        Assert.Contains("global::", destinationId);
        Assert.Equal("globalIndex", (string)summary.Element("paramref").Attribute("name"));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Explicit_extern_alias_interface_uses_the_compiler_id(bool isIndexer, bool explicitCref)
    {
        var sourceId = isIndexer ? "P:XmlExternAliasFixture.IExternal`1.Item(`0)" : "P:XmlExternAliasFixture.IExternal`1.Value";
        var destinationId = "P:Bing.Extensions.Swashbuckle.Tests.XmlExplicitExtern`1.XmlExternAliasFixture#IExternal{T}#" +
            (isIndexer ? "Item(`0)" : "Value");
        var sourceSummary = isIndexer
            ? new XElement("summary", new XElement("paramref", new XAttribute("name", "sourceIndex")))
            : new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TSource")));
        using var xml = new TempXmlFile(
            Member(sourceId, sourceSummary),
            Member(destinationId, explicitCref ? Inheritdoc(sourceId) : new XElement("inheritdoc")));
        var options = new SwaggerXmlCommentsOptions { IgnoreMissingFiles = true };
        options.Assemblies.Add(typeof(XmlCommentsTests).Assembly);
        options.Assemblies.Add(typeof(externfixtures::XmlExternAliasFixture.IExternal<>).Assembly);
        options.XmlPaths.Add(xml.Path);

        var summary = ReadMember(XmlCommentsDocumentBuilder.CreateXPathDocument(options.Snapshot()), destinationId).Element("summary");

        Assert.Equal(isIndexer ? "externalIndex" : "T", (string)summary.Elements().Single().Attribute("name"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Explicit_indexer_legacy_alias_does_not_override_another_propertys_compiler_id(bool overloaded)
    {
        const string sourceId = "P:Bing.Extensions.Swashbuckle.Tests.XmlCollisionBase.Item";
        var destinationId = overloaded
            ? "P:Bing.Extensions.Swashbuckle.Tests.XmlCollisionOverloaded.Bing.Extensions.Swashbuckle.Tests.IXmlCollisionOverloaded.Item"
            : "P:Bing.Extensions.Swashbuckle.Tests.XmlCollisionSingle.Bing.Extensions.Swashbuckle.Tests.IXmlExplicitSimple.Item";
        var indexerSource = overloaded
            ? "P:Bing.Extensions.Swashbuckle.Tests.IXmlCollisionOverloaded.Item(System.Int32)"
            : "P:Bing.Extensions.Swashbuckle.Tests.IXmlExplicitSimple.Item(System.Int32)";
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", "正确的普通属性")),
            Member(indexerSource, new XElement("summary", "错误的索引器")),
            Member(destinationId, new XElement("inheritdoc")));

        var summary = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: true), destinationId).Element("summary");

        Assert.Equal("正确的普通属性", summary.Value.Trim());
    }

    [Fact]
    public void Explicit_property_legacy_alias_does_not_override_another_propertys_compiler_id()
    {
        const string sourceId = "P:Bing.Extensions.Swashbuckle.Tests.XmlCollisionPropertyBase.Value";
        const string interfaceId = "P:Bing.Extensions.Swashbuckle.Tests.IXmlCollisionProperty.Value";
        const string destinationId = "P:Bing.Extensions.Swashbuckle.Tests.XmlCollisionProperty.Bing.Extensions.Swashbuckle.Tests.IXmlCollisionProperty.Value";
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", "正确的普通属性")),
            Member(interfaceId, new XElement("summary", "错误的接口属性")),
            Member(destinationId, new XElement("inheritdoc")));

        var summary = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: true), destinationId).Element("summary");

        Assert.Equal("正确的普通属性", summary.Value.Trim());
    }
}

public interface IXmlExplicitSimple
{
    string this[int sourceIndex] { get; set; }
}

public sealed class XmlExplicitSimple : IXmlExplicitSimple
{
    /// <inheritdoc/>
    string IXmlExplicitSimple.this[int destinationIndex] { get => ""; set { } }
}

public interface IXmlExplicitPropertySource<TFirst, TSecond>
{
    TFirst Value { get; set; }
}

public sealed class XmlExplicitPropertyDestination<TLeft, TRight> : IXmlExplicitPropertySource<TRight, TLeft>
{
    /// <inheritdoc/>
    TRight IXmlExplicitPropertySource<TRight, TLeft>.Value { get => default; set { } }
}

public interface IXmlExplicitIndexerSource<TElement, TMarker>
{
    TElement this[TElement sourceIndex] { get; set; }
    string this[int sourceNumber] { get; set; }
}

public sealed class XmlExplicitIndexerDestination<TLeft, TRight> :
    IXmlExplicitIndexerSource<TLeft, int>, IXmlExplicitIndexerSource<TRight, string>
{
    /// <inheritdoc/>
    TLeft IXmlExplicitIndexerSource<TLeft, int>.this[TLeft leftIndex] { get => default; set { } }

    /// <inheritdoc/>
    string IXmlExplicitIndexerSource<TLeft, int>.this[int leftNumber] { get => ""; set { } }

    /// <inheritdoc/>
    TRight IXmlExplicitIndexerSource<TRight, string>.this[TRight rightIndex] { get => default; set { } }

    /// <inheritdoc/>
    string IXmlExplicitIndexerSource<TRight, string>.this[int rightNumber] { get => ""; set { } }
}

public class XmlExplicitIndexOuter<TOuter>
{
    public interface IInner<TElement>
    {
        TOuter this[TElement sourceIndex] { get; set; }
    }
}

public sealed class XmlExplicitNested<TLeft, TRight> : XmlExplicitIndexOuter<TRight>.IInner<TLeft>
{
    /// <inheritdoc/>
    TRight XmlExplicitIndexOuter<TRight>.IInner<TLeft>.this[TLeft nestedIndex] { get => default; set { } }
}

public interface IXmlExplicitNamedIndexer
{
    [System.Runtime.CompilerServices.IndexerName("Lookup")]
    string this[int sourceNumber] { get; }
}

public sealed class XmlExplicitNamedIndexer : IXmlExplicitNamedIndexer
{
    /// <inheritdoc/>
    string IXmlExplicitNamedIndexer.this[int destinationNumber] => "";
}

public interface IXmlExplicitShape<TElement>
{
    TElement this[TElement sourceIndex] { get; set; }
}

public sealed class XmlExplicitComposite<TValue> : IXmlExplicitShape<System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<TValue[,]>>>
{
    /// <inheritdoc/>
    System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<TValue[,]>>
        IXmlExplicitShape<System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<TValue[,]>>>.this[
            System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<TValue[,]>> compositeIndex]
    { get => default; set { } }
}

public sealed class XmlExplicitNullable<TValue> : IXmlExplicitShape<TValue?> where TValue : struct
{
    /// <inheritdoc/>
    TValue? IXmlExplicitShape<TValue?>.this[TValue? nullableIndex] { get => default; set { } }
}

public class XmlExplicitBase<T> : IXmlExplicitShape<T>
{
    /// <inheritdoc/>
    T IXmlExplicitShape<T>.this[T baseIndex] { get => default; set { } }
}

public sealed class XmlExplicitDerived<T> : XmlExplicitBase<T>, IXmlExplicitShape<T>
{
    /// <inheritdoc/>
    T IXmlExplicitShape<T>.this[T derivedIndex] { get => default; set { } }
}

public sealed class XmlExplicitGlobal<T> : IXmlExplicitSimple, IXmlExplicitPropertySource<T, int>
{
    /// <inheritdoc/>
    string global::Bing.Extensions.Swashbuckle.Tests.IXmlExplicitSimple.this[int globalIndex] { get => ""; set { } }

    /// <inheritdoc/>
    T global::Bing.Extensions.Swashbuckle.Tests.IXmlExplicitPropertySource<T, int>.Value { get => default; set { } }
}

public sealed class XmlExplicitGlobalGeneric<T> : IXmlExplicitIndexerSource<T, string>
{
    /// <inheritdoc/>
    T Bing.Extensions.Swashbuckle.Tests.IXmlExplicitIndexerSource<T, global::System.String>.this[T genericIndex] { get => default; set { } }

    /// <inheritdoc/>
    string Bing.Extensions.Swashbuckle.Tests.IXmlExplicitIndexerSource<T, global::System.String>.this[int genericNumber] { get => ""; set { } }
}

public sealed class XmlExplicitExtern<T> : externfixtures::XmlExternAliasFixture.IExternal<T>
{
    /// <inheritdoc/>
    T externfixtures::XmlExternAliasFixture.IExternal<T>.this[T externalIndex] { get => default; set { } }

    /// <inheritdoc/>
    T externfixtures::XmlExternAliasFixture.IExternal<T>.Value { get => default; set { } }
}

public class XmlCollisionBase
{
    public virtual string Item => "";
}

public class XmlCollisionSingle : IXmlExplicitSimple
{
    string IXmlExplicitSimple.this[int index] { get => ""; set { } }
    public class Bing { public class Extensions { public class Swashbuckle { public class Tests {
        public class IXmlExplicitSimple : XmlCollisionBase { public override string Item => ""; }
    } } } }
}

public interface IXmlCollisionOverloaded
{
    string this[int number] { get; }
    string this[string name] { get; }
}

public class XmlCollisionOverloaded : IXmlCollisionOverloaded
{
    string IXmlCollisionOverloaded.this[int number] => "";
    string IXmlCollisionOverloaded.this[string name] => "";
    public class Bing { public class Extensions { public class Swashbuckle { public class Tests {
        public class IXmlCollisionOverloaded : XmlCollisionBase { public override string Item => ""; }
    } } } }
}

public interface IXmlCollisionProperty { string Value { get; } }
public class XmlCollisionPropertyBase { public virtual string Value => ""; }

public class XmlCollisionProperty : IXmlCollisionProperty
{
    string IXmlCollisionProperty.Value => "";
    public class Bing { public class Extensions { public class Swashbuckle { public class Tests {
        public class IXmlCollisionProperty : XmlCollisionPropertyBase { public override string Value => ""; }
    } } } }
}
