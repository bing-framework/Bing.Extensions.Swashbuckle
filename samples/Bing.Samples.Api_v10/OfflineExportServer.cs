using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http.Features;

/// <summary>离线导出专用宿主：初始化端点目录，但不绑定端口、不处理 HTTP 请求。</summary>
internal sealed class OfflineExportServer : IServer
{
    public IFeatureCollection Features { get; } = new FeatureCollection();
    public OfflineExportServer() => Features.Set<IServerAddressesFeature>(new ServerAddressesFeature());
    public Task StartAsync<TContext>(IHttpApplication<TContext> application, CancellationToken cancellationToken) where TContext : notnull
        => Task.CompletedTask;
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public void Dispose() { }
}
