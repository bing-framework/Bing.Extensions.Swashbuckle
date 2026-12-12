#nullable enable
using System.Diagnostics.CodeAnalysis;

// 保持 C# 8 语法，供脚本调用不同 SDK 的真实 csc 编译同一份源文件。
namespace XmlDeploymentFixtures
{
    public interface ISource<TElement, TMarker> where TElement : class?
    {
        /// <summary>Return contract for <typeparamref name="TElement"/>.</summary>
        TElement Return();

        /// <summary>Echo <paramref name="sourceValue"/> as <typeparamref name="TElement"/>.</summary>
        /// <param name="sourceValue">The source value.</param>
        TElement Echo(TElement sourceValue);

        /// <summary>Value contract for <typeparamref name="TElement"/>.</summary>
        TElement Value { get; set; }

        /// <summary>Generic contract for <typeparamref name="TElement"/>.</summary>
        TElement Generic<TMethod>(TElement sourceValue);

        /// <summary>Flow contract for <typeparamref name="TElement"/>.</summary>
        [return: MaybeNull] TElement Flow();

        /// <summary>Oblivious contract for <typeparamref name="TElement"/>.</summary>
#nullable disable
        TElement Oblivious();
#nullable enable
    }

    public interface IEqual<TLeft, TRight> : ISource<TLeft?, int>, ISource<TRight, string>
        where TLeft : class
        where TRight : class
    {
        /// <inheritdoc/>
        new TLeft? Return();
        /// <inheritdoc/>
        new TLeft? Echo(TLeft? targetValue);
        /// <inheritdoc/>
        new TLeft? Value { get; set; }
        /// <inheritdoc/>
        new TLeft? Generic<TMethod>(TLeft? targetValue);
        /// <inheritdoc/>
        [return: NotNull] new TLeft? Flow();
        /// <inheritdoc/>
        new TLeft? Oblivious();
    }

    public interface IMismatch<TLeft, TRight> : ISource<TLeft?, int>, ISource<TRight, string>
        where TLeft : class
        where TRight : class
    {
        /// <inheritdoc/>
        new TLeft Return();
        /// <inheritdoc/>
        new TLeft Echo(TLeft targetValue);
        /// <inheritdoc/>
        new TLeft Value { get; set; }
    }

    public interface IDefaultRoot<TElement> where TElement : class
    {
        /// <summary>Root dispatch slot for <paramref name="rootValue"/>.</summary>
        /// <param name="rootValue">Root-slot input.</param>
        TElement Transform(TElement rootValue);
    }

    public interface IDefaultDecoy<TElement> where TElement : class
    {
        /// <summary>Same-name decoy slot for <paramref name="decoyValue"/>.</summary>
        /// <param name="decoyValue">Decoy-slot input.</param>
        TElement Transform(TElement decoyValue);
    }

    public interface IDefaultExplicit<TElement> : IDefaultRoot<TElement>, IDefaultDecoy<TElement>
        where TElement : class
    {
        /// <inheritdoc/>
        TElement IDefaultRoot<TElement>.Transform(TElement explicitValue) => explicitValue;
    }
}
