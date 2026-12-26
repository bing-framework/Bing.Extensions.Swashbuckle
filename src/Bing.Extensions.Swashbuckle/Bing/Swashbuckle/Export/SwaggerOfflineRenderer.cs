using System;
using System.Collections.Generic;
using System.Globalization;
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
    private static readonly string[] CompositionKeywords = { "allOf", "oneOf", "anyOf" };
    private const int MaxCompositionBranches = 128;
    private const int MaxCompositionProperties = 256;
    private const int MaxSchemaTypeNodes = 128;
    private const int MaxSchemaTypeDepth = 12;

    public static string Html(string name, string json, SwaggerExportPreset preset = SwaggerExportPreset.Full)
    {
        using var document = JsonDocument.Parse(json);
        return Html(name, json, preset, document.RootElement);
    }

    /// <summary>使用已解析的根节点渲染 HTML，完整版附录保留输入原文。</summary>
    internal static string Html(string name, string json, SwaggerExportPreset preset, JsonElement root)
    {
        var title = Text(root.GetProperty("info"), "title");
        var reading = preset == SwaggerExportPreset.Reading;
        var result = new StringBuilder("<!doctype html><html lang=\"zh-CN\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\"><title>")
            .Append(Encode(title)).Append("</title><style>")
            .Append("*{box-sizing:border-box}body{margin:0;background:#f6f8fb;color:#172b4d;font:16px/1.6 system-ui,sans-serif}main{max-width:1100px;margin:auto;padding:32px 20px}header,article,section{background:white;border:1px solid #dce3ec;border-radius:10px;padding:24px;margin-bottom:20px}h1{margin:0;font-size:30px}h2{font-size:21px;overflow-wrap:anywhere}h3{font-size:17px}a{color:#1758a8;overflow-wrap:anywhere}nav ul{padding-left:22px}pre{white-space:pre-wrap;overflow-wrap:anywhere;background:#f0f3f8;border-radius:6px;padding:16px;font:13px/1.6 ui-monospace,monospace}summary{cursor:pointer;font-weight:600;overflow-wrap:anywhere}.note{color:#52647a}.description{white-space:pre-wrap}details{margin:12px 0}footer{color:#52647a}@media(max-width:600px){main{padding:16px 10px}header,article,section{padding:16px}h1{font-size:24px}}")
            .Append("table{width:100%;border-collapse:collapse}th,td{text-align:left;padding:8px;border:1px solid #dce3ec;overflow-wrap:anywhere}input{font:inherit;padding:8px;width:100%}[hidden]{display:none}")
            .Append("#schemas table{table-layout:fixed}#schemas th:nth-child(1){width:24%}#schemas th:nth-child(2){width:12%}#schemas th:nth-child(3),#schemas th:nth-child(4){width:32%}")
            .Append("</style></head><body><main><header><h1>").Append(Encode(title))
            .Append("</h1><p class=\"note\">文档：").Append(Encode(name)).Append(" · 版本：")
            .Append(Encode(Text(root.GetProperty("info"), "version")))
            .Append("</p><p class=\"description\">").Append(Encode(Text(root.GetProperty("info"), "description")))
            .Append("</p><p class=\"note\">离线只读文档 · 包含请求、响应与示例 · 不执行网络请求</p><nav aria-label=\"接口目录\"><ul>");
        var operations = Operations(root).ToArray();
        for (var index = 0; index < operations.Length; index++)
            result.Append("<li><a href=\"#operation-").Append(index).Append("\">")
                .Append(Encode(operations[index].Title)).Append(" — ").Append(Encode(Text(operations[index].Value, "summary"))).Append("</a></li>");
        result.Append("</ul><a href=\"#schemas\">模型索引</a>");
        if (!reading) result.Append("<span data-export-raw> · <a href=\"#complete-document\">完整文档与模型定义</a></span>");
        result.Append("</nav><label for=\"search\">搜索接口、参数和响应</label><input id=\"search\" type=\"search\"><p id=\"search-count\" role=\"status\"></p></header>");
        for (var index = 0; index < operations.Length; index++)
        {
            var operation = operations[index];
            result.Append("<article id=\"operation-").Append(index).Append("\"><h2>").Append(Encode(operation.Title))
                .Append("</h2><h3>").Append(Encode(Text(operation.Value, "summary"))).Append("</h3><p class=\"description\">")
                .Append(Encode(Text(operation.Value, "description"))).Append("</p>");
            AppendLifecycle(result, operation.Value, true);
            AppendHtmlTables(result, root, operation.Path, operation.Value);
            if (!reading)
                result.Append("<details data-export-raw><summary>请求、响应与示例定义</summary><pre>")
                    .Append(Encode(operation.Value.GetRawText())).Append("</pre></details>");
            result.Append("</article>");
        }
        result.Append("<section id=\"schemas\"><h2>模型索引</h2><label for=\"schema-search\">搜索模型和属性</label><input id=\"schema-search\" type=\"search\"><p id=\"schema-count\" role=\"status\"></p>");
        foreach (var schema in Schemas(root))
        {
            result.Append("<details data-schema id=\"").Append(SchemaId(schema.Name)).Append("\"><summary>").Append(Encode(schema.Name)).Append("</summary>");
            var resolved = Resolve(root, schema.Value);
            AppendSchemaOverview(result, root, resolved, false);
            var propertyBudget = int.MaxValue;
            AppendProperties(result, root, resolved, false, ref propertyBudget);
            AppendComposition(result, root, resolved, false);
            if (reading) result.Append("</details>");
            else result.Append("<div data-export-raw><pre>").Append(Encode(schema.Value.GetRawText())).Append("</pre></div></details>");
        }
        result.Append("</section>");
        if (!reading)
            result.Append("<section id=\"complete-document\"><h2>完整文档与模型定义</h2><p>引用的 Schema、安全方案及全局配置见下方原始文档。</p><details><summary>展开完整 OpenAPI 文档</summary><pre>")
                .Append(Encode(json)).Append("</pre></details></section>");
        result.Append("<footer>由 Bing.Extensions.Swashbuckle 生成</footer></main>")
            .Append("<script>function filter(input,selector,status,suffix){var query=input.value.toLocaleLowerCase(),count=0;document.querySelectorAll(selector).forEach(function(item){item.hidden=item.textContent.toLocaleLowerCase().indexOf(query)<0;if(!item.hidden)count++;});document.getElementById(status).textContent=count+suffix;}[['search','article','search-count',' 个接口'],['schema-search','[data-schema]','schema-count',' 个模型']].forEach(function(settings){var input=document.getElementById(settings[0]);function run(){filter(input,settings[1],settings[2],settings[3]);}input.addEventListener('input',run);run();});document.addEventListener('click',function(event){var operationLink=event.target.closest('a[href^=\"#operation-\"]');if(operationLink){var operation=document.getElementById(decodeURIComponent(operationLink.getAttribute('href').slice(1)));if(operation&&operation.hidden){var search=document.getElementById('search');search.value='';search.dispatchEvent(new Event('input'));}return;}var link=event.target.closest('a[href^=\"#schema-\"]');if(!link)return;var item=document.getElementById(decodeURIComponent(link.getAttribute('href').slice(1)));if(item){var input=document.getElementById('schema-search');input.value='';input.dispatchEvent(new Event('input'));item.hidden=false;item.open=true;}});</script></body></html>");
        return result.ToString();
    }

    public static string Markdown(string name, string json, SwaggerExportPreset preset = SwaggerExportPreset.Full)
    {
        using var document = JsonDocument.Parse(json);
        return Markdown(name, json, preset, document.RootElement);
    }

    /// <summary>与 HTML 共用同一份 JSON 解析结果。</summary>
    internal static string Markdown(string name, string json, SwaggerExportPreset preset, JsonElement root)
    {
        var reading = preset == SwaggerExportPreset.Reading;
        var result = new StringBuilder("# ").AppendLine(Escape(Text(root.GetProperty("info"), "title")))
            .AppendLine().Append("文档：").AppendLine(Escape(name)).AppendLine()
            .AppendLine(Escape(Text(root.GetProperty("info"), "description"))).AppendLine()
            .AppendLine(reading ? "离线只读文档。请求、响应与示例按实际输出保留；引用的模型见模型索引。"
                : "离线只读文档。请求、响应与示例按实际输出保留；引用的模型和安全方案见末尾完整文档。").AppendLine();
        foreach (var operation in Operations(root))
        {
            result.Append("## ").AppendLine(Escape(operation.Title)).AppendLine()
                .AppendLine(Escape(Text(operation.Value, "summary"))).AppendLine()
                .AppendLine(Escape(Text(operation.Value, "description"))).AppendLine();
            AppendLifecycle(result, operation.Value, false);
            result.AppendLine("### 参数").AppendLine().AppendLine("| 名称 | 位置 | 必填 | 类型 / 模型 | 说明 |").AppendLine("| --- | --- | --- | --- | --- |");
            foreach (var parameter in Parameters(root, operation.Path, operation.Value))
            {
                result.Append("| ").Append(Cell(Label(parameter, "name"))).Append(" | ").Append(Cell(Text(parameter, "in")))
                    .Append(" | ").Append(Required(parameter)).Append(" | ");
                AppendSchemaType(result, root, parameter, true);
                result.Append(" | ").Append(Cell(Text(parameter, "description"))).AppendLine(" |");
            }
            if (operation.Value.TryGetProperty("requestBody", out var requestBody))
            {
                var body = Resolve(root, requestBody);
                result.AppendLine().AppendLine("### 请求体").AppendLine().AppendLine(Escape(Label(body, "description")))
                    .Append("必填：").AppendLine(Required(body));
                AppendMarkdownContent(result, root, body);
                result.AppendLine();
                AppendInlineProperties(result, root, body, "请求", true);
                if (reading) AppendMarkdownExamples(result, body, "请求");
            }
            result.AppendLine().AppendLine("### 响应").AppendLine().AppendLine("| 状态 | 说明 | 媒体类型 / 模型 |").AppendLine("| --- | --- | --- |");
            foreach (var response in Responses(operation.Value))
            {
                var value = Resolve(root, response.Value);
                result.Append("| ").Append(Cell(response.Name)).Append(" | ").Append(Cell(Label(value, "description"))).Append(" | ");
                AppendMarkdownContent(result, root, value);
                result.AppendLine(" |");
            }
            result.AppendLine();
            foreach (var response in Responses(operation.Value))
            {
                var value = Resolve(root, response.Value);
                AppendInlineProperties(result, root, value, "响应 " + response.Name, true);
                if (reading) AppendMarkdownExamples(result, value, "响应 " + response.Name);
            }
            if (!reading) result.AppendLine(Fence(operation.Value.GetRawText())).AppendLine();
        }
        result.AppendLine("## 模型索引").AppendLine();
        foreach (var schema in Schemas(root))
        {
            result.Append("<a id=\"").Append(SchemaId(schema.Name)).AppendLine("\"></a>")
                .Append("### ").AppendLine(Escape(schema.Name)).AppendLine();
            var resolved = Resolve(root, schema.Value);
            AppendSchemaOverview(result, root, resolved, true);
            var propertyBudget = int.MaxValue;
            AppendProperties(result, root, resolved, true, ref propertyBudget);
            AppendComposition(result, root, resolved, true);
            if (!reading) result.AppendLine(Fence(schema.Value.GetRawText())).AppendLine();
        }
        if (!reading) result.AppendLine("## 完整文档与模型定义").AppendLine().AppendLine(Fence(json));
        return result.ToString();
    }

    private static void AppendMarkdownExamples(StringBuilder result, JsonElement value, string label)
    {
        if (value.TryGetProperty("content", out var content))
        {
            foreach (var media in content.EnumerateObject())
            {
                var title = label + " " + media.Name;
                AppendSchemaExamples(result, media.Value, title, true);
                if (media.Value.TryGetProperty("schema", out var schema))
                    AppendSchemaExamples(result, schema, title + " Schema", true);
            }
        }
        else AppendSchemaExamples(result, value, label, true); // Swagger 2 的响应示例直接位于 examples。
    }

    /// <summary>两种离线格式共用操作的生命周期信息，仅将 HTTP(S) 地址渲染为可点击链接。</summary>
    private static void AppendLifecycle(StringBuilder result, JsonElement operation, bool html)
    {
        void Line(string content)
        {
            if (html) result.Append("<p>").Append(content).Append("</p>");
            else result.AppendLine(content).AppendLine();
        }

        string LabelText(string value) => html ? Encode(value) : Escape(value);
        if (operation.TryGetProperty("deprecated", out var deprecated) && deprecated.ValueKind == JsonValueKind.True)
            Line("已弃用");
        var sunset = Text(operation, "x-sunset");
        if (sunset.Length > 0) Line("退役时间：" + LabelText(sunset));
        var successor = Text(operation, "x-successor-version");
        if (successor.Length > 0) Line("替代版本：" + LabelText(successor));
        if (!operation.TryGetProperty("x-version-links", out var links) || links.ValueKind != JsonValueKind.Array) return;
        foreach (var link in links.EnumerateArray())
        {
            var href = Text(link, "href");
            if (href.Length == 0) continue;
            var title = Text(link, "title");
            var label = LabelText(title.Length == 0 ? href : title);
            if (Uri.TryCreate(href, UriKind.Absolute, out var uri) && (uri.Scheme == "https" || uri.Scheme == "http"))
            {
                var url = Encode(uri.AbsoluteUri);
                Line("迁移说明：" + (html ? $"<a href=\"{url}\">{label}</a>" : $"[{label}](<{url}>)"));
            }
            else Line("迁移说明：" + (title.Length == 0 ? "" : label + " · ") + LabelText(href));
        }
    }

    private static void AppendHtmlTables(StringBuilder result, JsonElement root, JsonElement path, JsonElement operation)
    {
        result.Append("<h3>参数</h3><table><thead><tr><th>名称</th><th>位置</th><th>必填</th><th>类型 / 模型</th><th>说明</th></tr></thead><tbody>");
        foreach (var parameter in Parameters(root, path, operation))
        {
            result.Append("<tr><td>").Append(Encode(Label(parameter, "name"))).Append("</td><td>").Append(Encode(Text(parameter, "in")))
                .Append("</td><td>").Append(Required(parameter)).Append("</td><td>");
            AppendSchemaLink(result, root, parameter);
            result.Append("</td><td>").Append(Encode(Text(parameter, "description"))).Append("</td></tr>");
        }
        result.Append("</tbody></table>");
        if (operation.TryGetProperty("requestBody", out var body))
        {
            body = Resolve(root, body);
            result.Append("<h3>请求体</h3><p>").Append(Encode(Label(body, "description"))).Append(" · 必填：").Append(Required(body)).Append("</p>");
            AppendContent(result, root, body);
            AppendInlineProperties(result, root, body, "请求", false);
        }
        result.Append("<h3>响应</h3><table><thead><tr><th>状态</th><th>说明</th><th>媒体类型 / 模型 / 示例</th></tr></thead><tbody>");
        foreach (var response in Responses(operation))
        {
            var value = Resolve(root, response.Value);
            result.Append("<tr><td>").Append(Encode(response.Name)).Append("</td><td>").Append(Encode(Label(value, "description"))).Append("</td><td>");
            AppendContent(result, root, value);
            result.Append("</td></tr>");
        }
        result.Append("</tbody></table>");
        foreach (var response in Responses(operation))
            AppendInlineProperties(result, root, Resolve(root, response.Value), "响应 " + response.Name, false);
    }

    /// <summary>内联对象没有模型索引项，在请求或响应表格外展示其字段和必填状态。</summary>
    private static void AppendInlineProperties(StringBuilder result, JsonElement root, JsonElement value, string label, bool markdown)
    {
        if (!value.TryGetProperty("content", out var content)) return;
        foreach (var media in content.EnumerateObject())
        {
            if (!media.Value.TryGetProperty("schema", out var schema) || schema.ValueKind != JsonValueKind.Object ||
                !schema.TryGetProperty("properties", out var properties) || properties.ValueKind != JsonValueKind.Object) continue;
            var title = label + " " + media.Name + " 属性";
            if (markdown) result.Append("#### ").AppendLine(Cell(title)).AppendLine();
            else result.Append("<h4>").Append(Encode(title)).Append("</h4>");
            var budget = int.MaxValue;
            AppendProperties(result, root, schema, markdown, ref budget);
        }
    }

    private static void AppendContent(StringBuilder result, JsonElement root, JsonElement value)
    {
        if (value.TryGetProperty("content", out var content))
            foreach (var media in content.EnumerateObject())
            {
                result.Append("<p>").Append(Encode(media.Name)).Append(" · ");
                AppendSchemaLink(result, root, media.Value);
                result.Append("</p>");
                foreach (var exampleName in new[] { "example", "examples" })
                    if (media.Value.TryGetProperty(exampleName, out var examples))
                        result.Append("<details><summary>示例</summary><pre>").Append(Encode(examples.GetRawText())).Append("</pre></details>");
                if (media.Value.TryGetProperty("schema", out var schema))
                    AppendSchemaExamples(result, schema, "Schema", false);
            }
        else
        {
            if (value.TryGetProperty("schema", out _) || value.TryGetProperty("$ref", out _))
                AppendSchemaLink(result, root, value);
            if (value.ValueKind == JsonValueKind.Object && value.TryGetProperty("examples", out var examples))
                result.Append("<details><summary>示例</summary><pre>").Append(Encode(examples.GetRawText())).Append("</pre></details>");
        }
    }

    private static void AppendSchemaLink(StringBuilder result, JsonElement root, JsonElement value)
    {
        AppendSchemaType(result, root, value, false);
    }

    private static void AppendMarkdownContent(StringBuilder result, JsonElement root, JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Object)
        {
            if (value.ValueKind == JsonValueKind.Object && (value.TryGetProperty("schema", out _) || value.TryGetProperty("$ref", out _)))
                AppendSchemaType(result, root, value, true);
            return;
        }
        var separator = "";
        foreach (var media in content.EnumerateObject())
        {
            result.Append(separator).Append(Cell(media.Name)).Append(" / ");
            AppendSchemaType(result, root, media.Value, true);
            separator = ", ";
        }
    }

    private static void AppendSchemaType(StringBuilder result, JsonElement root, JsonElement value, bool markdown)
    {
        var remaining = MaxSchemaTypeNodes;
        AppendSchemaType(result, root, value, markdown, 0, ref remaining);
    }

    // 类型只沿 inline 结构有限展开；引用只生成本地链接，不递归展开其模型。
    private static void AppendSchemaType(StringBuilder result, JsonElement root, JsonElement value, bool markdown, int depth, ref int remaining)
    {
        if (remaining-- <= 0 || depth > MaxSchemaTypeDepth) { result.Append("…"); return; }
        var schema = value.ValueKind == JsonValueKind.Object && value.TryGetProperty("schema", out var inner) ? inner : value;
        if (schema.ValueKind != JsonValueKind.Object)
        {
            AppendData(result, schema.GetRawText(), markdown);
            return;
        }
        var reference = Text(schema, "$ref");
        if (reference.Length > 0) { AppendReference(result, root, reference, markdown); return; }
        var type = Text(schema, "type");
        // OpenAPI 3.1 使用 JSON Schema 类型数组表示联合类型，保留 null 分支。
        var hasArray = type == "array";
        if (schema.TryGetProperty("type", out var types) && types.ValueKind == JsonValueKind.Array)
        {
            var names = types.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.String)
                .Select(item => item.GetString()).ToArray();
            type = string.Join(" / ", names);
            hasArray = names.Contains("array");
        }
        var wrote = type.Length > 0;
        if (hasArray && schema.TryGetProperty("items", out var items))
        {
            AppendData(result, type, markdown);
            result.Append(" / ");
            AppendSchemaType(result, root, items, markdown, depth + 1, ref remaining);
        }
        else if (wrote)
        {
            AppendData(result, type, markdown);
            var format = Text(schema, "format");
            if (format.Length > 0) { result.Append(" / "); AppendData(result, format, markdown); }
        }
        foreach (var keyword in CompositionKeywords)
        {
            if (!schema.TryGetProperty(keyword, out var branches) || branches.ValueKind != JsonValueKind.Array) continue;
            if (wrote) result.Append(" · ");
            result.Append(keyword).Append(" (");
            var separator = "";
            foreach (var branch in branches.EnumerateArray())
            {
                result.Append(separator);
                if (remaining <= 0 || depth >= MaxSchemaTypeDepth) { result.Append("…"); break; }
                AppendSchemaType(result, root, branch, markdown, depth + 1, ref remaining);
                separator = ", ";
            }
            result.Append(')');
            wrote = true;
        }
        if (!wrote) result.Append(schema.TryGetProperty("properties", out _) ? "object" : "{}");
        // 仅 OpenAPI 3.0 用 nullable 修饰同一 Schema 的显式类型。3.1 直接声明 null 分支。
        if (type.Length > 0 && schema.TryGetProperty("nullable", out var nullable) && nullable.ValueKind == JsonValueKind.True
            && Text(root, "openapi").StartsWith("3.0.", StringComparison.Ordinal))
            result.Append(" / null");
    }

    /// <summary>模型引用和判别映射只链接到本文档中可解析的模型。</summary>
    private static void AppendReference(StringBuilder result, JsonElement root, string reference, bool markdown)
    {
        var segments = PointerSegments(reference);
        var modelName = segments.Length == 3 && segments[0] == "components" && segments[1] == "schemas" ? segments[2]
            : segments.Length == 2 && segments[0] == "definitions" ? segments[1] : null;
        if (modelName != null && TryPointer(root, reference, out var model) && Schemas(root).Any(item => item.Name == modelName)
            && Text(Resolve(root, model), "$ref").Length == 0)
        {
            // 浏览器需要再解码一次，才能命中包含百分号的原始模型 id。
            var target = Uri.EscapeDataString(SchemaId(modelName));
            if (markdown) result.Append('[').Append(Cell(modelName)).Append("](#").Append(target).Append(')');
            else result.Append("<a href=\"#").Append(target).Append("\">").Append(Encode(modelName)).Append("</a>");
        }
        else AppendData(result, reference, markdown);
    }

    /// <summary>展示具名模型的联合类型、显式判别映射和示例，不推断未声明的分支。</summary>
    private static void AppendSchemaOverview(StringBuilder result, JsonElement root, JsonElement schema, bool markdown)
    {
        var start = markdown ? "" : "<p>";
        var end = markdown ? "\n\n" : "</p>";
        if (schema.ValueKind != JsonValueKind.Object ||
            (schema.TryGetProperty("type", out _) && Text(schema, "type") != "object"))
        {
            result.Append(start).Append("类型：");
            AppendSchemaType(result, root, schema, markdown);
            result.Append(end);
        }
        if (schema.ValueKind != JsonValueKind.Object) return;
        AppendSchemaExamples(result, schema, "模型", markdown);
        if (!schema.TryGetProperty("discriminator", out var discriminator)) return;
        var key = discriminator.ValueKind == JsonValueKind.String ? discriminator.GetString() : Text(discriminator, "propertyName");
        if (string.IsNullOrEmpty(key)) return;
        result.Append(start).Append("判别字段：");
        AppendData(result, key, markdown);
        result.Append(end);
        if (discriminator.ValueKind != JsonValueKind.Object || !discriminator.TryGetProperty("mapping", out var mapping)
            || mapping.ValueKind != JsonValueKind.Object) return;
        foreach (var entry in mapping.EnumerateObject())
        {
            if (entry.Value.ValueKind != JsonValueKind.String) continue;
            result.Append(start);
            AppendData(result, entry.Name, markdown);
            result.Append(" → ");
            AppendReference(result, root, entry.Value.GetString(), markdown);
            result.Append(end);
        }
    }

    /// <summary>直接输出示例的 JSON 片段，避免把大整数和小数转换为浮点数。</summary>
    private static void AppendSchemaExamples(StringBuilder result, JsonElement schema, string label, bool markdown)
    {
        if (schema.ValueKind != JsonValueKind.Object) return;
        foreach (var name in new[] { "example", "examples" })
        {
            if (!schema.TryGetProperty(name, out var example)) continue;
            if (markdown) result.Append("#### ").Append(Cell(label)).AppendLine(" 示例").AppendLine()
                .AppendLine(Fence(example.GetRawText())).AppendLine();
            else result.Append("<details><summary>").Append(Encode(label)).Append(" 示例</summary><pre>")
                .Append(Encode(example.GetRawText())).Append("</pre></details>");
        }
    }

    private static void AppendData(StringBuilder result, string value, bool markdown) => result.Append(markdown ? Cell(value) : Encode(value));

    private static void AppendComposition(StringBuilder result, JsonElement root, JsonElement schema, bool markdown)
    {
        if (schema.ValueKind != JsonValueKind.Object) return;
        var branchCount = 0;
        var propertyBudget = MaxCompositionProperties;
        var explained = false;
        foreach (var keyword in CompositionKeywords)
        {
            if (!schema.TryGetProperty(keyword, out var branches) || branches.ValueKind != JsonValueKind.Array) continue;
            var index = 0;
            foreach (var branch in branches.EnumerateArray())
            {
                if (!explained)
                {
                    const string note = "组合分支按原始定义展示，必填只反映所在分支，不推断组合后的约束。";
                    if (markdown) result.AppendLine(note).AppendLine(); else result.Append("<p class=\"note\">").Append(note).Append("</p>");
                    explained = true;
                }
                if (branchCount++ == MaxCompositionBranches)
                {
                    if (markdown) result.AppendLine("组合分支超过展示上限，完整定义见原始文档。").AppendLine();
                    else result.Append("<p>组合分支超过展示上限，完整定义见原始文档。</p>");
                    return;
                }
                index++;
                if (markdown) result.Append("**").Append(keyword).Append(" · 分支 ").Append(index).Append("：** ");
                else result.Append("<p><strong>").Append(keyword).Append(" · 分支 ").Append(index).Append("：</strong> ");
                AppendSchemaType(result, root, branch, markdown);
                if (markdown) result.AppendLine().AppendLine(); else result.Append("</p>");
                AppendProperties(result, root, Resolve(root, branch), markdown, ref propertyBudget);
            }
        }
    }

    private static void AppendProperties(StringBuilder result, JsonElement root, JsonElement schema, bool markdown, ref int remaining)
    {
        if (schema.ValueKind != JsonValueKind.Object || !schema.TryGetProperty("properties", out var properties) || properties.ValueKind != JsonValueKind.Object) return;
        var required = schema.TryGetProperty("required", out var names) && names.ValueKind == JsonValueKind.Array
            ? new HashSet<string>(names.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.String).Select(item => item.GetString()), StringComparer.Ordinal)
            : new HashSet<string>(StringComparer.Ordinal);
        if (markdown) result.AppendLine("| 属性 | 必填 | 类型 / 模型 | 说明 |").AppendLine("| --- | --- | --- | --- |");
        else result.Append("<table><thead><tr><th>属性</th><th>必填</th><th>类型 / 模型</th><th>说明</th></tr></thead><tbody>");
        var truncated = false;
        foreach (var property in properties.EnumerateObject())
        {
            if (property.Value.ValueKind is not (JsonValueKind.Object or JsonValueKind.True or JsonValueKind.False)) continue;
            if (remaining <= 0) { truncated = true; break; }
            remaining--;
            if (markdown)
            {
                result.Append("| ").Append(Cell(property.Name)).Append(" | ").Append(required.Contains(property.Name) ? "是" : "否").Append(" | ");
                AppendSchemaType(result, root, property.Value, true);
                result.Append(" | ").Append(Cell(Text(property.Value, "description"))).AppendLine(" |");
            }
            else
            {
                result.Append("<tr><td>").Append(Encode(property.Name)).Append("</td><td>").Append(required.Contains(property.Name) ? "是" : "否").Append("</td><td>");
                AppendSchemaLink(result, root, property.Value);
                result.Append("</td><td>").Append(Encode(Text(property.Value, "description"))).Append("</td></tr>");
            }
        }
        if (markdown)
        {
            result.AppendLine();
            if (truncated) result.AppendLine("组合属性超过展示上限，完整定义见原始文档。").AppendLine();
        }
        else
        {
            result.Append("</tbody></table>");
            if (truncated) result.Append("<p>组合属性超过展示上限，完整定义见原始文档。</p>");
        }
        if (!truncated)
            foreach (var property in properties.EnumerateObject())
                AppendSchemaExamples(result, property.Value, property.Name, markdown);
    }

    // 离线引用只读取当前 JSON。失败保留原始引用，不能伪造空对象或发起网络请求。
    private static JsonElement Resolve(JsonElement root, JsonElement value)
    {
        var original = value;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var hop = 0; hop < 64; hop++)
        {
            var reference = Text(value, "$ref");
            if (reference.Length == 0) return value;
            if (!seen.Add(reference) || !TryPointer(root, reference, out value) || value.ValueKind != JsonValueKind.Object) return original;
        }
        return original;
    }

    private static bool TryPointer(JsonElement root, string reference, out JsonElement value)
    {
        value = root;
        if (!reference.StartsWith("#/", StringComparison.Ordinal)) return false;
        foreach (var name in PointerSegments(reference))
        {
            if (value.ValueKind == JsonValueKind.Object)
            {
                if (!value.TryGetProperty(name, out value)) return false;
            }
            else if (value.ValueKind == JsonValueKind.Array && (name.Length == 1 || !name.StartsWith("0", StringComparison.Ordinal))
                     && name.All(character => character >= '0' && character <= '9')
                     && int.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out var index) && index < value.GetArrayLength())
                value = value[index];
            else return false;
        }
        return true;
    }

    // URI 片段先解码再划分 JSON Pointer 层级，避免把编码的分隔符误判为模型名称。
    private static string[] PointerSegments(string reference) => reference.StartsWith("#/", StringComparison.Ordinal)
        ? Uri.UnescapeDataString(reference.Substring(2)).Split('/').Select(segment => segment.Replace("~1", "/").Replace("~0", "~")).ToArray()
        : Array.Empty<string>();

    private static string Label(JsonElement value, string property) => Text(value, property) is string label && label.Length > 0 ? label : Text(value, "$ref");

    private static string SchemaId(string name) => "schema-" + Uri.EscapeDataString(name);
    private static string Required(JsonElement value) => value.TryGetProperty("required", out var required) && required.ValueKind == JsonValueKind.True ? "是" : "否";
    private static string Cell(string text) => Escape(text.Replace("\r", " ").Replace("\n", " "));
    private static IEnumerable<JsonElement> Parameters(JsonElement root, JsonElement path, JsonElement operation)
    {
        var values = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var source in new[] { path, operation })
            if (source.TryGetProperty("parameters", out var parameters))
                foreach (var parameter in parameters.EnumerateArray())
                {
                    var value = Resolve(root, parameter);
                    values[Text(value, "in") + ":" + Text(value, "name") + Text(value, "$ref")] = value;
                }
        return values.Values;
    }
    private static IEnumerable<JsonProperty> Responses(JsonElement operation) => operation.TryGetProperty("responses", out var responses)
        ? responses.EnumerateObject().ToArray() : Array.Empty<JsonProperty>();
    private static IEnumerable<JsonProperty> Schemas(JsonElement root)
    {
        if (root.TryGetProperty("components", out var components) && components.TryGetProperty("schemas", out var schemas))
            return schemas.EnumerateObject().OrderBy(item => item.Name, StringComparer.Ordinal).ToArray();
        if (root.TryGetProperty("definitions", out var definitions)) return definitions.EnumerateObject().ToArray();
        return Array.Empty<JsonProperty>();
    }

    private static IEnumerable<(string Title, JsonElement Value, JsonElement Path)> Operations(JsonElement root)
    {
        if (!root.TryGetProperty("paths", out var paths)) yield break;
        foreach (var path in paths.EnumerateObject().Where(item => item.Name.StartsWith("/", StringComparison.Ordinal)).OrderBy(item => item.Name, StringComparer.Ordinal))
        foreach (var operation in path.Value.EnumerateObject().Where(item => Methods.Contains(item.Name)).OrderBy(item => item.Name, StringComparer.Ordinal))
            yield return (operation.Name.ToUpperInvariant() + " " + path.Name, operation.Value, path.Value);
    }

    private static string Text(JsonElement value, string property) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(property, out var text) && text.ValueKind == JsonValueKind.String ? text.GetString() : "";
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
