using System;
using System.Collections.Generic;
using System.Linq;

namespace Bing.Swashbuckle.Examples;

/// <summary>注册 Swagger 示例 Provider 及 DTO 默认映射。</summary>
public sealed class SwaggerExamplesRegistrationOptions
{
    private readonly Dictionary<Type, Type> _defaultProviders = new();
    private readonly Dictionary<Type, HashSet<Type>> _providerModels = new();
    private readonly Dictionary<(Type Model, Type Provider), List<string>> _providerIssues = new();
    private readonly HashSet<Type> _invalidProviders = new();

    internal IEnumerable<Type> ProviderTypes => _providerModels.Keys.Where(providerType => !_invalidProviders.Contains(providerType));

    /// <summary>注册 DTO 的默认示例 Provider。</summary>
    public SwaggerExamplesRegistrationOptions AddDefaultProvider<T, TProvider>()
        where TProvider : class, ISwaggerExamplesProvider<T>
    {
        var modelType = typeof(T);
        var providerType = typeof(TProvider);
        ValidateProvider(providerType);
        if (_defaultProviders.ContainsKey(modelType))
        {
            var existingProvider = _defaultProviders[modelType];
            var issue = $"Multiple default providers were registered for model '{modelType.FullName}', including '{existingProvider.FullName}' and '{providerType.FullName}'.";
            AddProviderIssue(modelType, existingProvider, issue);
            AddProviderIssue(modelType, providerType, issue);
        }
        else
        {
            _defaultProviders.Add(modelType, providerType);
        }

        RegisterProvider(modelType, providerType);
        return this;
    }

    /// <summary>注册仅供操作级示例特性引用的 Provider。</summary>
    public SwaggerExamplesRegistrationOptions AddProvider<T, TProvider>()
        where TProvider : class, ISwaggerExamplesProvider<T>
    {
        var modelType = typeof(T);
        var providerType = typeof(TProvider);
        ValidateProvider(providerType);
        if (_providerModels.TryGetValue(providerType, out var models) && models.Contains(modelType))
        {
            AddProviderIssue(modelType, providerType,
                $"Swagger examples provider '{providerType.FullName}' was registered more than once for model '{modelType.FullName}'.");
        }

        RegisterProvider(modelType, providerType);
        return this;
    }

    internal SwaggerExamplesRegistry BuildRegistry()
    {
        return new SwaggerExamplesRegistry(_defaultProviders, _providerModels, _providerIssues, _invalidProviders);
    }

    private void RegisterProvider(Type modelType, Type providerType)
    {
        if (!_providerModels.TryGetValue(providerType, out var models))
        {
            models = new HashSet<Type>();
            _providerModels.Add(providerType, models);
        }

        models.Add(modelType);
    }

    private void ValidateProvider(Type providerType)
    {
        if (providerType.IsAbstract || providerType.IsInterface || providerType.ContainsGenericParameters)
            _invalidProviders.Add(providerType);
    }

    private void AddProviderIssue(Type modelType, Type providerType, string message)
    {
        var key = (modelType, providerType);
        if (!_providerIssues.TryGetValue(key, out var issues))
        {
            issues = new List<string>();
            _providerIssues.Add(key, issues);
        }

        issues.Add(message);
    }
}
