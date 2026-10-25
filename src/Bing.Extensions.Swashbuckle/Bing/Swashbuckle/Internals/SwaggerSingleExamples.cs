using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Logging;
using Microsoft.OpenApi.Models;

namespace Bing.Swashbuckle.Internals;

/// <summary>Swagger 2 输出前将多示例转换为确定的单示例；只修改本次输出文档。</summary>
internal static class SwaggerSingleExamples
{
    public static void Apply(OpenApiDocument document, ILogger logger)
    {
        foreach (var path in document.Paths)
        foreach (var operation in path.Value.Operations)
        {
            Apply(operation.Value.RequestBody?.Content, path.Key, logger);
            if (operation.Value.RequestBody?.Content != null)
                foreach (var media in operation.Value.RequestBody.Content.Values) ApplyRequest(media);
            foreach (var response in operation.Value.Responses)
                Apply(response.Value.Content, path.Key + " response " + response.Key, logger);
        }
    }

    public static void ApplyRequest(OpenApiMediaType media)
    {
        if (media.Example == null) return;
        // Swagger 2 的 body parameter 仅序列化 Schema；用 allOf 保留 $ref 并隔离示例。
        media.Schema = media.Schema?.Reference != null
            ? new OpenApiSchema { AllOf = new List<OpenApiSchema> { media.Schema }, Example = media.Example }
            : new OpenApiSchema(media.Schema ?? new OpenApiSchema()) { Example = media.Example };
    }

    private static void Apply(IDictionary<string, OpenApiMediaType> content, string target, ILogger logger)
    {
        if (content == null) return;
        foreach (var media in content)
        {
            if (media.Value.Examples == null || media.Value.Examples.Count == 0) continue;
            var selected = media.Value.Examples.TryGetValue("default", out var preferred)
                ? preferred : media.Value.Examples.OrderBy(example => example.Key, StringComparer.Ordinal).First().Value;
            // 手工单示例优先，避免生成互斥字段。
            if (media.Value.Example == null) media.Value.Example = selected.Value;
            if (media.Value.Examples.Count > 1)
                logger.LogWarning("Swagger 2 Single example mode omitted named examples on {Target} ({MediaType}).", target, media.Key);
            media.Value.Examples.Clear();
        }
    }
}
