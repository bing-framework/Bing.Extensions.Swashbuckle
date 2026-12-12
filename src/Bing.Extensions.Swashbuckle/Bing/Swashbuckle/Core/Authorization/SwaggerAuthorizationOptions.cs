using System;
using Microsoft.AspNetCore.Http;

namespace Bing.Swashbuckle.Core.Authorization;

/// <summary>Swagger 文档会话选项；不改变宿主的默认认证方案。</summary>
public class SwaggerAuthorizationOptions
{
    /// <summary>显式启用宿主认证；文档不处理宿主登录、退出或凭据。</summary>
    public bool UseHostAuthorization { get; set; }

    /// <summary>宿主认证/Challenge 方案，启用宿主模式时必须指定。</summary>
    public string HostAuthenticationScheme { get; set; }

    /// <summary>附加宿主策略名称；始终要求所选方案已认证。</summary>
    public string HostPolicy { get; set; }

    /// <summary>文档专用的认证方案名称。</summary>
    public const string AuthenticationScheme = "Bing.Swashbuckle";

    /// <summary>会话的绝对有效期，默认八小时，不滑动续期。</summary>
    public TimeSpan ExpireTimeSpan { get; set; } = TimeSpan.FromHours(8);

    /// <summary>Cookie 名称。同域部署多个应用时可分别配置。</summary>
    public string CookieName { get; set; } = "SWAGGER_AUTH_COOKIE";

    /// <summary>Cookie 安全策略；代理部署须先配置转发协议。</summary>
    public CookieSecurePolicy SecurePolicy { get; set; } = CookieSecurePolicy.SameAsRequest;

    /// <summary>同一来源在窗口内允许的失败次数，默认五次；零表示由宿主负责限流。</summary>
    public int LoginFailureLimit { get; set; } = 5;

    /// <summary>失败计数窗口，默认五分钟。</summary>
    public TimeSpan LoginFailureWindow { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>达到失败次数后的锁定时间，默认五分钟。</summary>
    public TimeSpan LoginLockoutDuration { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>实例内最多跟踪的来源数，默认 1024；满额时新来源暂时返回 429。</summary>
    public int MaxTrackedLoginClients { get; set; } = 1024;
}
