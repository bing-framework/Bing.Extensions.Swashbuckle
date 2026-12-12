using System.Threading;
using System.Threading.Tasks;

namespace Bing.Swashbuckle;

/// <summary>在同步 Swagger 过滤器执行前异步准备已物化的数据；由独立构建作用域管理生命周期。</summary>
public interface ISwaggerDocumentPreparation
{
    /// <summary>按注册顺序准备数据。只把字符串或序列化后的数据写入上下文，不保存 scoped 服务或延迟执行对象。</summary>
    Task PrepareAsync(SwaggerDocumentBuildContext context, CancellationToken cancellationToken);
}
