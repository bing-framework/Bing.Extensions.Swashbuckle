using System;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;

namespace Bing.Swashbuckle.Internals;

// 旧 DI 没有 CreateAsyncScope；检测底层接口，确保现代 scoped 服务的 DisposeAsync 被等待。
internal sealed class SwaggerAsyncScope : IAsyncDisposable
{
    private readonly IServiceScope _scope;
    public SwaggerAsyncScope(IServiceScope scope) => _scope = scope;
    public IServiceProvider ServiceProvider => _scope.ServiceProvider;
    public ValueTask DisposeAsync()
    {
        if (_scope is IAsyncDisposable asyncScope) return asyncScope.DisposeAsync();
        _scope.Dispose();
        return default;
    }
}
