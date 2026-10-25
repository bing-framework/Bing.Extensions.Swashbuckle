using System.Collections.Generic;

namespace Bing.Swashbuckle.Examples;

/// <summary>为指定 DTO 提供 Swagger 请求或响应示例。</summary>
/// <typeparam name="T">示例对应的数据类型。</typeparam>
public interface ISwaggerExamplesProvider<T>
{
    /// <summary>获取示例列表。</summary>
    IEnumerable<SwaggerExample<T>> GetExamples();
}
