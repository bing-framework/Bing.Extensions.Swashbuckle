using System;
using Bing.Swashbuckle.Internals;
using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Bing.Swashbuckle.Examples;

internal interface ISwaggerExample
{
    string Name { get; }
    bool HasContent { get; }
    OpenApiExample ToOpenApiExample(ISerializerDataContractResolver resolver);
}

/// <summary>一个命名的 Swagger 请求或响应示例。</summary>
/// <typeparam name="T">示例对应的数据类型。</typeparam>
public sealed class SwaggerExample<T> : ISwaggerExample
{
    private readonly string _content;

    /// <summary>创建 JSON 示例。</summary>
    public SwaggerExample(string name, T value, string summary = null, string description = null)
        : this(name, value, summary, description, null)
    {
    }

    private SwaggerExample(string name, T value, string summary, string description, string content)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("An example name is required.", nameof(name));
        }

        Name = name;
        Value = value;
        Summary = summary;
        Description = description;
        _content = content;
    }

    /// <summary>示例名称；Single 模式下可使用 default 指定首选示例。</summary>
    public string Name { get; }

    /// <summary>示例摘要。</summary>
    public string Summary { get; }

    /// <summary>示例说明。</summary>
    public string Description { get; }

    /// <summary>示例对象值。</summary>
    public T Value { get; }

    /// <summary>创建非 JSON 媒体类型的原始文本示例。</summary>
    /// <param name="content">原始内容，作为 OpenAPI 字符串值写入。</param>
    /// <param name="name">示例名称。</param>
    /// <param name="summary">示例摘要。</param>
    /// <param name="description">示例说明。</param>
    public static SwaggerExample<T> Content(
        string content,
        string name = "default",
        string summary = null,
        string description = null)
    {
        if (content == null)
        {
            throw new ArgumentNullException(nameof(content));
        }

        return new SwaggerExample<T>(name, default, summary, description, content);
    }

    internal bool HasContent => _content != null;

    bool ISwaggerExample.HasContent => HasContent;

    internal OpenApiExample ToOpenApiExample(ISerializerDataContractResolver resolver)
    {
        IOpenApiAny value;
        if (HasContent)
        {
            value = new OpenApiString(_content);
        }
        else
        {
            var contract = resolver.GetDataContractForType(typeof(T));
            value = LosslessOpenApiJson.CreateAny(contract.JsonConverter(Value));
        }

        return new OpenApiExample
        {
            Summary = Summary,
            Description = Description,
            Value = value
        };
    }

    OpenApiExample ISwaggerExample.ToOpenApiExample(ISerializerDataContractResolver resolver) => ToOpenApiExample(resolver);
}
