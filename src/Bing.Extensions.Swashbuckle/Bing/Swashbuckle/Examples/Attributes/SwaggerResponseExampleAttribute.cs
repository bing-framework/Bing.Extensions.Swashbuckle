using System;

namespace Bing.Swashbuckle.Attributes;

/// <summary>为指定状态码和媒体类型指定操作级 Swagger 响应示例 Provider。</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
public sealed class SwaggerResponseExampleAttribute : Attribute
{
    /// <summary>创建状态码 200 的响应示例声明。</summary>
    public SwaggerResponseExampleAttribute(Type providerType)
        : this(200, providerType)
    {
    }

    /// <summary>创建指定状态码的响应示例声明。</summary>
    public SwaggerResponseExampleAttribute(int statusCode, Type providerType)
    {
        if (statusCode < 100 || statusCode > 599)
        {
            throw new ArgumentOutOfRangeException(nameof(statusCode), statusCode, "An HTTP status code must be between 100 and 599.");
        }

        StatusCode = statusCode;
        ProviderType = providerType ?? throw new ArgumentNullException(nameof(providerType));
    }

    /// <summary>HTTP 状态码。</summary>
    public int StatusCode { get; }

    /// <summary>示例 Provider 类型，必须通过 AddSwaggerExamples 注册。</summary>
    public Type ProviderType { get; }

    /// <summary>指定媒体类型；省略时应用于该响应的所有媒体类型。</summary>
    public string ContentType { get; set; }
}
