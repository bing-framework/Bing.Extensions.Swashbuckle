using System;
using System.Collections.Generic;
using System.Linq;

namespace Bing.Swashbuckle.Examples;

internal sealed class SwaggerExamplesRegistry
{
    private readonly IReadOnlyDictionary<Type, Type> _defaultProviders;
    private readonly IReadOnlyDictionary<Type, HashSet<Type>> _providerModels;
    private readonly IReadOnlyDictionary<(Type Model, Type Provider), string[]> _providerIssues;
    private readonly ISet<Type> _invalidProviders;

    public SwaggerExamplesRegistry(
        IDictionary<Type, Type> defaultProviders,
        IDictionary<Type, HashSet<Type>> providerModels,
        IDictionary<(Type Model, Type Provider), List<string>> providerIssues,
        ISet<Type> invalidProviders)
    {
        _defaultProviders = new Dictionary<Type, Type>(defaultProviders);
        _providerModels = providerModels.ToDictionary(pair => pair.Key, pair => new HashSet<Type>(pair.Value));
        _providerIssues = providerIssues.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray());
        _invalidProviders = new HashSet<Type>(invalidProviders);
    }

    public bool TryGetDefaultProvider(Type modelType, out Type providerType)
    {
        modelType = Nullable.GetUnderlyingType(modelType) ?? modelType;
        return _defaultProviders.TryGetValue(modelType, out providerType);
    }

    public bool IsRegistered(Type providerType) => _providerModels.ContainsKey(providerType);

    public Type GetProviderModelType(Type providerType, Type expectedModelType = null, string target = null)
    {
        var targetDescription = string.IsNullOrWhiteSpace(target) ? string.Empty : $" for {target}";
        if (_invalidProviders.Contains(providerType))
        {
            var modelDescription = expectedModelType?.FullName;
            if (string.IsNullOrWhiteSpace(modelDescription) &&
                _providerModels.TryGetValue(providerType, out var registeredModels) && registeredModels.Count == 1)
                modelDescription = registeredModels.Single().FullName;
            modelDescription ??= "an unresolved model";
            throw new InvalidOperationException(
                $"Swagger examples provider '{providerType.FullName}' for model '{modelDescription}' is not a concrete closed type{targetDescription}.");
        }

        if (!_providerModels.TryGetValue(providerType, out var modelTypes))
        {
            throw new InvalidOperationException(
                $"Swagger examples provider '{providerType.FullName}' is not registered with AddSwaggerExamples{targetDescription}.");
        }

        expectedModelType = expectedModelType == null
            ? null
            : Nullable.GetUnderlyingType(expectedModelType) ?? expectedModelType;

        if (expectedModelType != null)
        {
            ThrowProviderIssues(expectedModelType, providerType, targetDescription);
            if (!modelTypes.Contains(expectedModelType))
            {
                throw new InvalidOperationException(
                    $"Swagger examples provider '{providerType.FullName}' is not registered for model '{expectedModelType.FullName}'{targetDescription}.");
            }

            return expectedModelType;
        }

        if (modelTypes.Count != 1)
        {
            throw new InvalidOperationException(
                $"Swagger examples provider '{providerType.FullName}' implements multiple model types{targetDescription}; specify a matching request parameter or response model.");
        }

        var modelType = modelTypes.Single();
        ThrowProviderIssues(modelType, providerType, targetDescription);
        return modelType;
    }

    private void ThrowProviderIssues(Type modelType, Type providerType, string targetDescription)
    {
        if (_providerIssues.TryGetValue((modelType, providerType), out var issues))
        {
            throw new InvalidOperationException(
                $"Invalid Swagger examples registration for model '{modelType.FullName}' and provider '{providerType.FullName}'{targetDescription}: {string.Join(" ", issues)}");
        }
    }
}
