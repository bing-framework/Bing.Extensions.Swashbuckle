#nullable enable
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace Bing.Extensions.Swashbuckle.Tests;

[System.AttributeUsage(System.AttributeTargets.Property | System.AttributeTargets.ReturnValue | System.AttributeTargets.Parameter)]
public sealed class XmlNullableMetadataPlaceholderAttribute : System.Attribute
{
}

public interface IXmlNullableSubstitutionSource<TElement, TMarker> where TElement : class?
{
    TElement Return();
    TElement Echo(TElement sourceValue);
    IReadOnlyList<TElement> Nested(IReadOnlyList<TElement> sourceValues);
    TElement[] Array(TElement[] sourceValues);
    TElement? ExplicitMaybe(TElement? sourceValue);
    TElement Value { get; set; }
    TElement this[TElement sourceIndex] { get; set; }
    TElement Generic<TMethod>(TElement sourceValue);
    [return: MaybeNull] TElement WithFlow();
    TElement WithDestinationFlow();
    TElement WithInputFlow([AllowNull] TElement sourceValue);
    [XmlNullableMetadataPlaceholder, MaybeNull] TElement FlowValue { get; set; }
    TElement DestinationFlowValue { get; set; }
}

public interface IXmlNullableSubstitutionEqual<TLeft, TRight> :
    IXmlNullableSubstitutionSource<TLeft?, int>, IXmlNullableSubstitutionSource<TRight, string>
    where TLeft : class
    where TRight : class
{
    new TLeft? Return();
    new TLeft? Echo(TLeft? targetValue);
    new IReadOnlyList<TLeft?> Nested(IReadOnlyList<TLeft?> targetValues);
    new TLeft?[] Array(TLeft?[] targetValues);
    new TLeft? ExplicitMaybe(TLeft? targetValue);
    new TLeft? Value { get; set; }
    new TLeft? this[TLeft? targetIndex] { get; set; }
    new TLeft? Generic<TMethod>(TLeft? targetValue);
    new TLeft? WithFlow();
    [return: NotNull] new TLeft? WithDestinationFlow();
    new TLeft? WithInputFlow(TLeft? targetValue);
    new TLeft? FlowValue { get; set; }
    [XmlNullableMetadataPlaceholder, DisallowNull] new TLeft? DestinationFlowValue { get; set; }
}

public interface IXmlNullableSubstitutionMismatch<TLeft, TRight> :
    IXmlNullableSubstitutionSource<TLeft?, int>, IXmlNullableSubstitutionSource<TRight, string>
    where TLeft : class
    where TRight : class
{
    new TLeft Return();
    new TLeft Echo(TLeft targetValue);
    new IReadOnlyList<TLeft> Nested(IReadOnlyList<TLeft> targetValues);
    new TLeft[] Array(TLeft[] targetValues);
    new TLeft ExplicitMaybe(TLeft targetValue);
    new TLeft Value { get; set; }
    new TLeft this[TLeft targetIndex] { get; set; }
}

public interface IXmlNullableTwoSource<TFirst, TSecond, TMarker>
    where TFirst : class?
    where TSecond : class?
{
    TFirst Mix(TSecond sourceValue);
    TFirst Different(TSecond sourceValue);
}

public interface IXmlNullableTwoDestination<TLeft, TRight> :
    IXmlNullableTwoSource<TLeft?, TRight?, int>, IXmlNullableTwoSource<TRight, TLeft, string>
    where TLeft : class
    where TRight : class
{
    new TLeft? Mix(TRight? targetValue);
    new TLeft? Different(TRight targetValue);
}

#nullable disable
#pragma warning disable CS8632
public interface IXmlNullableMixedObliviousDestination<TLeft, TRight> :
    IXmlNullableTwoSource<TLeft?, TRight, int>, IXmlNullableTwoSource<TRight, TLeft, string>
    where TLeft : class
    where TRight : class
{
#nullable enable
    new TLeft? Mix(TRight targetValue);
}
#pragma warning restore CS8632

public interface IXmlNullableObliviousSubstitutionSource<TElement, TMarker> where TElement : class?
{
#nullable disable
    TElement Return();
#nullable enable
}

public interface IXmlNullableObliviousSubstitutionDestination<TLeft, TRight> :
    IXmlNullableObliviousSubstitutionSource<TLeft?, int>, IXmlNullableObliviousSubstitutionSource<TRight, string>
    where TLeft : class
    where TRight : class
{
    new TLeft? Return();
}

public interface IXmlNullableCompositeSubstitutionDestination<TLeft, TRight> :
    IXmlNullableSubstitutionSource<IReadOnlyList<TLeft?>, int>, IXmlNullableSubstitutionSource<TRight, string>
    where TLeft : class
    where TRight : class
{
    new IReadOnlyList<TLeft?> Return();
}
