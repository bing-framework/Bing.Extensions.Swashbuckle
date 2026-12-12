using System.Collections.Generic;

namespace Bing.Swashbuckle.Examples;

/// <summary>为指定 DTO 提供 Swagger 请求或响应示例。</summary>
/// <remarks>
/// 文档过滤器在每次生成时创建并同步释放一个 DI 作用域。Provider 及其作用域依赖应支持同步释放；
/// 仅实现 IAsyncDisposable 的作用域服务不适用于此同步扩展点。请预先准备确定性数据，勿在此调用业务接口。
/// </remarks>
/// <typeparam name="T">示例对应的数据类型。</typeparam>
public interface ISwaggerExamplesProvider<T>
{
    /// <summary>获取示例列表。</summary>
    IEnumerable<SwaggerExample<T>> GetExamples();
}
