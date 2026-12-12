# 宿主授权与共享文档会话

`Authorization.UseHostAuthorization = true` 显式选择宿主模式。默认仍为独立文档账号模式。

## 使用已有 SSO 登录

```csharp
// 宿主先注册自己的 Cookie / OIDC。这里使用已存在的应用 Cookie，
// 该 Cookie 的 ForwardChallenge 可由宿主指向 OIDC。
services.AddAuthorization(options => options.AddPolicy("DocsReader",
    policy => policy.RequireAuthenticatedUser().RequireClaim("docs", "read")));
services.AddSwaggerEx(options =>
{
    options.Authorization.UseHostAuthorization = true;
    options.Authorization.HostAuthenticationScheme = "ApplicationCookie";
    options.Authorization.HostPolicy = "DocsReader";
});
// 管线中先使用宿主的 UseAuthentication / UseAuthorization，再 UseSwaggerEx。
```

方案必须显式指定，空方案在启动时失败。文档 JSON/YAML 未登录返回 401；UI/静态资源发起该方案的 Challenge；策略失败返回 403。策略使用指定方案产生的 Principal 和当前 HttpContext，不覆盖 `HttpContext.User`、宿主默认方案或其他接口的认证状态。

`HostPolicy` 表达上述 Principal 的权限要求；其 `AuthenticationSchemes` 不用于重新认证或合并其他方案。多身份认证逻辑应由宿主方案处理。OIDC 的远程回调不直接产生本地会话，通常应指定它所登录的 Cookie 方案。

宿主模式不创建独立文档会话，旧文档 `/logout` 返回 405，页面不显示独立退出链接。SSO 退出由宿主入口处理。进入文档不等于取得业务 API 凭据，Try it out 仍遵守业务接口的 Bearer/API Key 等授权。

## 多实例独立文档账号

核心提供 `DistributedSwaggerAuthorizationSessionStore`，仅依赖 `IDistributedCache`，不强制引入 Redis 客户端。各实例须配置相同的缓存后端、应用专属前缀、Data Protection 应用名和共享密钥，Cookie 名称/域/路径、过期时间和认证方案也必须一致。

```csharp
// Redis 包、连接配置和持久化密钥目录由宿主部署提供。
services.AddStackExchangeRedisCache(options => options.Configuration = configuration["Redis"]);
services.AddDataProtection()
    .SetApplicationName("Orders.Documentation")
    .PersistKeysToFileSystem(new DirectoryInfo(configuration["SharedDataProtectionKeys"]));
services.AddSwaggerEx(options => options.Authorization.ExpireTimeSpan = TimeSpan.FromHours(1));
services.AddSingleton<ISwaggerAuthorizationSessionStore>(provider =>
    new DistributedSwaggerAuthorizationSessionStore(
        provider.GetRequiredService<IDistributedCache>(),
        provider.GetRequiredService<IDataProtectionProvider>(), "orders-docs"));
```

票据经 Data Protection 加密后存入缓存；随机 256 位会话键。有效期取票据的绝对期限，同时在缓存和读取端检查。`RenewAsync` 不延期也不重新写入，避免退出与并发续期互相竞争导致会话复活。退出删除共享记录，随后各实例拒绝旧 Cookie；已开始处理的请求不会被追溯中断。缓存后端需要满足部署所需的一致性和删除可见性。

本地测试以两个 TestServer、两个存储对象和共享缓存验证跨实例访问/退出；额外覆盖过期记录、篡改记录及应用前缀隔离。测试使用内存实现模拟共享缓存，不把它当成可跨进程部署的 Redis 服务验证。真实身份提供方和缓存集群仍由部署方完成环境验收。
