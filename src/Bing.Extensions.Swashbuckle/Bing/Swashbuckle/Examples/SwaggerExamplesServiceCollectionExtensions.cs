using System;
using System.Linq;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Bing.Swashbuckle.Examples;

/// <summary>注册 Swagger 示例 Provider。</summary>
public static class SwaggerExamplesServiceCollectionExtensions
{
    /// <summary>注册示例 Provider 及其 DTO 默认映射。</summary>
    public static IServiceCollection AddSwaggerExamples(
        this IServiceCollection services,
        Action<SwaggerExamplesRegistrationOptions> configure)
    {
        if (services == null)
        {
            throw new ArgumentNullException(nameof(services));
        }

        if (services.Any(descriptor => descriptor.ServiceType == typeof(SwaggerExamplesRegistry)))
        {
            throw new InvalidOperationException("AddSwaggerExamples can be called only once; add all providers in one registration callback.");
        }

        var options = new SwaggerExamplesRegistrationOptions();
        configure?.Invoke(options);
        var registry = options.BuildRegistry();
        services.AddSingleton(registry);

        foreach (var providerType in options.ProviderTypes)
        {
            services.TryAdd(ServiceDescriptor.Transient(providerType, providerType));
        }

        return services;
    }
}
