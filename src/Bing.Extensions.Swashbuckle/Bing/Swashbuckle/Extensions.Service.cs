using System;
using System.Linq;
using Bing.Swashbuckle.Core.Authorization;
using Bing.Swashbuckle.Internals;
using Bing.Swashbuckle.SwaggerGen;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc.ApplicationModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Swashbuckle.AspNetCore.Swagger;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Bing.Swashbuckle;

/// <summary>Swagger 服务扩展。</summary>
public static partial class Extensions
{
    /// <summary>注册应用独立的 Swagger 配置、生成器和命名认证方案。</summary>
    public static IServiceCollection AddSwaggerEx(this IServiceCollection services, Action<SwaggerExOptions> setupAction = null)
    {
#if NET6_0_OR_GREATER
        services.AddEndpointsApiExplorer();
#endif
        var options = services.LastOrDefault(x => x.ServiceType == typeof(SwaggerExOptions))?.ImplementationInstance as SwaggerExOptions;
        if (options == null)
        {
            options = new SwaggerExOptions();
            services.AddSingleton(options);
            services.AddAuthentication().AddCookie(SwaggerAuthorizationOptions.AuthenticationScheme);
            // 宿主自行替换的 SchemeProvider 仍由宿主管理。
            if (services.LastOrDefault(x => x.ServiceType == typeof(IAuthenticationSchemeProvider))?.ImplementationType == typeof(AuthenticationSchemeProvider))
                services.Replace(ServiceDescriptor.Singleton<IAuthenticationSchemeProvider, SwaggerAuthenticationSchemeProvider>());
            services.AddAntiforgery();
            services.TryAddSingleton<ISwaggerAuthorizationSessionStore, MemorySwaggerAuthorizationSessionStore>();
            services.TryAddSingleton<SwaggerLoginLimiter>();
            services.TryAddEnumerable(ServiceDescriptor.Singleton<IConfigureOptions<CookieAuthenticationOptions>, ConfigureSwaggerCookieOptions>());
        }
        setupAction?.Invoke(options);
        services.AddSwaggerDocumentBuilding();
        services.TryAddSingleton<BuildContext>();
        services.TryAddTransient<ISchemaGenerator, FixSchemaGenerator>();
        services.TryAddEnumerable(ServiceDescriptor.Transient<IApplicationModelProvider, ProduceResponseTypeModelProvider>());
        services.AddSwaggerGen();
        services.TryAddEnumerable(ServiceDescriptor.Transient<IConfigureOptions<SwaggerGenOptions>, ConfigureSwaggerGenOptions>());
        if (options.EnableCached) services.AddSwaggerCaching();
        return services;
    }

    /// <summary>添加 Swagger 文档缓存。必须在 AddSwaggerGen 之后调用。</summary>
    public static IServiceCollection AddSwaggerCaching(this IServiceCollection services) => AddSwaggerCaching(services, null);

    /// <summary>添加缓存并配置快照容量与绝对有效期；必须在 AddSwaggerGen 后调用。</summary>
    public static IServiceCollection AddSwaggerCaching(this IServiceCollection services, Action<SwaggerCachingOptions> configure)
    {
        services.AddSwaggerDocumentBuilding();
        services.AddOptions<SwaggerCachingOptions>();
        if (configure != null) services.Configure(configure);
        services.TryAddSingleton<SwaggerDocumentCache>();
        services.TryAddSingleton<ISwaggerDocumentCache>(provider => provider.GetRequiredService<SwaggerDocumentCache>());
#if NET6_0_OR_GREATER
        services.TryAddSingleton(provider => new SwaggerCacheInvalidator(provider.GetRequiredService<SwaggerDocumentCache>()));
#endif
        services.TryAddTransient<CachingSwaggerProvider>();
        services.Replace(ServiceDescriptor.Transient<ISwaggerProvider>(provider => provider.GetRequiredService<CachingSwaggerProvider>()));
        services.Replace(ServiceDescriptor.Transient<IAsyncSwaggerProvider>(provider => provider.GetRequiredService<CachingSwaggerProvider>()));
        return services;
    }
}
