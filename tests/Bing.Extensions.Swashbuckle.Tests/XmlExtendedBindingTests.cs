#nullable enable
using System.Diagnostics.CodeAnalysis;
using System.Xml.Linq;
using Xunit;

namespace Bing.Extensions.Swashbuckle.Tests;

public interface IXmlShapeSource<TValue, TName, TMarker> where TValue : class?
{
    TValue Read(TName name);
    TValue? Optional(TName name);
    IReadOnlyList<TValue?[]> Wrap(TName name);
    TValue Constrained<T>(TName name) where T : IEnumerable<TValue>;
    TValue NotNull<T>(TName name) where T : notnull;
    TValue Class<T>(TName name) where T : class?;
    bool TryRead(TName name, [NotNullWhen(true)] out TValue? value);
    [return: NotNullIfNotNull(nameof(input))] TValue? Copy(TValue? input, TValue? other);
    [return: MaybeNull] TValue Output([AllowNull] TValue input);
    [MemberNotNullWhen(true, nameof(State))] bool Check(TValue input);
    [MemberNotNull(nameof(State), nameof(Current))] void Initialize(TValue input);
    [DoesNotReturn] void Fail(TValue input);
    void Guard(TValue input, [DoesNotReturnIf(false)] bool condition);
    bool Find(TName name, [MaybeNullWhen(false)] out TValue value);
    [return: NotNull] TValue? Required(TValue? input);
    string? State { get; }
    [DisallowNull] TValue? Current { get; set; }
}

public interface IXmlShapeEqual<TKey> :
    IXmlShapeSource<Dictionary<string, List<TKey?[]?>?>?, TKey, int>, IXmlShapeSource<string, TKey, string>
    where TKey : class
{
    new Dictionary<string, List<TKey?[]?>?>? Read(TKey key);
    new Dictionary<string, List<TKey?[]?>?>? Optional(TKey key);
    new IReadOnlyList<Dictionary<string, List<TKey?[]?>?>?[]> Wrap(TKey key);
    new Dictionary<string, List<TKey?[]?>?>? Constrained<TNew>(TKey key) where TNew : IEnumerable<Dictionary<string, List<TKey?[]?>?>?>;
}

public interface IXmlShapeMismatch<TKey> :
    IXmlShapeSource<Dictionary<string, List<TKey?[]?>?>?, TKey, int>, IXmlShapeSource<string, TKey, string>
    where TKey : class
{
    new Dictionary<string, List<TKey?[]?>?> Read(TKey key);
    new Dictionary<string, List<TKey[]?>?>? Optional(TKey key);
    new IReadOnlyList<Dictionary<string, List<TKey?[]>?>?[]> Wrap(TKey key);
    new Dictionary<string, List<TKey?[]?>?>? Constrained<TNew>(TKey key) where TNew : IEnumerable<Dictionary<string, List<TKey?[]?>?> >;
}

public interface IXmlArrayShape<TKey> :
    IXmlShapeSource<string?[], TKey, int>, IXmlShapeSource<object, TKey, string>
{
    new string?[] Read(TKey key);
    new string?[]? Optional(TKey key);
    new IReadOnlyList<string?[]?[]> Wrap(TKey key);
}

public interface IXmlConcreteShape<TKey> :
    IXmlShapeSource<string?, TKey, int>, IXmlShapeSource<object, TKey, string>
{
    new string? Read(TKey key);
    new string? Optional(TKey key);
    new IReadOnlyList<string?[]> Wrap(TKey key);
}

public interface IXmlContractEqual<TKey> :
    IXmlShapeSource<TKey?, TKey, int>, IXmlShapeSource<string, TKey, string> where TKey : class
{
    new TKey? Constrained<TNew>(TKey key) where TNew : IEnumerable<TKey?>;
    new TKey? NotNull<TNew>(TKey key) where TNew : notnull;
    new TKey? Class<TNew>(TKey key) where TNew : class?;
    new bool TryRead(TKey key, [NotNullWhen(true)] out TKey? result);
    [return: NotNullIfNotNull(nameof(first))] new TKey? Copy(TKey? first, TKey? second);
    [return: MaybeNull] new TKey? Output([AllowNull] TKey? first);
    [MemberNotNullWhen(true, nameof(State))] new bool Check(TKey? first);
    [MemberNotNull(nameof(Current)), MemberNotNull(nameof(State))] new void Initialize(TKey? first);
    [DoesNotReturn] new void Fail(TKey? first);
    new void Guard(TKey? first, [DoesNotReturnIf(false)] bool valid);
    new bool Find(TKey key, [MaybeNullWhen(false)] out TKey? result);
    [return: NotNull] new TKey? Required(TKey? first);
    new string? State { get; }
    [DisallowNull] new TKey? Current { get; set; }
}

public interface IXmlContractMismatch<TKey> :
    IXmlShapeSource<TKey?, TKey, int>, IXmlShapeSource<string, TKey, string> where TKey : class
{
    new TKey? Constrained<TNew>(TKey key) where TNew : IEnumerable<TKey>;
    new TKey? NotNull<TNew>(TKey key);
    new TKey? Class<TNew>(TKey key) where TNew : class;
    new bool TryRead(TKey key, [NotNullWhen(false)] out TKey? result);
    [return: NotNullIfNotNull(nameof(second))] new TKey? Copy(TKey? first, TKey? second);
    [return: MaybeNull] new TKey? Output([DisallowNull] TKey? first);
    [MemberNotNullWhen(false, nameof(State))] new bool Check(TKey? first);
    [MemberNotNull(nameof(Current))] new void Initialize(TKey? first);
    new void Fail(TKey? first);
    new void Guard(TKey? first, [DoesNotReturnIf(true)] bool valid);
    new bool Find(TKey key, [MaybeNullWhen(true)] out TKey? result);
    new TKey? Required(TKey? first);
    new string? State { get; }
    [AllowNull] new TKey? Current { get; set; }
}

#nullable restore
public sealed partial class XmlCommentsTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Extended_xml_binding_accepts_compiler_generic_method_ids(bool explicitCref)
    {
        const string from = "M:Bing.Extensions.Swashbuckle.Tests.IXmlShapeSource`3.Constrained``1(`1)";
        const string to = "M:Bing.Extensions.Swashbuckle.Tests.IXmlShapeEqual`1.Constrained``1(`0)";
        using var xml = new TempXmlFile(
            Member(from, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TName")),
                new XElement("typeparamref", new XAttribute("name", "T")))),
            Member(to, explicitCref ? Inheritdoc(from) : new XElement("inheritdoc")));
        var references = ReadMember(CreateMergedDocument(xml.Path, true), to).Descendants("typeparamref");
        Assert.Equal(new[] { "TKey", "TNew" }, references.Select(e => (string)e.Attribute("name")));
    }

    public static IEnumerable<object[]> ExtendedXmlBindings()
    {
        foreach (var explicitCref in new[] { false, true })
        {
            foreach (var name in new[] { "Read", "Optional", "Wrap", "Constrained" })
            {
                yield return new object[] { typeof(IXmlShapeEqual<>), name, explicitCref, true };
                yield return new object[] { typeof(IXmlShapeMismatch<>), name, explicitCref, false };
                if (name != "Constrained")
                {
                    yield return new object[] { typeof(IXmlArrayShape<>), name, explicitCref, true };
                    yield return new object[] { typeof(IXmlConcreteShape<>), name, explicitCref, true };
                }
            }
            foreach (var name in new[] { "Constrained", "NotNull", "Class", "TryRead", "Copy", "Output", "Check", "Current",
                         "Initialize", "Fail", "Guard", "Find", "Required" })
            {
                yield return new object[] { typeof(IXmlContractEqual<>), name, explicitCref, true };
                yield return new object[] { typeof(IXmlContractMismatch<>), name, explicitCref, false };
            }
        }
    }

    [Theory]
    [MemberData(nameof(ExtendedXmlBindings))]
    public void Extended_xml_binding_requires_equivalent_contracts(Type destination, string name, bool explicitCref, bool matches)
    {
        string Id(Type type) => name == "Current"
            ? global::Swashbuckle.AspNetCore.SwaggerGen.XmlCommentsNodeNameHelper.GetMemberNameForFieldOrProperty(type.GetProperty(name))
            : MethodId(type.GetMethod(name));

        var from = Id(typeof(IXmlShapeSource<,,>));
        var to = Id(destination);
        using var xml = new TempXmlFile(
            Member(from, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TName")))),
            Member(to, new XElement("summary", explicitCref ? Inheritdoc(from) : new XElement("inheritdoc"))));
        if (!matches)
        {
            var error = Assert.Throws<InvalidOperationException>(() => CreateMergedDocument(xml.Path, true));
            Assert.Contains(to, error.Message);
            return;
        }
        var summary = ReadMember(CreateMergedDocument(xml.Path, true), to).Element("summary");
        Assert.Equal("TKey", (string)summary.Element("typeparamref").Attribute("name"));
    }
}
