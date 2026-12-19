using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

/// <summary>仅用于本地演示；生产环境应使用宿主真正的 JWT/API Key 验证器。</summary>
public sealed class DemoAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
#if NET8_0_OR_GREATER
    public DemoAuthenticationHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder) : base(options, logger, encoder) { }
#else
    public DemoAuthenticationHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder, ISystemClock clock)
        : base(options, logger, encoder, clock) { }
#endif

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var accepted = Scheme.Name == "DemoBearer"
            ? Request.Headers.Authorization == "Bearer demo-bearer"
            : Request.Query["api_key"] == "demo-query-key";
        return Task.FromResult(accepted
            ? AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.Name, "demo") }, Scheme.Name)), Scheme.Name))
            : AuthenticateResult.NoResult());
    }
}
