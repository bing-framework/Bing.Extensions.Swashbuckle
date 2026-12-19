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

单元测试以两个 TestServer 和共享内存缓存覆盖跨实例访问、退出、过期、篡改及应用前缀隔离。以下集成测试另用独立进程和真实 Redis。

## Redis 双实例示例

[.NET 10 示例](../samples/Bing.Samples.Api_v10/RedisDocumentation.cs)仅在指定 `Swagger:Redis` 时启用共享票据和[文档失效通知](cache-restoration.md#redis-streams-示例)。离线导出不连接 Redis。Redis 客户端仅由示例引用，不是核心库的依赖。

| 环境变量 | 两个实例使用相同的值 |
| --- | --- |
| `Swagger__Redis` | StackExchange.Redis 连接配置，从宿主密钥配置注入 |
| `Swagger__ApplicationName` | 部署独有的应用名，用于隔离 Data Protection、票据和通知流 |
| `Swagger__SharedKeys` | 实例共同读写的受保护密钥目录，不能是各容器独立的临时目录 |

在仓库根目录使用 PowerShell 7、.NET 10、Node.js 和**隔离的测试 Redis**。例如 Redis 监听本机 6379 时：

```powershell
$env:SWAGGER_TEST_REDIS = '127.0.0.1:6379'
dotnet test tests/RedisHost.Integration -c Release
npm ci --prefix tests/browser
Push-Location tests/browser
npx playwright install chromium
Pop-Location
./eng/verify-redis-session.ps1
```

第一个命令组构建示例并验证通知。脚本用两个独立的 Kestrel 进程、不同回环端口、同一临时应用名和密钥目录运行浏览器测试。A 登录后 B 无需重登；保存的 Cookie 在退出前访问 A/B 文档都应为 200，B 退出后同一份 Cookie 在 A/B 都应为 401。脚本结束后关闭进程并删除临时密钥目录。测试凭据只用于本机示例，不用于部署。

该验证覆盖独立文档账号，不代表真实 OIDC/SSO。目标环境还需核对代理转发、Cookie 域和路径、密钥权限与轮换、集群故障切换后的退出和绝对过期。远程测试入口为 `verify.yml` 的 `redis-host` 作业。
