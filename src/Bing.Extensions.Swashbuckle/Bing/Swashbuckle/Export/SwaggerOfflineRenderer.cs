using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;

namespace Bing.Swashbuckle.Internals;

/// <summary>从实际交付 JSON 渲染只读页面，所有外部文本作为数据输出。</summary>
internal static class SwaggerOfflineRenderer
{
    private static readonly HashSet<string> Methods = new(StringComparer.Ordinal)
        { "get", "put", "post", "delete", "options", "head", "patch", "trace" };

    public static string Html(string name, string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var title = Text(root.GetProperty("info"), "title");
        var result = new StringBuilder("<!doctype html><html lang=\"zh-CN\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\"><title>")
            .Append(Encode(title)).Append("</title><style>")
            .Append("*{box-sizing:border-box}body{margin:0;background:#f6f8fb;color:#172b4d;font:16px/1.6 system-ui,sans-serif}main{max-width:1100px;margin:auto;padding:32px 20px}header,article,section{background:white;border:1px solid #dce3ec;border-radius:10px;padding:24px;margin-bottom:20px}h1{margin:0;font-size:30px}h2{font-size:21px;overflow-wrap:anywhere}h3{font-size:17px}a{color:#1758a8;overflow-wrap:anywhere}nav ul{padding-left:22px}pre{white-space:pre-wrap;overflow-wrap:anywhere;background:#f0f3f8;border-radius:6px;padding:16px;font:13px/1.6 ui-monospace,monospace}summary{cursor:pointer;font-weight:600}.note{color:#52647a}.description{white-space:pre-wrap}details{margin:12px 0}footer{color:#52647a}@media(max-width:600px){main{padding:16px 10px}header,article,section{padding:16px}h1{font-size:24px}}")
            .Append("</style></head><body><main><header><h1>").Append(Encode(title))
            .Append("</h1><p class=\"note\">文档：").Append(Encode(name)).Append(" · 版本：")
            .Append(Encode(Text(root.GetProperty("info"), "version")))
            .Append("</p><p class=\"description\">").Append(Encode(Text(root.GetProperty("info"), "description")))
            .Append("</p><p class=\"note\">离线只读文档 · 包含请求、响应、安全声明与示例 · 不执行网络请求</p><nav aria-label=\"接口目录\"><ul>");
        var operations = Operations(root).ToArray();
        for (var index = 0; index < operations.Length; index++)
            result.Append("<li><a href=\"#operation-").Append(index).Append("\">")
                .Append(Encode(operations[index].Title)).Append(" — ").Append(Encode(Text(operations[index].Value, "summary"))).Append("</a></li>");
        result.Append("</ul><a href=\"#complete-document\">完整文档与模型定义</a></nav></header>");
        for (var index = 0; index < operations.Length; index++)
        {
            var operation = operations[index];
            result.Append("<article id=\"operation-").Append(index).Append("\"><h2>").Append(Encode(operation.Title))
                .Append("</h2><h3>").Append(Encode(Text(operation.Value, "summary"))).Append("</h3><p class=\"description\">")
                .Append(Encode(Text(operation.Value, "description"))).Append("</p>");
            if (operation.Path.TryGetProperty("parameters", out var parameters))
                result.Append("<details><summary>路径共享参数</summary><pre>").Append(Encode(parameters.GetRawText())).Append("</pre></details>");
            result.Append("<details open><summary>请求、响应与示例定义</summary><pre>")
                .Append(Encode(operation.Value.GetRawText())).Append("</pre></details></article>");
        }
        result.Append("<section id=\"complete-document\"><h2>完整文档与模型定义</h2><p>引用的 Schema、安全方案及全局配置见下方原始文档。</p><details><summary>展开完整 OpenAPI 文档</summary><pre>")
            .Append(Encode(json)).Append("</pre></details></section><footer>由 Bing.Extensions.Swashbuckle 生成</footer></main></body></html>");
        return result.ToString();
    }

    public static string Markdown(string name, string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var result = new StringBuilder("# ").AppendLine(Escape(Text(root.GetProperty("info"), "title")))
            .AppendLine().Append("文档：").AppendLine(Escape(name)).AppendLine()
            .AppendLine(Escape(Text(root.GetProperty("info"), "description"))).AppendLine()
            .AppendLine("离线只读文档。请求、响应与示例按实际输出保留；引用的模型和安全方案见末尾完整文档。").AppendLine();
        foreach (var operation in Operations(root))
        {
            result.Append("## ").AppendLine(Escape(operation.Title)).AppendLine()
                .AppendLine(Escape(Text(operation.Value, "summary"))).AppendLine()
                .AppendLine(Escape(Text(operation.Value, "description"))).AppendLine();
            if (operation.Path.TryGetProperty("parameters", out var parameters))
                result.AppendLine("路径共享参数：").AppendLine().AppendLine(Fence(parameters.GetRawText()));
            result.AppendLine(Fence(operation.Value.GetRawText())).AppendLine();
        }
        return result.AppendLine("## 完整文档与模型定义").AppendLine().AppendLine(Fence(json)).ToString();
    }

    private static IEnumerable<(string Title, JsonElement Value, JsonElement Path)> Operations(JsonElement root)
    {
        if (!root.TryGetProperty("paths", out var paths)) yield break;
        foreach (var path in paths.EnumerateObject().OrderBy(item => item.Name, StringComparer.Ordinal))
        foreach (var operation in path.Value.EnumerateObject().Where(item => Methods.Contains(item.Name)).OrderBy(item => item.Name, StringComparer.Ordinal))
            yield return (operation.Name.ToUpperInvariant() + " " + path.Name, operation.Value, path.Value);
    }

    private static string Text(JsonElement value, string property) =>
        value.TryGetProperty(property, out var text) && text.ValueKind == JsonValueKind.String ? text.GetString() : "";
    private static string Encode(string text) => WebUtility.HtmlEncode(text);
    private static string Escape(string text)
    {
        var result = new StringBuilder();
        foreach (var ch in Encode(text))
        {
            if ("\\`*_{}[]()#+-.!|".IndexOf(ch) >= 0) result.Append('\\');
            result.Append(ch);
        }
        return result.ToString();
    }
    private static string Fence(string json)
    {
        var longest = 0;
        var run = 0;
        foreach (var ch in json) { run = ch == '`' ? run + 1 : 0; longest = Math.Max(longest, run); }
        var fence = new string('`', Math.Max(3, longest + 1));
        return fence + "json\n" + json + "\n" + fence;
    }
}
