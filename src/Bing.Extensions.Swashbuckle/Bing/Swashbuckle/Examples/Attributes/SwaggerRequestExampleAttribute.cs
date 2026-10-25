using System;

namespace Bing.Swashbuckle.Attributes;

/// <summary>为请求体指定操作级 Swagger 示例 Provider。</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
public sealed class SwaggerRequestExampleAttribute : Attribute
{
    /// <summary>创建请求示例声明。</summary>
    public SwaggerRequestExampleAttribute(Type providerType)
    {
        ProviderType = providerType ?? throw new ArgumentNullException(nameof(providerType));
    }

    /// <summary>示例 Provider 类型，必须通过 AddSwaggerExamples 注册。</summary>
    public Type ProviderType { get; }

    /// <summary>指定 MVC 请求参数名称；省略时匹配请求体类型。</summary>
    public string ParameterName { get; set; }

    /// <summary>指定媒体类型；省略时应用于请求体的所有媒体类型。</summary>
    public string ContentType { get; set; }
}
