using System;
using System.Collections.Generic;
using Swashbuckle.AspNetCore.SwaggerUI;

namespace Bing.Swashbuckle;

internal static class LocalDocuments
{
    internal static IEnumerable<(string Name, string Path)> Resolve(SwaggerUIOptions ui, string prefix)
    {
        // 相对地址按 Swagger UI 入口解析，PathBase 由当前请求统一添加。
        if (ui.ConfigObject.Urls == null) yield break;
        var root = new Uri("https://localhost" + prefix + "/");
        foreach (var endpoint in ui.ConfigObject.Urls)
        {
            var url = endpoint.Url;
            if (string.IsNullOrWhiteSpace(url) || url.StartsWith("//", StringComparison.Ordinal) ||
                url.IndexOfAny(new[] { '\\', '?', '#' }) >= 0 || !Uri.TryCreate(url, UriKind.Relative, out var relative))
                continue;
            yield return (endpoint.Name, new Uri(root, relative).AbsolutePath);
        }
    }
}
