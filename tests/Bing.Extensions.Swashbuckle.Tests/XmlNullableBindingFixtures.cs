#nullable enable

namespace Bing.Extensions.Swashbuckle.Tests;

public interface IXmlNullableSource<TElement, TMarker>
{
    TElement Parameter(TElement value, string? text);
    string? Return(TElement value);
    TElement Nested(TElement value, Dictionary<string, List<string?>>? data);
    TElement ByRef(TElement value, ref string? text);
    TElement ConstraintNotNull<TMethod>(TElement value) where TMethod : notnull;
    TElement ConstraintClass<TMethod>(TElement value) where TMethod : class?;
    TElement ConstraintNested<TMethod>(TElement value) where TMethod : IEnumerable<string?>;
    TElement EqualParameter(TElement value, string? text);
    Dictionary<string, List<string?>>? EqualReturn(TElement value);
    TElement EqualNotNull<TMethod>(TElement value) where TMethod : notnull;
    TElement EqualClass<TMethod>(TElement value) where TMethod : class?;
    TElement EqualNestedConstraint<TMethod>(TElement value) where TMethod : IEnumerable<string?>;
    string? this[TElement index] { get; set; }
}

public interface IXmlNullableDestination<TLeft, TRight> :
    IXmlNullableSource<TLeft, int>, IXmlNullableSource<TRight, string>
{
    new TLeft Parameter(TLeft value, string text);
    new string Return(TLeft value);
    new TLeft Nested(TLeft value, Dictionary<string, List<string>>? data);
    new TLeft ByRef(TLeft value, ref string text);
    new TLeft ConstraintNotNull<TMethod>(TLeft value);
    new TLeft ConstraintClass<TMethod>(TLeft value) where TMethod : class;
    new TLeft ConstraintNested<TMethod>(TLeft value) where TMethod : IEnumerable<string>;
    new TLeft EqualParameter(TLeft value, string? text);
    new Dictionary<string, List<string?>>? EqualReturn(TLeft value);
    new TLeft EqualNotNull<TMethod>(TLeft value) where TMethod : notnull;
    new TLeft EqualClass<TMethod>(TLeft value) where TMethod : class?;
    new TLeft EqualNestedConstraint<TMethod>(TLeft value) where TMethod : IEnumerable<string?>;
    new string this[TLeft index] { get; set; }
}

#nullable disable

public interface IXmlObliviousSource<TElement, TMarker>
{
    TElement Parameter(TElement value, string text);
}

#nullable enable

public interface IXmlObliviousDestination<TLeft, TRight> :
    IXmlObliviousSource<TLeft, int>, IXmlObliviousSource<TRight, string>
{
    new TLeft Parameter(TLeft value, string text);
}

public interface IXmlNullableOwnerSource<TElement, TMarker> where TElement : class?
{
    TElement Return();
}

public interface IXmlNullableOwnerDestination<TLeft, TRight> :
    IXmlNullableOwnerSource<TLeft?, int>, IXmlNullableOwnerSource<TRight, string>
    where TLeft : class
    where TRight : class
{
    new TLeft Return();
}

public interface IXmlNullableMiddleLeft<TElement> : IXmlNullableSource<TElement, int> { }
public interface IXmlNullableMiddleRight<TElement> : IXmlNullableSource<TElement, string> { }

public interface IXmlNullableTransitiveDestination<TLeft, TRight> :
    IXmlNullableMiddleLeft<TLeft>, IXmlNullableMiddleRight<TRight>
{
    new TLeft EqualParameter(TLeft value, string? text);
}

public interface IXmlNullableAnnotatedMiddle<TElement> : IXmlNullableSource<TElement?, int> where TElement : class { }

public interface IXmlNullableAnnotatedTransitiveDestination<TLeft, TRight> :
    IXmlNullableAnnotatedMiddle<TLeft>, IXmlNullableMiddleRight<TRight> where TLeft : class
{
    new TLeft EqualParameter(TLeft value, string? text);
}
