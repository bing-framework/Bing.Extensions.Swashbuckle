using System.Reflection;
using System.Xml.Linq;
using Xunit;

namespace Bing.Extensions.Swashbuckle.Tests;

public interface IXmlDispatchRoot
{
    string Read(string value) => "root";
    string this[int index] => "root";
}

public interface IXmlDispatchLeft : IXmlDispatchRoot
{
    string IXmlDispatchRoot.Read(string left) => "left";
    string IXmlDispatchRoot.this[int left] => "left";
}

public interface IXmlDispatchRight : IXmlDispatchRoot
{
    string IXmlDispatchRoot.Read(string right) => "right";
}

public interface IXmlDispatchPass : IXmlDispatchRoot
{
    new string Read(string hidden) => "hidden";
}

public interface IXmlDispatchWinner : IXmlDispatchPass, IXmlDispatchLeft
{
    string IXmlDispatchRoot.Read(string winner) => "winner";
}

public interface IXmlDispatchReabstract : IXmlDispatchLeft
{
    abstract string IXmlDispatchRoot.Read(string required);
    abstract string IXmlDispatchRoot.this[int required] { get; }
}

public interface IXmlDispatchDiamond : IXmlDispatchLeft, IXmlDispatchRight
{
    string IXmlDispatchRoot.Read(string resolved) => "resolved";
}

public sealed class XmlDispatchConsumer : IXmlDispatchWinner { }
public sealed class XmlDispatchResolved : IXmlDispatchDiamond { }

public sealed class XmlDispatchConcrete : IXmlDispatchReabstract
{
    public string Read(string concrete) => "concrete";
    public string this[int concrete] => "concrete";
}

public sealed class XmlDispatchConflict : IXmlDispatchLeft, IXmlDispatchRight
{
    public string Read(string concrete) => "concrete";
}

public interface IXmlDispatchGeneric<TValue, TMarker>
{
    TValue Read(TValue original) => original;
}

public interface IXmlDispatchMultiple<TFirst, TSecond> :
    IXmlDispatchGeneric<TFirst, int>, IXmlDispatchGeneric<TSecond, string>
{
    TSecond IXmlDispatchGeneric<TSecond, string>.Read(TSecond result) => result;
}

public interface IXmlAritySource
{
    void Choose();
    void Choose<T>();
    void Only<T>();
    void Only<T, TOther>();
}

public interface IXmlArityTarget : IXmlAritySource
{
    new void Choose<TValue>();
    new void Only<TValue>();
}

public sealed partial class XmlCommentsTests
{
    private const string DispatchNs = "Bing.Extensions.Swashbuckle.Tests.";
    private const string DispatchPrefix = "M:" + DispatchNs;
    private const string DispatchRead = ".Bing#Extensions#Swashbuckle#Tests#IXmlDispatchRoot#Read(System.String)";
    private const string DispatchItem = ".Bing#Extensions#Swashbuckle#Tests#IXmlDispatchRoot#Item(System.Int32)";
    private const string RootRead = DispatchPrefix + "IXmlDispatchRoot.Read(System.String)";
    private const string LeftRead = DispatchPrefix + "IXmlDispatchLeft" + DispatchRead;
    private const string RightRead = DispatchPrefix + "IXmlDispatchRight" + DispatchRead;
    private const string WinnerRead = DispatchPrefix + "IXmlDispatchWinner" + DispatchRead;
    private const string RequiredRead = DispatchPrefix + "IXmlDispatchReabstract" + DispatchRead;
    private const string DiamondRead = DispatchPrefix + "IXmlDispatchDiamond" + DispatchRead;
    private const string ConflictRead = DispatchPrefix + "XmlDispatchConflict.Read(System.String)";
    private const string ConcreteRead = DispatchPrefix + "XmlDispatchConcrete.Read(System.String)";
    private const string RootItem = "P:" + DispatchNs + "IXmlDispatchRoot.Item(System.Int32)";
    private const string LeftItem = "P:" + DispatchNs + "IXmlDispatchLeft" + DispatchItem;
    private const string RequiredItem = "P:" + DispatchNs + "IXmlDispatchReabstract" + DispatchItem;
    private const string ConcreteItem = "P:" + DispatchNs + "XmlDispatchConcrete.Item(System.Int32)";

    [Fact]
    public void Interface_dispatch_agrees_with_runtime_slots()
    {
        IXmlDispatchRoot winner = new XmlDispatchConsumer();
        Assert.Equal("winner", winner.Read(""));
        Assert.Equal("left", winner[0]);
        Assert.Equal("hidden", ((IXmlDispatchPass)winner).Read(""));
        Assert.Equal("resolved", ((IXmlDispatchRoot)new XmlDispatchResolved()).Read(""));
        IXmlDispatchRoot concrete = new XmlDispatchConcrete();
        Assert.Equal("concrete", concrete.Read(""));
        Assert.Equal("concrete", concrete[0]);
    }

    [Theory]
    [InlineData(RootRead, "value", LeftRead, "left")]
    [InlineData(RootRead, "value", WinnerRead, "winner")]
    [InlineData(RootItem, "index", LeftItem, "left")]
    [InlineData(LeftRead, "left", WinnerRead, "winner")]
    [InlineData(LeftRead, "left", RequiredRead, "required")]
    [InlineData(LeftItem, "left", RequiredItem, "required")]
    [InlineData(RequiredRead, "required", ConcreteRead, "concrete")]
    [InlineData(RequiredItem, "required", ConcreteItem, "concrete")]
    public void Interface_dispatch_inherits_slot_and_remaps_arguments(string from, string source, string to, string expected)
    {
        using var xml = new TempXmlFile(
            Member(from, new XElement("summary", new XElement("paramref", new XAttribute("name", source))),
                new XElement("param", new XAttribute("name", source), "description")),
            Member(to, new XElement("inheritdoc")));
        var result = ReadMember(CreateMergedDocument(xml.Path, true), to);
        Assert.Equal(expected, (string)result.Element("param")?.Attribute("name"));
        Assert.Equal(expected, (string)result.Descendants("paramref").Single().Attribute("name"));
    }

    [Theory]
    [InlineData(WinnerRead, LeftRead)]
    [InlineData(ConcreteRead, RequiredRead)]
    public void Interface_dispatch_uses_most_specific_document_even_when_root_or_new_has_docs(string to, string preferred)
    {
        using var xml = new TempXmlFile(
            Member(RootRead, new XElement("summary", "root")),
            Member(DispatchPrefix + "IXmlDispatchPass.Read(System.String)", new XElement("summary", "hidden")),
            Member(preferred, new XElement("summary", "preferred")),
            Member(to, new XElement("inheritdoc")));
        Assert.Equal("preferred", ReadMember(CreateMergedDocument(xml.Path, true), to).Element("summary")?.Value);
    }

    [Theory]
    [InlineData(DiamondRead)]
    [InlineData(ConflictRead)]
    public void Interface_dispatch_rejects_unordered_documented_branches_unless_cref_is_specified(string to)
    {
        var left = Member(LeftRead, new XElement("summary", "left"));
        var right = Member(RightRead, new XElement("summary", "right"));
        var root = Member(RootRead, new XElement("summary", "root"));
        using var ambiguous = new TempXmlFile(root, left, right, Member(to, new XElement("inheritdoc")));
        var error = Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(ambiguous.Path, true));
        Assert.Contains("ambiguous", error.Message);
        Assert.Contains(LeftRead, error.Message);
        Assert.Contains(RightRead, error.Message);
        using var selected = new TempXmlFile(root, left, right, Member(to, Inheritdoc(RightRead)));
        Assert.Equal("right", ReadMember(CreateMergedDocument(selected.Path, true), to).Element("summary")?.Value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Interface_dispatch_identifies_exact_generic_slot(bool explicitCref)
    {
        const string from = DispatchPrefix + "IXmlDispatchGeneric`2.Read(`0)";
        var method = typeof(IXmlDispatchMultiple<,>).GetMethods(BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly).Single();
        var to = DispatchPrefix + "IXmlDispatchMultiple`2." +
            method.Name.Replace('.', '#').Replace('<', '{').Replace('>', '}') + "(`1)";
        using var xml = new TempXmlFile(
            Member(from, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TValue")))),
            Member(to, explicitCref ? Inheritdoc(from) : new XElement("inheritdoc")));
        Assert.Equal("TSecond", (string)ReadMember(CreateMergedDocument(xml.Path, true), to).Descendants("typeparamref").Single().Attribute("name"));
    }

    [Fact]
    public void Interface_dispatch_compiler_ids_take_priority_over_colliding_legacy_method_aliases()
    {
        const string source = DispatchPrefix + "IXmlAritySource.Choose";
        const string target = DispatchPrefix + "IXmlArityTarget.Choose``1";
        using var xml = new TempXmlFile(Member(source, new XElement("summary", "nongeneric")),
            Member(source + "``1", new XElement("summary", "generic")), Member(target, new XElement("inheritdoc")));
        Assert.Equal("generic", ReadMember(CreateMergedDocument(xml.Path, true), target).Element("summary")?.Value);
        using var missing = new TempXmlFile(Member(source, new XElement("summary", "nongeneric")), Member(target, new XElement("inheritdoc")));
        Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(missing.Path, true));

        const string alias = DispatchPrefix + "IXmlAritySource.Only";
        using var ambiguous = new TempXmlFile(Member(alias, new XElement("summary", "ambiguous")),
            Member(DispatchPrefix + "IXmlArityTarget.Only``1", Inheritdoc(alias)));
        Assert.Contains("ambiguous", Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(ambiguous.Path, true)).Message);
    }
}
