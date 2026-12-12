using System;
using System.Xml.Linq;
using Swashbuckle.AspNetCore.SwaggerGen;
using Xunit;

namespace Bing.Extensions.Swashbuckle.Tests;

public sealed partial class XmlCommentsTests
{
    [Theory]
    [InlineData("Return", false)]
    [InlineData("Return", true)]
    [InlineData("Echo", false)]
    [InlineData("Echo", true)]
    [InlineData("Nested", false)]
    [InlineData("Nested", true)]
    [InlineData("Array", false)]
    [InlineData("Array", true)]
    [InlineData("ExplicitMaybe", false)]
    [InlineData("ExplicitMaybe", true)]
    [InlineData("Value", false)]
    [InlineData("Value", true)]
    [InlineData("Item", false)]
    [InlineData("Item", true)]
    [InlineData("Generic", false)]
    [InlineData("Generic", true)]
    public void Nullable_substitution_matches_equal_signatures(string memberName, bool explicitCref)
    {
        var sourceId = NullableSubstitutionMemberId(typeof(IXmlNullableSubstitutionSource<,>), memberName);
        var destinationId = NullableSubstitutionMemberId(typeof(IXmlNullableSubstitutionEqual<,>), memberName);
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TElement")))),
            Member(destinationId, new XElement("summary", explicitCref ? Inheritdoc(sourceId) : new XElement("inheritdoc"))));

        var summary = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: true), destinationId).Element("summary");

        Assert.Equal("TLeft", (string)summary.Element("typeparamref").Attribute("name"));
    }

    [Theory]
    [InlineData("Return", false)]
    [InlineData("Return", true)]
    [InlineData("Echo", false)]
    [InlineData("Echo", true)]
    [InlineData("Nested", false)]
    [InlineData("Nested", true)]
    [InlineData("Array", false)]
    [InlineData("Array", true)]
    [InlineData("ExplicitMaybe", false)]
    [InlineData("ExplicitMaybe", true)]
    [InlineData("Value", false)]
    [InlineData("Value", true)]
    [InlineData("Item", false)]
    [InlineData("Item", true)]
    public void Nullable_substitution_rejects_different_signatures(string memberName, bool explicitCref)
    {
        var sourceId = NullableSubstitutionMemberId(typeof(IXmlNullableSubstitutionSource<,>), memberName);
        var destinationId = NullableSubstitutionMemberId(typeof(IXmlNullableSubstitutionMismatch<,>), memberName);
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TElement")))),
            Member(destinationId, new XElement("summary", explicitCref ? Inheritdoc(sourceId) : new XElement("inheritdoc"))));

        var exception = Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(xml.Path, includeTestAssembly: true));

        Assert.Contains(destinationId, exception.Message);
    }

    [Theory]
    [InlineData("WithFlow", false)]
    [InlineData("WithFlow", true)]
    [InlineData("WithDestinationFlow", false)]
    [InlineData("WithDestinationFlow", true)]
    [InlineData("WithInputFlow", false)]
    [InlineData("WithInputFlow", true)]
    [InlineData("FlowValue", false)]
    [InlineData("FlowValue", true)]
    [InlineData("DestinationFlowValue", false)]
    [InlineData("DestinationFlowValue", true)]
    public void Nullable_substitution_rejects_unproved_cases(string memberName, bool explicitCref)
    {
        var sourceId = NullableSubstitutionMemberId(typeof(IXmlNullableSubstitutionSource<,>), memberName);
        var destinationId = NullableSubstitutionMemberId(typeof(IXmlNullableSubstitutionEqual<,>), memberName);
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TElement")))),
            Member(destinationId, new XElement("summary", explicitCref ? Inheritdoc(sourceId) : new XElement("inheritdoc"))));

        var exception = Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(xml.Path, includeTestAssembly: true));

        Assert.Contains(destinationId, exception.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Nullable_substitution_tracks_each_bound_parameter(bool explicitCref)
    {
        var sourceId = MethodId(typeof(IXmlNullableTwoSource<,,>).GetMethod("Mix"));
        var destinationId = MethodId(typeof(IXmlNullableTwoDestination<,>).GetMethod("Mix"));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary",
                new XElement("typeparamref", new XAttribute("name", "TFirst")),
                new XElement("typeparamref", new XAttribute("name", "TSecond")))),
            Member(destinationId, new XElement("summary", explicitCref ? Inheritdoc(sourceId) : new XElement("inheritdoc"))));

        var references = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: true), destinationId)
            .Element("summary").Elements("typeparamref");

        Assert.Collection(references,
            reference => Assert.Equal("TLeft", (string)reference.Attribute("name")),
            reference => Assert.Equal("TRight", (string)reference.Attribute("name")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Nullable_substitution_checks_every_bound_parameter(bool explicitCref)
    {
        var sourceId = MethodId(typeof(IXmlNullableTwoSource<,,>).GetMethod("Different"));
        var destinationId = MethodId(typeof(IXmlNullableTwoDestination<,>).GetMethod("Different"));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TFirst")))),
            Member(destinationId, new XElement("summary", explicitCref ? Inheritdoc(sourceId) : new XElement("inheritdoc"))));

        var exception = Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(xml.Path, includeTestAssembly: true));

        Assert.Contains(destinationId, exception.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Nullable_substitution_rejects_mixed_oblivious_bindings(bool explicitCref)
    {
        var sourceId = MethodId(typeof(IXmlNullableTwoSource<,,>).GetMethod("Mix"));
        var destinationId = MethodId(typeof(IXmlNullableMixedObliviousDestination<,>).GetMethod("Mix"));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TFirst")))),
            Member(destinationId, new XElement("summary", explicitCref ? Inheritdoc(sourceId) : new XElement("inheritdoc"))));

        var exception = Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(xml.Path, includeTestAssembly: true));

        Assert.Contains(destinationId, exception.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Nullable_substitution_does_not_infer_oblivious_annotations(bool explicitCref)
    {
        var sourceId = MethodId(typeof(IXmlNullableObliviousSubstitutionSource<,>).GetMethod("Return"));
        var destinationId = MethodId(typeof(IXmlNullableObliviousSubstitutionDestination<,>).GetMethod("Return"));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TElement")))),
            Member(destinationId, new XElement("summary", explicitCref ? Inheritdoc(sourceId) : new XElement("inheritdoc"))));

        var exception = Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(xml.Path, includeTestAssembly: true));

        Assert.Contains(destinationId, exception.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Nullable_substitution_does_not_rename_a_composite_as_a_single_parameter(bool explicitCref)
    {
        var sourceId = MethodId(typeof(IXmlNullableSubstitutionSource<,>).GetMethod("Return"));
        var destinationId = MethodId(typeof(IXmlNullableCompositeSubstitutionDestination<,>).GetMethod("Return"));
        using var xml = new TempXmlFile(
            Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TElement")))),
            Member(destinationId, new XElement("summary", explicitCref ? Inheritdoc(sourceId) : new XElement("inheritdoc"))));

        var exception = Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(xml.Path, includeTestAssembly: true));

        Assert.Contains(destinationId, exception.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Nullable_substitution_maps_parameter_names(bool explicitCref)
    {
        var sourceId = MethodId(typeof(IXmlNullableSubstitutionSource<,>).GetMethod("Echo"));
        var destinationId = MethodId(typeof(IXmlNullableSubstitutionEqual<,>).GetMethod("Echo"));
        using var xml = new TempXmlFile(
            Member(sourceId,
                new XElement("summary", new XElement("paramref", new XAttribute("name", "sourceValue"))),
                new XElement("param", new XAttribute("name", "sourceValue"), "input")),
            Member(destinationId, explicitCref ? Inheritdoc(sourceId) : new XElement("inheritdoc")));

        var member = ReadMember(CreateMergedDocument(xml.Path, includeTestAssembly: true), destinationId);

        Assert.Equal("targetValue", (string)member.Element("summary").Element("paramref").Attribute("name"));
        Assert.Equal("targetValue", (string)member.Element("param").Attribute("name"));
    }

    private static string NullableSubstitutionMemberId(Type type, string memberName) =>
        memberName == "Value" || memberName == "FlowValue" || memberName == "DestinationFlowValue" || memberName == "Item"
            ? XmlCommentsNodeNameHelper.GetMemberNameForFieldOrProperty(type.GetProperty(memberName))
            : MethodId(type.GetMethod(memberName));
}
