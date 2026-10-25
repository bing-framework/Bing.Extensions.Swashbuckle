using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Bing.Swashbuckle.Core.Authorization;

/// <summary>从框架的自动默认方案选择中排除文档专用方案，保留宿主的显式配置。</summary>
internal sealed class SwaggerAuthenticationSchemeProvider : AuthenticationSchemeProvider
{
    private readonly AuthenticationOptions _options;
    public SwaggerAuthenticationSchemeProvider(IOptions<AuthenticationOptions> options) : base(options) => _options = options.Value;

    private async Task<AuthenticationScheme> HostDefaultAsync()
    {
        if (_options.DefaultScheme != null) return await GetSchemeAsync(_options.DefaultScheme);
        // net6/netstandard 程序集也可能被新运行时宿主消费。
        if (typeof(AuthenticationOptions).Assembly.GetName().Version.Major < 7) return null;
        if (AppContext.TryGetSwitch("Microsoft.AspNetCore.Authentication.SuppressAutoDefaultScheme", out var suppressed) && suppressed) return null;
        var hostSchemes = (await GetAllSchemesAsync()).Where(x => x.Name != SwaggerAuthorizationOptions.AuthenticationScheme).ToArray();
        return hostSchemes.Length == 1 ? hostSchemes[0] : null;
    }

    public override Task<AuthenticationScheme> GetDefaultAuthenticateSchemeAsync() =>
        _options.DefaultAuthenticateScheme != null ? GetSchemeAsync(_options.DefaultAuthenticateScheme) : HostDefaultAsync();
    public override Task<AuthenticationScheme> GetDefaultChallengeSchemeAsync() =>
        _options.DefaultChallengeScheme != null ? GetSchemeAsync(_options.DefaultChallengeScheme) : HostDefaultAsync();
    public override Task<AuthenticationScheme> GetDefaultForbidSchemeAsync() =>
        _options.DefaultForbidScheme != null ? GetSchemeAsync(_options.DefaultForbidScheme) : GetDefaultChallengeSchemeAsync();
    public override Task<AuthenticationScheme> GetDefaultSignInSchemeAsync() =>
        _options.DefaultSignInScheme != null ? GetSchemeAsync(_options.DefaultSignInScheme) : HostDefaultAsync();
    public override Task<AuthenticationScheme> GetDefaultSignOutSchemeAsync() =>
        _options.DefaultSignOutScheme != null ? GetSchemeAsync(_options.DefaultSignOutScheme) : GetDefaultSignInSchemeAsync();
}
