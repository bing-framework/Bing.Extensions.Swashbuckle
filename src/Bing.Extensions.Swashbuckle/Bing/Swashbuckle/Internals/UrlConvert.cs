using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Microsoft.OpenApi;
using Microsoft.OpenApi.Interfaces;
using Microsoft.OpenApi.Models;
using Microsoft.OpenApi.Writers;

namespace Bing.Swashbuckle.Internals;

/// <summary>
/// Url转换
/// </summary>
internal class UrlConvert
{
    /// <summary>
    /// 转换键
    /// </summary>
    /// <param name="paths">路径字典</param>
    /// <param name="func">转换函数</param>
    public static OpenApiPaths ConvertKeys(OpenApiPaths paths, Func<string, string> func)
    {
        var result = new OpenApiPaths();
        foreach (var path in paths)
        {
            var convertedKey = func(path.Key);
            if (!result.TryGetValue(convertedKey, out var existing))
            {
                result[convertedKey] = path.Value == null ? null : new OpenApiPathItem(path.Value);
                continue;
            }

            if (path.Value == null)
                continue;

            var incoming = new OpenApiPathItem(path.Value);
            if (existing == null)
            {
                result[convertedKey] = incoming;
                continue;
            }

            MergePathItems(existing, incoming, convertedKey);
        }
        return result;
    }

    private static void MergePathItems(OpenApiPathItem existing, OpenApiPathItem incoming, string convertedKey)
    {
        if (existing.Reference != null || incoming.Reference != null ||
            existing.UnresolvedReference || incoming.UnresolvedReference)
        {
            throw new InvalidOperationException(
                $"URL conversion cannot merge referenced path items mapped to '{convertedKey}'.");
        }

        var existingOperations = existing.Operations ?? new Dictionary<OperationType, OpenApiOperation>();
        var incomingOperations = incoming.Operations ?? new Dictionary<OperationType, OpenApiOperation>();
        foreach (var operationType in incomingOperations.Keys)
        {
            if (existingOperations.ContainsKey(operationType))
                throw new InvalidOperationException(
                    $"URL conversion maps multiple operations to '{convertedKey}' with the same HTTP method '{operationType}'.");
        }

        existing.Summary = MergePathText(existing.Summary, incoming.Summary, "summary", convertedKey);
        existing.Description = MergePathText(existing.Description, incoming.Description, "description", convertedKey);
        MergeExtensions(existing, incoming, convertedKey);

        var mergedOperations = new Dictionary<OperationType, OpenApiOperation>();
        foreach (var operation in existingOperations)
        {
            mergedOperations.Add(operation.Key, ApplyPathItemSettings(
                operation.Value, existing.Parameters, existing.Servers));
        }
        foreach (var operation in incomingOperations)
        {
            mergedOperations.Add(operation.Key, ApplyPathItemSettings(
                operation.Value, incoming.Parameters, incoming.Servers));
        }

        existing.Operations = mergedOperations;
        existing.Parameters = null;
        existing.Servers = null;
    }

    private static OpenApiOperation ApplyPathItemSettings(
        OpenApiOperation operation,
        IList<OpenApiParameter> pathParameters,
        IList<OpenApiServer> pathServers)
    {
        if (operation == null)
            return null;

        var result = new OpenApiOperation(operation)
        {
            Parameters = operation.Parameters?.Select(CloneParameter).ToList(),
            Servers = operation.Servers?.Select(CloneServer).ToList()
        };

        if (pathParameters != null)
        {
            result.Parameters ??= new List<OpenApiParameter>();
            foreach (var parameter in pathParameters)
            {
                if (parameter == null || result.Parameters.Any(existing => SameParameter(existing, parameter)))
                    continue;

                result.Parameters.Add(CloneParameter(parameter));
            }
        }

        if (pathServers != null && pathServers.Count > 0 && (operation.Servers == null || operation.Servers.Count == 0))
            result.Servers = pathServers.Select(CloneServer).ToList();

        return result;
    }

    private static OpenApiParameter CloneParameter(OpenApiParameter parameter) =>
        parameter == null ? null : new OpenApiParameter(parameter);

    private static OpenApiServer CloneServer(OpenApiServer server) =>
        server == null ? null : new OpenApiServer(server);

    private static bool SameParameter(OpenApiParameter left, OpenApiParameter right)
    {
        if (left == null || right == null || left.In != right.In)
            return false;

        if (left.Name != null && right.Name != null)
            return string.Equals(left.Name, right.Name,
                left.In == ParameterLocation.Header ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

        return left.Reference != null && right.Reference != null &&
               left.Reference.Type == right.Reference.Type &&
               string.Equals(left.Reference.ExternalResource, right.Reference.ExternalResource, StringComparison.Ordinal) &&
               string.Equals(left.Reference.Id, right.Reference.Id, StringComparison.Ordinal);
    }

    private static string MergePathText(string existing, string incoming, string fieldName, string convertedKey)
    {
        if (string.IsNullOrEmpty(existing))
            return incoming;
        if (string.IsNullOrEmpty(incoming) || string.Equals(existing, incoming, StringComparison.Ordinal))
            return existing;

        throw new InvalidOperationException(
            $"URL conversion maps paths to '{convertedKey}' with conflicting path-item {fieldName} metadata.");
    }

    private static void MergeExtensions(OpenApiPathItem existing, OpenApiPathItem incoming, string convertedKey)
    {
        if ((existing.Extensions == null || existing.Extensions.Count == 0) &&
            (incoming.Extensions == null || incoming.Extensions.Count == 0))
        {
            existing.Extensions = null;
            return;
        }

        var extensions = new Dictionary<string, IOpenApiExtension>(StringComparer.Ordinal);
        if (existing.Extensions != null)
        {
            foreach (var extension in existing.Extensions)
                extensions[extension.Key] = extension.Value;
        }

        if (incoming.Extensions != null)
        {
            foreach (var extension in incoming.Extensions)
            {
                if (extensions.TryGetValue(extension.Key, out var existingExtension))
                {
                    if (!Equals(existingExtension, extension.Value) && SerializeExtension(existingExtension) != SerializeExtension(extension.Value))
                        throw new InvalidOperationException(
                            $"URL conversion maps paths to '{convertedKey}' with conflicting path-item extension '{extension.Key}'.");

                    continue;
                }

                extensions.Add(extension.Key, extension.Value);
            }
        }

        existing.Extensions = extensions;
    }

    private static string SerializeExtension(IOpenApiExtension extension)
    {
        if (extension == null) return null;
        using var text = new StringWriter(CultureInfo.InvariantCulture);
        var writer = new OpenApiJsonWriter(text);
        extension.Write(writer, OpenApiSpecVersion.OpenApi3_0);
        writer.Flush();
        return text.ToString();
    }

    /// <summary>
    /// 大写
    /// </summary>
    public static string Upper(string key) => string.Join("/", key.Split('/').Select(x => x.Contains("{") ? x : x.ToUpperInvariant()));

    /// <summary>
    /// 小写
    /// </summary>
    public static string Lower(string key) => string.Join("/", key.Split('/').Select(x => x.Contains("{") ? x : x.ToLowerInvariant()));

    /// <summary>
    /// 首字母大写
    /// </summary>
    public static string FirstUpper(string key) => string.Join("/",
        key.Split('/').Select(x => x.Contains("{") ? x : ConvertCase(x, false)));

    /// <summary>
    /// 首字母小写
    /// </summary>
    public static string FirstLower(string key) => string.Join("/",
        key.Split('/').Select(x => x.Contains("{") ? x : ConvertCase(x, true)));

    /// <summary>
    /// 转换大小写
    /// </summary>
    /// <param name="value">值</param>
    /// <param name="lower">是否小写</param>
    private static string ConvertCase(string value, bool lower) => string.IsNullOrWhiteSpace(value)
        ? string.Empty
        : lower
            ? $"{value.Substring(0, 1).ToLowerInvariant()}{value.Substring(1)}"
            : $"{value.Substring(0, 1).ToUpperInvariant()}{value.Substring(1)}";
}
