using System.Xml.Linq;
using System.Xml.XPath;
using Bing.Swashbuckle;
using Bing.Swashbuckle.XmlComments;
using Xunit;

namespace Bing.Extensions.Swashbuckle.Tests;

public sealed partial class XmlCommentsTests
{
    private static XPathDocument BuildExtendedXml(string path, bool xpath = true, bool strict = true)
    {
        var options = CreateOptions(path);
        options.UseXPathSelectors = xpath;
        options.StrictNamespaceMatching = strict;
        var snapshot = options.Snapshot();
        options.UseXPathSelectors = !xpath;
        options.StrictNamespaceMatching = !strict;
        return XmlCommentsDocumentBuilder.CreateXPathDocument(snapshot);
    }

    [Theory]
    [InlineData("path")]
    [InlineData("select")]
    public void Extended_xpath_selects_nodes_in_order_with_local_overrides_and_scoped_prefixes(string attribute)
    {
        XNamespace ext = "urn:example";
        using var xml = new TempXmlFile(
            Member("T:Other", new XElement("summary", "unrelated")),
            Member("T:Base", new XElement("summary", "base"),
                new XElement("response", new XAttribute("code", "200"), "success"),
                new XElement("response", new XAttribute("code", "404"), "missing"),
                new XElement(ext + "custom", "extension")),
            Member("T:Target", new XElement("summary", "local"),
                new XElement("inheritdoc", new XAttribute("cref", "T:Base"), new XAttribute(XNamespace.Xmlns + "x", ext.NamespaceName),
                    new XAttribute(attribute, "x:custom | /summary | response[starts-with(@code,'4')] | response[last()]"))));
        var target = ReadMember(BuildExtendedXml(xml.Path), "T:Target");
        Assert.Equal(new[] { "local", "missing", "extension" }, target.Elements().Select(e => e.Value));
        Assert.Equal(ext + "custom", target.Elements().Last().Name);
    }

    [Fact]
    public void Extended_xpath_maps_references_and_supports_deep_mixed_content_without_leaking_other_members()
    {
        var from = MethodId(typeof(IXmlNullableSubstitutionSource<,>).GetMethod("Echo"));
        var to = MethodId(typeof(IXmlNullableSubstitutionEqual<,>).GetMethod("Echo"));
        using var xml = new TempXmlFile(
            Member("T:Other", new XElement("summary", new XElement("para", "unrelated"))),
            Member(from, new XElement("summary", new XElement("para", "skip"), new XElement("para",
                "start", new XCData("-more"), new XElement("paramref", new XAttribute("name", "sourceValue")),
                new XElement("typeparamref", new XAttribute("name", "TElement")), "end"))),
            Member(to, new XElement("remarks", new XElement("list", new XElement("item",
                new XElement("inheritdoc", new XAttribute("cref", from), new XAttribute("select",
                    "/summary/para[position()=2]/node() | /../member/summary/para")))))));
        var item = ReadMember(BuildExtendedXml(xml.Path), to).Descendants("item").Single();
        Assert.Equal("start-moreend", item.Value.Trim());
        Assert.Equal("targetValue", (string)item.Element("paramref").Attribute("name"));
        Assert.Equal("TLeft", (string)item.Element("typeparamref").Attribute("name"));
    }

    [Fact]
    public void Extended_xpath_relative_context_uses_the_corresponding_section_and_handles_empty_results()
    {
        using var xml = new TempXmlFile(
            Member("T:Base", new XElement("response", new XAttribute("code", "200"), "ok"),
                new XElement("response", new XAttribute("code", "404"), new XElement("p", "first"), new XElement("p", "second"))),
            Member("T:Target", new XElement("response", new XAttribute("code", "404"),
                new XElement("inheritdoc", new XAttribute("cref", "T:Base"), new XAttribute("path", "p[last()]/text()")),
                new XElement("inheritdoc", new XAttribute("cref", "T:Base"), new XAttribute("path", "p[9]")))));
        var target = ReadMember(BuildExtendedXml(xml.Path), "T:Target");
        Assert.Equal("second", target.Element("response").Value.Trim());
        Assert.Empty(target.Descendants("inheritdoc"));
    }

    [Theory]
    [InlineData("remarks", "( /summary/p )[last()]/text()", "second")]
    [InlineData("summary", "/remarks/text() | p[1]/text()", "firstlast")]
    [InlineData("summary", "p[1]/text() | /remarks/text()", "firstlast")]
    public void Extended_xpath_combines_absolute_and_relative_branches(string section, string expression, string expected)
    {
        using var xml = new TempXmlFile(
            Member("T:Base", new XElement("summary", new XElement("p", "first"), new XElement("p", "second")),
                section == "summary" ? new XElement("remarks", "last") : null),
            Member("T:Target", new XElement(section,
                new XElement("inheritdoc", new XAttribute("cref", "T:Base"), new XAttribute("path", expression)))));
        Assert.Equal(expected, ReadMember(BuildExtendedXml(xml.Path), "T:Target").Element(section).Value.Trim());
    }

    [Theory]
    [InlineData("/summary/text() | p/text()")]
    [InlineData("p/text() | /summary/text()")]
    [InlineData("(/summary | (p | /returns))/text()")]
    [InlineData("(p | /summary)[1]/text()")]
    public void Extended_xpath_requires_unique_section_for_every_relative_branch(string expression)
    {
        using var xml = new TempXmlFile(
            Member("T:Base", new XElement("summary", "base"), new XElement("p", "not a section child")),
            Member("T:Target", new XElement("remarks",
                new XElement("inheritdoc", new XAttribute("cref", "T:Base"), new XAttribute("path", expression)))));
        var error = Assert.Throws<InvalidOperationException>(() => BuildExtendedXml(xml.Path));
        Assert.Contains("exactly one <remarks>", error.Message);
    }

    [Theory]
    [InlineData("/summary/text() | (/returns/text())")]
    [InlineData("(/returns | /summary)[p | text()]/text()")]
    [InlineData("/summary[@id='a|b']/text() | /returns/text()")]
    public void Extended_xpath_does_not_require_section_for_absolute_union(string expression)
    {
        using var xml = new TempXmlFile(
            Member("T:Base", new XElement("summary", new XAttribute("id", "a|b"), "base"), new XElement("returns", "other")),
            Member("T:Target", new XElement("remarks",
                new XElement("inheritdoc", new XAttribute("cref", "T:Base"), new XAttribute("path", expression)))));
        Assert.Equal("baseother", ReadMember(BuildExtendedXml(xml.Path), "T:Target").Element("remarks").Value.Trim());
    }

    [Theory]
    [InlineData("count(*)")]
    [InlineData("/summary/@id")]
    [InlineData("unbound:para")]
    [InlineData("summary[")]
    [InlineData("/")]
    public void Extended_xpath_rejects_invalid_selectors_and_non_content_results(string expression)
    {
        using var xml = new TempXmlFile(Member("T:Base", new XElement("summary", new XAttribute("id", "1"), "base")),
            Member("T:Target", new XElement("inheritdoc", new XAttribute("cref", "T:Base"), new XAttribute("path", expression))));
        var error = Assert.Throws<InvalidOperationException>(() => BuildExtendedXml(xml.Path));
        Assert.Contains("T:Target", error.Message);
        Assert.Contains("line", error.Message);
        Assert.Contains("selector", error.Message);
    }

    [Fact]
    public void Extended_xpath_text_copies_share_the_character_budget()
    {
        using var xml = new TempXmlFile(Member("T:Base", new XElement("remarks", new string('a', 2100000))),
            Member("T:Target", new XElement("summary", Enumerable.Range(0, 2).Select(_ =>
                new XElement("inheritdoc", new XAttribute("cref", "T:Base"), new XAttribute("path", "/remarks/text()"))))));
        var error = Assert.Throws<InvalidOperationException>(() => BuildExtendedXml(xml.Path));
        Assert.Contains("character limit", error.Message);
    }

    [Fact]
    public void Extended_xpath_resolves_sources_before_selection_and_respects_cycles()
    {
        using var xml = new TempXmlFile(Member("T:Base", Inheritdoc("T:Target")),
            Member("T:Target", new XElement("inheritdoc", new XAttribute("cref", "T:Base"), new XAttribute("path", "missing[1]"))));
        Assert.Contains("Circular", Assert.Throws<InvalidOperationException>(() => BuildExtendedXml(xml.Path)).Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Extended_strict_namespace_distinguishes_local_overrides_and_does_not_interpret_foreign_directives(bool xpath)
    {
        XNamespace ext = "urn:other";
        using var xml = new TempXmlFile(
            Member("T:Base", new XElement("summary", "base"), new XElement("param", new XAttribute("name", "x"), "base-x")),
            Member("T:Target", new XElement(ext + "summary", "local"), new XElement(ext + "param", new XAttribute("name", "x"), "local-x"),
                new XElement(ext + "inheritdoc", new XAttribute("cref", "T:Missing")), Inheritdoc("T:Base")));
        var target = ReadMember(BuildExtendedXml(xml.Path, xpath), "T:Target");
        Assert.Equal("base", target.Element("summary").Value);
        Assert.Equal("base-x", target.Element("param").Value);
        Assert.Equal("local", target.Element(ext + "summary").Value);
        Assert.NotNull(target.Element(ext + "inheritdoc"));
    }

    [Fact]
    public void Extended_strict_namespace_remaps_only_standard_references_and_preserves_legacy_defaults()
    {
        XNamespace ext = "urn:other";
        var from = MethodId(typeof(IXmlNullableSubstitutionSource<,>).GetMethod("Echo"));
        var to = MethodId(typeof(IXmlNullableSubstitutionEqual<,>).GetMethod("Echo"));
        using var xml = new TempXmlFile(Member(from,
                new XElement(ext + "summary", "foreign"),
                new XElement("summary", new XElement(ext + "paramref", new XAttribute("name", "sourceValue")),
                    new XElement("paramref", new XAttribute("name", "sourceValue")))),
            Member(to, new XElement("summary", Inheritdoc(from))));
        var target = ReadMember(BuildExtendedXml(xml.Path, false), to).Element("summary");
        Assert.Equal("sourceValue", (string)target.Element(ext + "paramref").Attribute("name"));
        Assert.Equal("targetValue", (string)target.Element("paramref").Attribute("name"));
        Assert.Contains("found 2", Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(xml.Path, true)).Message);
    }
}
