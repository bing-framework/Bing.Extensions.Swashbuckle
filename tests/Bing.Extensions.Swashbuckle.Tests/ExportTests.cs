using System.Text.Json;
using Bing.Swashbuckle;
using Bing.Swashbuckle.Internals;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;
using Microsoft.OpenApi.Readers;
using Swashbuckle.AspNetCore.Swagger;
using Swashbuckle.AspNetCore.SwaggerGen;
using Xunit;

namespace Bing.Extensions.Swashbuckle.Tests;

public sealed class ExportTests : IDisposable
{
    [Fact]
    public void Legacy_reader_does_not_silently_accept_native31_as_a_lossless_snapshot()
    {
        var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "native31.fixture.json"));
        Assert.Throws<Microsoft.OpenApi.Readers.Exceptions.OpenApiUnsupportedSpecVersionException>(
            () => LosslessOpenApiJson.ReadDocument(json));
    }

    [Fact]
    public void Native31_reading_formats_keep_nullable_types_and_migration_metadata()
    {
        var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "native31.fixture.json"));
        var html = SwaggerOfflineRenderer.Html("native", json, SwaggerExportPreset.Reading);
        var markdown = SwaggerOfflineRenderer.Markdown("native", json, SwaggerExportPreset.Reading);
        Assert.Contains("<td>note</td><td>否</td><td>null / string</td>", html);
        Assert.Contains("| note | 否 | null / string |", markdown);
        foreach (var text in new[] { html, markdown })
        {
            Assert.Contains("替代版本：v2", text);
            Assert.Contains("https://example.test/migrate", text);
            Assert.Contains("PaymentCard", text);
            Assert.Contains("判别字段：kind", text);
            Assert.Contains("card → ", text);
            Assert.Contains("cash → ", text);
            Assert.Contains("id 示例", text);
            Assert.Contains("42", text);
        }
    }

    [Fact]
    public void Reading_schema_examples_preserve_numbers_and_escape_markup_without_raw_definitions()
    {
        const string json = """
            {"openapi":"3.1.1","info":{"title":"Example","version":"1"},"paths":{},"components":{"schemas":{
            "Metric":{"type":"object","examples":[{"value":18446744073709551615}],"properties":{
              "value":{"type":["number","null"],"examples":[0.12345678901234567890123]},
              "label":{"type":"string","example":"<img src=x>"},
              "disabled":false}},
            "Choice":{"type":["integer","string","null"]}}}}
            """;
        var html = SwaggerOfflineRenderer.Html("v1", json, SwaggerExportPreset.Reading);
        var markdown = SwaggerOfflineRenderer.Markdown("v1", json, SwaggerExportPreset.Reading);
        foreach (var text in new[] { html, markdown })
        {
            Assert.Contains("18446744073709551615", text);
            Assert.Contains("0.12345678901234567890123", text);
            Assert.Contains("integer / string / null", text);
            Assert.Contains("disabled", text);
            Assert.DoesNotContain("完整文档与模型定义", text);
        }
        Assert.Contains("&lt;img src=x&gt;", html);
        Assert.DoesNotContain("<img", html);
        Assert.Contains("| disabled | 否 | false |", markdown);
    }

    [Theory]
    [InlineData(SwaggerExportPreset.Full)]
    [InlineData(SwaggerExportPreset.Reading)]
    public void Migration_links_without_dates_keep_their_titles_and_do_not_imply_deprecation(SwaggerExportPreset preset)
    {
        const string json = """
            {"info":{"title":"API"},"paths":{"/items":{"get":{"x-version-links":[{"href":"/migration","title":"本地指南"},{"href":"https://example.test/docs","title":"在线指南"}],"responses":{}}}}}
            """;
        var html = SwaggerOfflineRenderer.Html("v1", json, preset);
        var markdown = SwaggerOfflineRenderer.Markdown("v1", json, preset);
        Assert.Contains("href=\"https://example.test/docs\"", html);
        Assert.Contains("[在线指南](<https://example.test/docs>)", markdown);
        foreach (var output in new[] { html, markdown })
        {
            Assert.Contains("本地指南", output);
            Assert.Contains("/migration", output);
            Assert.DoesNotContain("已弃用", output);
            Assert.DoesNotContain("退役时间", output);
        }
    }

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "swagger-export-" + Guid.NewGuid().ToString("N"));

    private const string CompositionDocument = """
        {"openapi":"3.0.1","info":{"title":"composition","version":"v1"},"paths":{"/choice":{"get":{"responses":{"200":{"description":"selected","content":{"application/json":{"schema":{"oneOf":[{"$ref":"#/components/schemas/Base~1Item"},{"type":"integer","format":"int64"}]}}}}}}}},"components":{"schemas":{"Base/Item":{"type":"object","required":["id"],"properties":{"id":{"type":"string","description":"base id"}}},"Composed":{"allOf":[{"$ref":"#/components/schemas/Base~1Item"},{"type":"object","required":["own"],"properties":{"own":{"type":"string","description":"<img src=x onerror=alert(1)>"},"choice":{"anyOf":[{"$ref":"#/components/schemas/Base~1Item"},{"type":"integer","format":"int32"}]}}}]},"Alternatives":{"oneOf":[{"$ref":"#/components/schemas/CycleA"},{"$ref":"https://example.test/schema"}],"anyOf":[{"$ref":"#/components/schemas/Missing"},{"type":"object","required":["a|b"],"properties":{"a|b":{"type":"string","description":"x|y"}}}]},"CycleA":{"$ref":"#/components/schemas/CycleB"},"CycleB":{"$ref":"#/components/schemas/CycleA"},"Self":{"properties":{"self":{"type":"string"}},"allOf":[{"$ref":"#/components/schemas/Self"}]}}}}
        """;

    [Fact]
    public void Offline_composition_shows_branches_links_and_each_branches_own_required_properties()
    {
        var html = SwaggerOfflineRenderer.Html("v1", CompositionDocument);
        var model = html.Split("id=\"schema-Composed\"")[1].Split("<pre>")[0];
        Assert.Contains("allOf · 分支 1", model);
        Assert.Contains("href=\"#schema-Base%252FItem\"", model);
        Assert.Contains("<td>id</td><td>是</td><td>string</td><td>base id</td>", model);
        Assert.Contains("allOf · 分支 2", model);
        Assert.Contains("<td>own</td><td>是</td><td>string</td>", model);
        Assert.Contains("<td>choice</td><td>否</td>", model);
        Assert.Contains("anyOf", model);
        Assert.Contains("&lt;img src=x onerror=alert(1)&gt;", model);
        Assert.DoesNotContain("<img", html);

        var markdown = SwaggerOfflineRenderer.Markdown("v1", CompositionDocument);
        var section = markdown.Split("### Composed")[1].Split("```json")[0];
        Assert.Contains("allOf · 分支 1", section);
        Assert.Contains("[Base/Item](#schema-Base%252FItem)", section);
        Assert.Contains("| id | 是 | string | base id |", section);
        Assert.Contains("| own | 是 | string | &lt;img src=x onerror=alert\\(1\\)&gt; |", section);
        Assert.Contains("| choice | 否 | anyOf", section);
        Assert.Contains("<a id=\"schema-Base%2FItem\"></a>", markdown);
    }

    [Fact]
    public void Offline_inline_composition_and_unresolved_references_are_visible_without_network_links()
    {
        var html = SwaggerOfflineRenderer.Html("v1", CompositionDocument);
        var operation = html.Split("<h2>GET /choice</h2>")[1].Split("请求、响应与示例定义")[0];
        Assert.Contains("oneOf", operation);
        Assert.Contains("href=\"#schema-Base%252FItem\"", operation);
        Assert.Contains("integer / int64", operation);
        var alternatives = html.Split("id=\"schema-Alternatives\"")[1].Split("<pre>")[0];
        Assert.Contains("#/components/schemas/CycleA", alternatives);
        Assert.Contains("https://example.test/schema", alternatives);
        Assert.Contains("#/components/schemas/Missing", alternatives);
        Assert.DoesNotContain("href=\"https://example.test/schema\"", html);
        Assert.DoesNotContain("href=\"#schema-Missing\"", html);
        Assert.Contains("<td>a|b</td><td>是</td>", alternatives);

        var markdown = SwaggerOfflineRenderer.Markdown("v1", CompositionDocument);
        var readable = markdown.Split("## 完整文档与模型定义")[0];
        Assert.Contains("oneOf", readable.Split("## GET /choice")[1].Split("```json")[0]);
        Assert.Contains("https://example\\.test/schema", readable);
        Assert.Contains("| a\\|b | 是 | string | x\\|y |", readable);
    }

    [Fact]
    public void Offline_composition_expansion_is_bounded_and_keeps_the_original_document()
    {
        var branches = string.Join(",", Enumerable.Range(0, 140).Select(index =>
            "{\"type\":\"object\",\"properties\":{\"item" + index + "\":{\"type\":\"string\"}}}"));
        var json = "{\"info\":{\"title\":\"budget\"},\"paths\":{},\"components\":{\"schemas\":{\"Many\":{\"allOf\":[" + branches + "]}}}}";
        var html = SwaggerOfflineRenderer.Html("v1", json);
        var section = html.Split("id=\"schema-Many\"")[1].Split("<pre>")[0];
        Assert.Contains("组合分支超过展示上限", section);
        Assert.DoesNotContain("分支 129", section);
        Assert.Contains("item139", html);
        var markdown = SwaggerOfflineRenderer.Markdown("v1", json);
        var markdownSection = markdown.Split("### Many")[1].Split("```json")[0];
        Assert.Contains("组合分支超过展示上限", markdownSection);
        Assert.DoesNotContain("分支 129", markdownSection);
        Assert.Contains("item139", markdown);
    }

    [Fact]
    public void Offline_deep_composition_type_obeys_node_budget_after_depth_limit()
    {
        var branches = string.Join(",", Enumerable.Repeat("{\"type\":\"string\"}", 300));
        var nested = "{\"oneOf\":[" + branches + "]}";
        for (var index = 0; index < 12; index++) nested = "{\"type\":\"array\",\"items\":" + nested + "}";
        var json = "{\"info\":{\"title\":\"budget\"},\"paths\":{},\"components\":{\"schemas\":{\"Many\":{\"properties\":{\"deep\":" + nested + "}}}}}";

        var html = SwaggerOfflineRenderer.Html("v1", json);
        var htmlSection = html.Split("id=\"schema-Many\"")[1].Split("<pre>")[0];
        Assert.Equal(1, htmlSection.Count(character => character == '…'));
        var markdown = SwaggerOfflineRenderer.Markdown("v1", json);
        var markdownSection = markdown.Split("### Many")[1].Split("```json")[0];
        Assert.Equal(1, markdownSection.Count(character => character == '…'));
        Assert.Contains(json, markdown);
    }

    [Fact]
    public void Offline_composition_limits_repeated_referenced_properties()
    {
        var properties = string.Join(",", Enumerable.Range(0, 200).Select(index =>
            "\"field" + index + "\":{\"type\":\"string\"}"));
        var json = "{\"info\":{\"title\":\"budget\"},\"paths\":{},\"components\":{\"schemas\":{" +
            "\"Many\":{\"allOf\":[{\"$ref\":\"#/components/schemas/Wide\"},{\"$ref\":\"#/components/schemas/Wide\"}]}," +
            "\"Wide\":{\"properties\":{" + properties + "}}}}}";
        var html = SwaggerOfflineRenderer.Html("v1", json);
        var section = html.Split("id=\"schema-Many\"")[1].Split("<pre>")[0];
        Assert.Contains("组合属性超过展示上限", section);
        Assert.Equal(1, section.Split("<td>field199</td>").Length - 1);
        var markdown = SwaggerOfflineRenderer.Markdown("v1", json);
        var markdownSection = markdown.Split("### Many")[1].Split("```json")[0];
        Assert.Contains("组合属性超过展示上限", markdownSection);
        Assert.Equal(1, markdownSection.Split("| field199 | ").Length - 1);
    }

    [Theory]
    [InlineData("#/components/schemas/A%2Fproperties%2FB")]
    [InlineData("#/definitions/A%2Fproperties%2FB")]
    public void Offline_nested_pointer_with_encoded_slashes_does_not_create_missing_model_anchor(string reference)
    {
        var json = """
            {"openapi":"3.0.1","info":{"title":"test"},"paths":{"/items":{"get":{"responses":{"200":{"schema":{"$ref":"REFERENCE"}}}}}},"components":{"schemas":{"A":{"type":"object","properties":{"B":{"type":"string"}}}}},"definitions":{"A":{"type":"object","properties":{"B":{"type":"string"}}}}}
            """.Replace("REFERENCE", reference);
        var readable = SwaggerOfflineRenderer.Html("v1", json).Split("<section id=\"schemas\">")[0];
        Assert.Contains(reference, readable);
        Assert.DoesNotContain("href=\"#schema-", readable);
    }

    [Theory]
    [InlineData("0", true)]
    [InlineData("01", false)]
    [InlineData("-1", false)]
    [InlineData("1", false)]
    [InlineData("9999999999999999999", false)]
    [InlineData("-", false)]
    [InlineData("a", false)]
    public void Offline_pointer_array_indices_resolve_or_fall_back_safely(string index, bool resolved)
    {
        var reference = "#/paths/~1source/get/parameters/" + index;
        var json = """
            {"openapi":"3.0.1","info":{"title":"test"},"paths":{"/source":{"get":{"parameters":[{"name":"shared","in":"query","schema":{"type":"string"},"description":"array parameter"}],"responses":{}}},"/target":{"get":{"parameters":[{"$ref":"REFERENCE"}],"responses":{}}}}}
            """.Replace("REFERENCE", reference);
        var readable = SwaggerOfflineRenderer.Html("v1", json).Split("<h2>GET /target</h2>")[1].Split("</table>")[0];
        var markdown = SwaggerOfflineRenderer.Markdown("v1", json).Split("## GET /target")[1];
        if (resolved)
        {
            Assert.Contains("<td>shared</td><td>query</td>", readable);
            Assert.Contains("array parameter</td>", readable);
            Assert.Contains("| shared | query | 否 | string | array parameter |", markdown);
        }
        else
        {
            Assert.Contains(reference + "</td>", readable);
            Assert.DoesNotContain("<td>shared</td>", readable);
        }
    }

    [Fact]
    public void Offline_pointer_array_index_with_encoded_null_remains_unresolved()
    {
        const string reference = "#/paths/~1source/get/parameters/1%00";
        const string json = """
            {"info":{"title":"test"},"paths":{"/source":{"get":{"parameters":[{"name":"first","in":"query"},{"name":"second","in":"query"}],"responses":{}}},"/target":{"get":{"parameters":[{"$ref":"#/paths/~1source/get/parameters/1%00"}],"responses":{}}}}}
            """;
        var readable = SwaggerOfflineRenderer.Html("v1", json).Split("<h2>GET /target</h2>")[1].Split("</table>")[0];
        Assert.Contains(reference + "</td>", readable);
        Assert.DoesNotContain("<td>second</td>", readable);
        var markdown = SwaggerOfflineRenderer.Markdown("v1", json).Split("## GET /target")[1];
        Assert.Contains("\\" + reference + " |", markdown);
        Assert.DoesNotContain("| second | query |", markdown);
    }

    [Fact]
    public void Offline_local_references_resolve_before_overrides_and_preserve_safe_model_links()
    {
        const string json = """
            {"openapi":"3.0.1","info":{"title":"test"},"paths":{"/items":{"parameters":[{"$ref":"#/components/parameters/Q"}],"post":{"parameters":[{"name":"q","in":"query","description":"operation wins","schema":{"type":"string"}}],"requestBody":{"$ref":"#/components/requestBodies/Body"},"responses":{"200":{"$ref":"#/components/responses/Ok"}}}}},"components":{"parameters":{"Q":{"name":"q","in":"query","description":"obsolete parameter"}},"requestBodies":{"Body":{"description":"resolved body","required":true,"content":{"application/json":{"schema":{"$ref":"#/components/schemas/A~1B~0C"}}}}},"responses":{"Ok":{"description":"resolved response","content":{"application/json":{"schema":{"type":"array","items":{"$ref":"#/components/schemas/A~1B~0C"}}}}}},"schemas":{"A/B~C":{"type":"object","required":["displayName"],"properties":{"displayName":{"type":"string","description":"searchable property"},"next":{"$ref":"#/components/schemas/A~1B~0C"}}}}}}
            """;
        var html = SwaggerOfflineRenderer.Html("v1", json);
        var table = html.Split("<h3>参数</h3>")[1].Split("</table>")[0];
        Assert.DoesNotContain("obsolete parameter", table);
        Assert.Contains("operation wins", table);
        Assert.Contains("resolved body · 必填：是", html);
        Assert.Contains("resolved response</td>", html);
        Assert.Contains("href=\"#schema-A%252FB~C\"", html);
        Assert.Contains("id=\"schema-A%2FB~C\"", html);
        Assert.Contains("id=\"schema-search\"", html);
        Assert.Contains("<td>displayName</td><td>是</td>", html);
        var markdown = SwaggerOfflineRenderer.Markdown("v1", json);
        Assert.Contains("resolved body", markdown);
        Assert.Contains("| 200 | resolved response |", markdown);
    }

    [Fact]
    public void Offline_missing_external_and_cyclic_references_remain_visible_without_false_links()
    {
        const string json = """
            {"swagger":"2.0","info":{"title":"test"},"paths":{"/items":{"get":{"parameters":[{"$ref":"#/parameters/A"},{"$ref":"https://example.test/parameter.json"}],"responses":{"200":{"$ref":"#/responses/Ok"},"400":{"schema":{"$ref":"#/definitions/Missing"}}}}}},"parameters":{"A":{"$ref":"#/parameters/B"},"B":{"$ref":"#/parameters/A"}},"responses":{"Ok":{"description":"Swagger2 response","schema":{"$ref":"#/definitions/Item"}}},"definitions":{"Item":{"type":"object","properties":{"name":{"type":"string"}}}}}
            """;
        var html = SwaggerOfflineRenderer.Html("v2", json);
        var readable = html.Split("<section id=\"complete-document\">")[0];
        Assert.Contains("#/parameters/A</td>", readable);
        Assert.Contains("https://example.test/parameter.json</td>", readable);
        Assert.DoesNotContain("href=\"#schema-Missing\"", html);
        Assert.Contains("Swagger2 response</td>", html);
        Assert.Contains("href=\"#schema-Item\"", html);
    }

    [Fact]
    public void Readable_export_uses_effective_parameters_schema_links_and_encoded_examples()
    {
        const string json = """
            {"openapi":"3.0.1","info":{"title":"test","version":"v1"},"paths":{"/items":{"parameters":[{"name":"q","in":"query","description":"old parameter","schema":{"type":"string"}}],"get":{"parameters":[{"name":"q","in":"query","required":true,"description":"new | parameter","schema":{"type":"integer"}}],"responses":{"200":{"description":"ok","content":{"application/json":{"schema":{"$ref":"#/components/schemas/Item"},"example":"<img src=x onerror=alert(1)>"}}}}}}},"components":{"schemas":{"Item":{"type":"object"}}}}
            """;
        var html = SwaggerOfflineRenderer.Html("v1", json);
        var table = html.Substring(html.IndexOf("<h3>参数</h3>", StringComparison.Ordinal));
        table = table.Substring(0, table.IndexOf("</table>", StringComparison.Ordinal));
        Assert.DoesNotContain("old parameter", table);
        Assert.Contains("new | parameter", table);
        Assert.Contains("<td>是</td>", table);
        Assert.Contains("href=\"#schema-Item\"", html);
        Assert.Contains("id=\"schema-Item\"", html);
        Assert.Contains("&lt;img src=x onerror=alert(1)&gt;", html);
        Assert.DoesNotContain("<img", html);
        Assert.Contains("new \\| parameter", SwaggerOfflineRenderer.Markdown("v1", json));
    }

    [Fact]
    public async Task All_registered_documents_export_in_stable_order_with_lossless_values_and_offline_content()
    {
        var source = Document();
        using var services = Services(new Provider(source));
        var files = await services.ExportSwaggerAsync(options => options.OutputDirectory = _directory);
        Assert.Equal(8, files.Count);
        Assert.EndsWith("openapi-v1.json", files[0]);
        var json = File.ReadAllText(files[0]);
        Assert.Contains("18446744073709551615", json);
        using var parsed = JsonDocument.Parse(json);
        Assert.Equal(ulong.MaxValue, parsed.RootElement.GetProperty("x-limit").GetUInt64());
        var yaml = File.ReadAllText(Path.Combine(_directory, "openapi-v1.yaml"));
        Assert.Contains("18446744073709551615", yaml);
        new OpenApiStringReader().Read(yaml, out var diagnostics);
        Assert.Empty(diagnostics.Errors);
        var html = File.ReadAllText(Path.Combine(_directory, "openapi-v1.html"));
        Assert.Contains("charset=\"utf-8\"", html);
        Assert.Contains("&lt;script&gt;", html);
        Assert.DoesNotContain("<script>alert", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("id=\"search\"", html);
        Assert.Contains("<th>状态</th>", html);
        Assert.DoesNotContain("<link", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("POST /items", html);
        Assert.Contains("18446744073709551615", html);
        Assert.Contains("## POST /items", File.ReadAllText(Path.Combine(_directory, "openapi-v1.md")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Reading_preset_keeps_examples_and_does_not_change_json_or_yaml(bool v2)
    {
        using var services = Services(new Provider(Document()));
        async Task Export(string folder, bool reading) => await services.ExportSwaggerAsync(options =>
        {
            options.OutputDirectory = Path.Combine(_directory, folder);
            options.DocumentNames.Add("v1");
            options.SerializeAsV2 = v2;
            if (reading) options.Preset = SwaggerExportPreset.Reading;
        });
        await Export("default", false);
        await Export("reading", true);
        string Read(string folder, string extension) =>
            File.ReadAllText(Path.Combine(_directory, folder, "openapi-v1." + extension));
        foreach (var extension in new[] { "json", "yaml" })
            Assert.Equal(Read("default", extension), Read("reading", extension));
        foreach (var extension in new[] { "md", "html" })
        {
            Assert.Contains("完整文档与模型定义", Read("default", extension));
            var reading = Read("reading", extension);
            Assert.Contains("POST /items", reading);
            Assert.Contains("preferred", reading);
            if (!v2) Assert.Contains("other", reading);
            Assert.DoesNotContain("完整文档与模型定义", reading);
            Assert.DoesNotContain("18446744073709551615", reading);
            Assert.DoesNotContain("CreateItem", reading);
        }
    }

    [Fact]
    public void Reading_markdown_preserves_composed_model_links_and_request_examples_without_raw_definitions()
    {
        var markdown = SwaggerOfflineRenderer.Markdown("v1", CompositionDocument, SwaggerExportPreset.Reading);
        Assert.Contains("allOf", markdown);
        Assert.Contains("base id", markdown);
        Assert.Contains("#schema-Base", markdown);
        Assert.DoesNotContain("\"properties\"", markdown);
        const string body = """
            {"info":{"title":"Items"},"paths":{"/items":{"post":{"requestBody":{"content":{"application/json":{"example":{"id":18446744073709551615}}}},"responses":{}}}}}
            """;
        var request = SwaggerOfflineRenderer.Markdown("v1", body, SwaggerExportPreset.Reading);
        Assert.Contains("18446744073709551615", request);
        Assert.DoesNotContain("\"requestBody\"", request);
    }

    [Fact]
    public async Task Invalid_preset_fails_before_document_build()
    {
        var provider = new Provider(Document());
        using var services = Services(provider);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => services.ExportSwaggerAsync(options =>
        {
            options.OutputDirectory = _directory;
            options.Preset = (SwaggerExportPreset)42;
        }));
        Assert.Null(provider.LastRequest);
    }

    [Fact]
    public async Task Swagger2_uses_single_examples_and_transform_does_not_mutate_provider_document()
    {
        var source = Document();
        using var services = Services(new Provider(source));
        await services.ExportSwaggerAsync(options =>
        {
            options.OutputDirectory = _directory;
            options.DocumentNames.Add("v2");
            options.SerializeAsV2 = true;
            options.Formats = SwaggerExportFormat.Json;
            options.TransformDocument = (_, document) => document.Info.Title = "offline";
        });
        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(_directory, "openapi-v2.json")));
        Assert.Equal("2.0", json.RootElement.GetProperty("swagger").GetString());
        Assert.Equal("offline", json.RootElement.GetProperty("info").GetProperty("title").GetString());
        Assert.Equal("preferred", json.RootElement.GetProperty("paths").GetProperty("/items").GetProperty("post")
            .GetProperty("responses").GetProperty("200").GetProperty("examples").GetProperty("application/json").GetString());
        Assert.Equal("<script>alert(1)</script>", source.Info.Title);
        Assert.Equal(2, source.Paths["/items"].Operations[OperationType.Post].Responses["200"].Content["application/json"].Examples.Count);
    }

    [Fact]
    public async Task Sync_only_provider_receives_host_and_base_path_and_safe_filenames()
    {
        var provider = new Provider(Document());
        using var services = Services(provider);
        await services.ExportSwaggerAsync(options =>
        {
            options.OutputDirectory = _directory;
            options.DocumentNames.Add("../custom/version");
            options.Formats = SwaggerExportFormat.Json;
            options.Host = "api.example.test";
            options.BasePath = "/prefix";
        });
        Assert.Equal(("../custom/version", "api.example.test", "/prefix"), provider.LastRequest);
        Assert.Single(Directory.GetFiles(_directory));
        Assert.Contains("%2F", Path.GetFileName(Directory.GetFiles(_directory)[0]));
    }

    [Theory]
    [InlineData("bearer", "basic")]
    [InlineData("Bearer", "Basic")]
    public async Task Swagger2_maps_Bearer_to_its_wire_header_and_preserves_basic_and_references(string bearer, string basic)
    {
        var source = Document();
        source.Components = new OpenApiComponents { SecuritySchemes =
        {
            ["Bearer"] = new OpenApiSecurityScheme { Type = SecuritySchemeType.Http, Scheme = bearer },
            ["Basic"] = new OpenApiSecurityScheme { Type = SecuritySchemeType.Http, Scheme = basic }
        } };
        source.SecurityRequirements.Add(new OpenApiSecurityRequirement
        { [new OpenApiSecurityScheme { Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" } }] = Array.Empty<string>() });
        using var services = Services(new Provider(source));
        var files = await services.ExportSwaggerAsync(options =>
        { options.OutputDirectory = _directory; options.SerializeAsV2 = true; options.Formats = SwaggerExportFormat.Json; });
        using var json = JsonDocument.Parse(File.ReadAllText(files[0]));
        var security = json.RootElement.GetProperty("securityDefinitions");
        Assert.Equal("apiKey", security.GetProperty("Bearer").GetProperty("type").GetString());
        Assert.Equal("Authorization", security.GetProperty("Bearer").GetProperty("name").GetString());
        Assert.Equal("header", security.GetProperty("Bearer").GetProperty("in").GetString());
        Assert.Equal("basic", security.GetProperty("Basic").GetProperty("type").GetString());
        Assert.True(json.RootElement.GetProperty("security")[0].TryGetProperty("Bearer", out _));
        Assert.Equal(SecuritySchemeType.Http, source.Components.SecuritySchemes["Bearer"].Type);
    }

    [Theory]
    [InlineData("cookie")]
    [InlineData("oidc")]
    [InlineData("multi-oauth")]
    public async Task Swagger2_rejects_unrepresentable_security_with_actionable_diagnostic(string kind)
    {
        var source = Document();
        var scheme = kind switch
        {
            "cookie" => new OpenApiSecurityScheme { Type = SecuritySchemeType.ApiKey, In = ParameterLocation.Cookie, Name = "session" },
            "oidc" => new OpenApiSecurityScheme { Type = SecuritySchemeType.OpenIdConnect, OpenIdConnectUrl = new Uri("https://example.test/.well-known/openid-configuration") },
            _ => new OpenApiSecurityScheme { Type = SecuritySchemeType.OAuth2, Flows = new OpenApiOAuthFlows
            {
                Implicit = new OpenApiOAuthFlow { AuthorizationUrl = new Uri("https://example.test/auth") },
                Password = new OpenApiOAuthFlow { TokenUrl = new Uri("https://example.test/token") }
            } }
        };
        source.Components = new OpenApiComponents { SecuritySchemes = { ["Unsupported"] = scheme } };
        using var services = Services(new Provider(source));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => services.ExportSwaggerAsync(options =>
        { options.OutputDirectory = _directory; options.SerializeAsV2 = true; }));
        Assert.Contains("Unsupported", error.Message);
        Assert.Contains("v1", error.Message);
        Assert.Contains("TransformDocument", error.Message);
        Assert.False(Directory.Exists(_directory));
    }

    [Fact]
    public async Task Async_provider_is_preferred_and_scoped_dependencies_are_disposed()
    {
        var provider = new AsyncProvider();
        var collection = new ServiceCollection();
        collection.AddScoped<IAsyncSwaggerProvider>(_ => provider);
        using var services = collection.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        await services.ExportSwaggerAsync(options =>
        {
            options.OutputDirectory = _directory;
            options.DocumentNames.Add("custom");
        });
        Assert.Equal(1, provider.Calls);
        Assert.True(provider.Disposed);
    }

    [Fact]
    public async Task Export_waits_for_async_only_scoped_disposal_exactly_once()
    {
        var provider = new AsyncOnlyDisposableProvider();
        var collection = new ServiceCollection();
        collection.AddScoped<IAsyncSwaggerProvider>(_ => provider);
        using var services = collection.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        await services.ExportSwaggerAsync(options =>
        { options.OutputDirectory = _directory; options.DocumentNames.Add("custom"); });
        Assert.Equal(1, provider.Disposals);
        Assert.True(provider.Completed);
    }

    [Fact]
    public async Task Generation_failure_does_not_write_partial_outputs_or_replace_existing_files()
    {
        Directory.CreateDirectory(_directory);
        var prior = Path.Combine(_directory, "openapi-v1.json");
        File.WriteAllText(prior, "previous");
        using var services = Services(new Provider(Document()) { FailOn = "v2" });
        await Assert.ThrowsAsync<InvalidOperationException>(() => services.ExportSwaggerAsync(options => options.OutputDirectory = _directory));
        Assert.Equal("previous", File.ReadAllText(prior));
        Assert.Single(Directory.GetFiles(_directory));
    }

    [Fact]
    public async Task Cancellation_is_honored_before_generation()
    {
        var provider = new Provider(Document());
        using var services = Services(provider);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => services.ExportSwaggerAsync(
            options => options.OutputDirectory = _directory, new CancellationToken(true)));
        Assert.Null(provider.LastRequest);
        Assert.False(Directory.Exists(_directory));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(16)]
    public async Task Invalid_formats_are_rejected_before_generation(int formats)
    {
        using var services = Services(new Provider(Document()));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => services.ExportSwaggerAsync(options =>
        { options.OutputDirectory = _directory; options.Formats = (SwaggerExportFormat)formats; }));
    }

    [Fact]
    public async Task Document_names_that_collide_on_portable_filesystems_are_rejected()
    {
        using var services = Services(new Provider(Document()));
        await Assert.ThrowsAsync<ArgumentException>(() => services.ExportSwaggerAsync(options =>
        { options.OutputDirectory = _directory; options.DocumentNames.Add("A"); options.DocumentNames.Add("a"); }));
    }

    private static ServiceProvider Services(Provider provider)
    {
        var services = new ServiceCollection();
        services.Configure<SwaggerGeneratorOptions>(options =>
        { options.SwaggerDocs["v2"] = new OpenApiInfo(); options.SwaggerDocs["v1"] = new OpenApiInfo(); });
        services.AddSingleton<ISwaggerProvider>(provider);
        return services.BuildServiceProvider();
    }

    private static OpenApiDocument Document() => new()
    {
        Info = new OpenApiInfo { Title = "<script>alert(1)</script>", Version = "v1", Description = "离线说明" },
        Extensions = { ["x-limit"] = LosslessOpenApiJson.CreateAny("18446744073709551615") },
        Paths = new OpenApiPaths
        {
            ["/items"] = new OpenApiPathItem { Operations =
            {
                [OperationType.Post] = new OpenApiOperation
                {
                    Summary = "创建条目", OperationId = "CreateItem", Responses = new OpenApiResponses
                    {
                        ["200"] = new OpenApiResponse { Description = "成功", Content =
                        {
                            ["application/json"] = new OpenApiMediaType { Examples =
                            {
                                ["another"] = new OpenApiExample { Value = new OpenApiString("other") },
                                ["default"] = new OpenApiExample { Value = new OpenApiString("preferred") }
                            } }
                        } }
                    }
                }
            } }
        }
    };

    private sealed class Provider(OpenApiDocument document) : ISwaggerProvider
    {
        public string FailOn { get; set; }
        public (string, string, string)? LastRequest { get; private set; }
        public OpenApiDocument GetSwagger(string documentName, string host = null, string basePath = null)
        {
            LastRequest = (documentName, host, basePath);
            if (documentName == FailOn) throw new InvalidOperationException("generation failed");
            return document;
        }
    }

    private sealed class AsyncProvider : IAsyncSwaggerProvider, IDisposable
    {
        public int Calls { get; private set; }
        public bool Disposed { get; private set; }
        public Task<OpenApiDocument> GetSwaggerAsync(string documentName, string host = null, string basePath = null)
        { Calls++; return Task.FromResult(Document()); }
        public void Dispose() => Disposed = true;
    }

    private sealed class AsyncOnlyDisposableProvider : IAsyncSwaggerProvider, IAsyncDisposable
    {
        public int Disposals { get; private set; }
        public bool Completed { get; private set; }
        public Task<OpenApiDocument> GetSwaggerAsync(string documentName, string host = null, string basePath = null) => Task.FromResult(Document());
        public async ValueTask DisposeAsync()
        {
            Disposals++;
            await Task.Yield();
            Completed = true;
        }
    }

    public void Dispose() { if (Directory.Exists(_directory)) Directory.Delete(_directory, true); }
}
