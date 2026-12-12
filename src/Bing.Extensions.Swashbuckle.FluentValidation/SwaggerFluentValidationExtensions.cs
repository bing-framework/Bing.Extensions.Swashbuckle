using System;
using System.Linq;
using Bing.Swashbuckle.FluentValidation.Internal;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Bing.Swashbuckle.FluentValidation;

/// <summary>可选的 FluentValidation 文档投影服务注册。</summary>
public static class SwaggerFluentValidationExtensions
{
    /// <summary>配置静态请求投影；须同时注册 AddSwaggerGen 或 AddSwaggerEx 以及验证器服务。</summary>
    public static IServiceCollection AddSwaggerFluentValidation(this IServiceCollection services, Action<SwaggerFluentValidationOptions> configure)
    {
        if (services == null) throw new ArgumentNullException(nameof(services));
        if (configure == null) throw new ArgumentNullException(nameof(configure));
        var descriptor = services.FirstOrDefault(x => x.ServiceType == typeof(SwaggerFluentValidationOptions));
        if (descriptor != null && descriptor.ImplementationInstance is not SwaggerFluentValidationOptions)
            throw new InvalidOperationException("Use AddSwaggerFluentValidation to configure the adapter.");
        var options = (SwaggerFluentValidationOptions)descriptor?.ImplementationInstance ?? new SwaggerFluentValidationOptions();
        configure(options);
        if (descriptor == null) services.AddSingleton(options);
        // 延迟读取最终注册表，允许验证器在适配器之前或之后注册。
        services.TryAddSingleton<ValidatorRegistrationCatalog>(_ => new ValidatorRegistrationCatalog(services));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPostConfigureOptions<SwaggerGenOptions>, ConfigureValidationFilters>());
        return services;
    }
}

internal sealed class ConfigureValidationFilters : IPostConfigureOptions<SwaggerGenOptions>
{
    public void PostConfigure(string name, SwaggerGenOptions options)
    {
        if (!options.OperationFilterDescriptors.Any(x => x.Type == typeof(ValidationOperationMarkerFilter)))
            options.OperationFilter<ValidationOperationMarkerFilter>();
        if (!options.DocumentFilterDescriptors.Any(x => x.Type == typeof(SwaggerFluentValidationDocumentFilter)))
            options.DocumentFilter<SwaggerFluentValidationDocumentFilter>();
    }
}
