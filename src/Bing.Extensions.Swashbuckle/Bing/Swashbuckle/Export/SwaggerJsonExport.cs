using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Bing.Swashbuckle.Internals;

namespace Bing.Swashbuckle;

/// <summary>HTML 和 Markdown 的内容预设，不影响 JSON 和 YAML。</summary>
public enum SwaggerExportPreset
{
    /// <summary>保留原始操作、模型定义和完整文档附录。</summary>
    Full,
    /// <summary>保留可读的接口、示例与模型，省略原始定义和附录。</summary>
    Reading
}

/// <summary>直接从现有 OpenAPI JSON 生成离线文档，无需启动宿主或还原 OpenAPI 对象模型。</summary>
public static class SwaggerJsonExport
{
    /// <summary>一次解析同时生成 HTML 和 Markdown。仅检查文档基本结构，完整契约检查由调用方执行。</summary>
    /// <param name="name">显示在文档中的名称。</param>
    /// <param name="json">OpenAPI 3.0、3.1 或 Swagger 2.0 的 JSON 原文。</param>
    /// <param name="preset">完整版保留原文附录，阅读版省略附录。</param>
    /// <exception cref="InvalidDataException">JSON 无法解析、版本不受支持或结构无法渲染。</exception>
    public static (string Html, string Markdown) Render(string name, string json, SwaggerExportPreset preset = SwaggerExportPreset.Full)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Document name is required.", nameof(name));
        if (preset != SwaggerExportPreset.Full && preset != SwaggerExportPreset.Reading)
            throw new ArgumentOutOfRangeException(nameof(preset));
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            Version number = null;
            var supported = root.TryGetProperty("openapi", out var version)
                ? Version.TryParse(version.GetString(), out number) && number.Major == 3 && number.Minor <= 1
                  && number.Build >= 0 && number.Revision < 0
                : root.TryGetProperty("swagger", out var swagger) && swagger.GetString() == "2.0";
            if (!supported) throw new InvalidDataException($"{name}: expected OpenAPI 3.0.x, 3.1.x or Swagger 2.0.");
            var info = root.GetProperty("info");
            if (string.IsNullOrWhiteSpace(info.GetProperty("title").GetString()) ||
                string.IsNullOrWhiteSpace(info.GetProperty("version").GetString()))
                throw new InvalidDataException($"{name}: info.title and info.version are required.");
            // 3.1 可以单独交付模型目录。只有 Webhook 的文档没有可供当前渲染器展示的接口。
            if (!root.TryGetProperty("paths", out _) && !(number?.Minor == 1 &&
                root.TryGetProperty("components", out var components) && components.TryGetProperty("schemas", out _)))
                throw new InvalidDataException($"{name}: expected paths or OpenAPI 3.1 components.schemas.");
            return (SwaggerOfflineRenderer.Html(name, json, preset, root),
                SwaggerOfflineRenderer.Markdown(name, json, preset, root));
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or KeyNotFoundException)
        {
            throw new InvalidDataException($"{name}: {error.Message}", error);
        }
    }

    /// <summary>导出单个 JSON 文件或目录顶层的所有 JSON。全部渲染成功后覆盖同名 HTML 和 Markdown，保留其他文件。</summary>
    /// <param name="inputPath">输入文件或目录路径。</param>
    /// <param name="outputDirectory">输出目录。</param>
    /// <param name="preset">离线内容预设。</param>
    /// <returns>本次生成的文件绝对路径。</returns>
    public static IReadOnlyList<string> Export(string inputPath, string outputDirectory, SwaggerExportPreset preset = SwaggerExportPreset.Full)
    {
        var input = Path.GetFullPath(inputPath);
        var output = Path.GetFullPath(outputDirectory);
        var files = Directory.Exists(input)
            ? Directory.EnumerateFiles(input).Where(IsJson).OrderBy(path => path, StringComparer.Ordinal).ToArray()
            : new[] { input };
        if (files.Length == 0 || !IsJson(files[0])) throw new InvalidDataException($"Expected JSON input: {input}");
        var pending = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            var stem = Path.GetFileNameWithoutExtension(file);
            var target = Path.Combine(output, stem);
            if (pending.ContainsKey(target + ".html")) throw new InvalidDataException($"Duplicate document name: {stem}");
            var rendered = Render(Path.GetFileName(file), File.ReadAllText(file), preset);
            pending.Add(target + ".html", rendered.Html);
            pending.Add(target + ".md", rendered.Markdown);
        }
        Directory.CreateDirectory(output);
        foreach (var file in pending) File.WriteAllText(file.Key, file.Value);
        return pending.Keys.ToArray();

        static bool IsJson(string path) => string.Equals(Path.GetExtension(path), ".json", StringComparison.OrdinalIgnoreCase);
    }
}
