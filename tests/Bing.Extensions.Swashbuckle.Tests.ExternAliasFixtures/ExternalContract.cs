namespace XmlExternAliasFixture
{
    public interface IExternal<TSource>
    {
        TSource this[TSource sourceIndex] { get; set; }
        TSource Value { get; set; }
    }
}
