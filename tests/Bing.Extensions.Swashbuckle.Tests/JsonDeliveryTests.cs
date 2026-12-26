using Bing.Swashbuckle;
using Xunit;

namespace Bing.Extensions.Swashbuckle.Tests;

/// <summary>直接交付宿主或文件提供的 JSON，独立于 Swashbuckle Provider 和旧版 Reader。</summary>
public sealed class JsonDeliveryTests
{
    [Theory]
    [InlineData("3.0.4")]
    [InlineData("3.1.1")]
    public void Full_preserves_original_document_and_reading_omits_raw_extensions(string version)
    {
        var json = """
            {"openapi":"VERSION","info":{"title":"Catalog","version":"1"},"paths":{"x-ignored":"text"},
             "x-proof":{"id":18446744073709551615,"price":0.123456789123456789,"text":"<script>noop</script>"}}
            """.Replace("VERSION", version);
        var full = SwaggerJsonExport.Render("orders", json);
        Assert.Contains(json, full.Markdown);
        Assert.Contains(json, System.Net.WebUtility.HtmlDecode(full.Html));
        Assert.DoesNotContain("<script>noop", full.Html);
        var reading = SwaggerJsonExport.Render("orders", json, SwaggerExportPreset.Reading);
        Assert.DoesNotContain("x-proof", reading.Markdown);
        Assert.DoesNotContain("x-proof", reading.Html);
    }

    [Fact]
    public void File_and_directory_delivery_keep_names_skip_non_json_and_prepare_before_writing()
    {
        var dir = Path.Combine(Path.GetTempPath(), "offline " + Guid.NewGuid().ToString("N"));
        var output = Path.Combine(dir, "delivery");
        Directory.CreateDirectory(dir);
        try
        {
            var first = Path.Combine(dir, "商品 v1.json");
            File.Copy(Path.Combine(AppContext.BaseDirectory, "native31.fixture.json"), first);
            File.WriteAllText(Path.Combine(dir, "note.txt"), "unchanged");
            var files = SwaggerJsonExport.Export(first, output);
            Assert.Equal(2, files.Count);
            Assert.Contains(Path.Combine(output, "商品 v1.html"), files);
            Assert.Contains(Path.Combine(output, "商品 v1.md"), files);
            File.WriteAllText(Path.Combine(dir, "catalog.json"), """
                {"openapi":"3.0.4","info":{"title":"Catalog","version":"1"},"paths":{},
                 "components":{"schemas":{"Item":{"properties":{"memo":{"type":"string","nullable":true,"example":"memo42"}}}}}}
                """);
            Assert.Equal(4, SwaggerJsonExport.Export(dir, output, SwaggerExportPreset.Reading).Count);
            var text = File.ReadAllText(Path.Combine(output, "catalog.md"));
            Assert.Contains("string / null", text);
            Assert.Contains("memo42", text);
            File.WriteAllText(Path.Combine(dir, "z.json"), "{");
            var error = Assert.Throws<InvalidDataException>(() => SwaggerJsonExport.Export(dir, output));
            Assert.Contains("z.json", error.Message);
            Assert.Equal(text, File.ReadAllText(Path.Combine(output, "catalog.md")));
            Assert.Equal("unchanged", File.ReadAllText(Path.Combine(dir, "note.txt")));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"openapi":"3.0.4","info":{"title":"A","version":"1"},"components":{"schemas":{}}}""")]
    [InlineData("""{"openapi":"3.1.1","info":{"title":"A","version":"1"}}""")]
    [InlineData("""{"openapi":"3.1.extra","info":{"title":"A","version":"1"},"paths":{}}""")]
    [InlineData("""{"openapi":"3.1.0","info":{},"paths":{}}""")]
    [InlineData("""{"openapi":"3.1.0","info":{"title":"A","version":"1"},"paths":[]}""")]
    public void Invalid_document_reports_its_name(string json)
    {
        Assert.Contains("input", Assert.Throws<InvalidDataException>(() => SwaggerJsonExport.Render("input", json)).Message);
    }

    [Fact]
    public void Only_30_uses_nullable_to_extend_an_explicit_type()
    {
        const string json = """
            {"openapi":"VERSION","info":{"title":"Items","version":"1"},"paths":{},
             "components":{"schemas":{"Item":{"properties":{"tag":{"type":"string","nullable":true}}}}}}
            """;
        var old = SwaggerJsonExport.Render("v30", json.Replace("VERSION", "3.0.4"), SwaggerExportPreset.Reading);
        var current = SwaggerJsonExport.Render("v31", json.Replace("VERSION", "3.1.1"), SwaggerExportPreset.Reading);
        Assert.Contains("string / null", old.Markdown);
        Assert.DoesNotContain("string / null", current.Markdown);
        Assert.DoesNotContain("string / null", current.Html);
    }

    [Fact]
    public void Swagger2_definitions_and_response_examples_still_render()
    {
        var reading = SwaggerJsonExport.Render("legacy", """
            {"swagger":"2.0","info":{"title":"Items","version":"1"},"paths":{"/items":{"get":{
              "responses":{"200":{"description":"OK","schema":{"$ref":"#/definitions/Item"},
                "examples":{"application/json":{"name":"apple42"}}}}
            }}},"definitions":{"Item":{"type":"object","properties":{"name":{"type":"string"}}}}}
            """, SwaggerExportPreset.Reading);
        Assert.Contains("[Item](#schema-Item)", reading.Markdown);
        Assert.Contains("apple42", reading.Markdown);
        Assert.Contains("apple42", reading.Html);
    }

    [Fact]
    public void Components_only_31_document_can_deliver_a_model_catalog()
    {
        var reading = SwaggerJsonExport.Render("models", """
            {"openapi":"3.1.1","info":{"title":"A","version":"1"},"components":{"schemas":{"Size":{"type":"integer"}}}}
            """, SwaggerExportPreset.Reading);
        Assert.Contains("### Size", reading.Markdown);
        Assert.Contains("schema-Size", reading.Html);
    }

    [Fact]
    public void Reading_includes_inline_request_and_response_schema_examples()
    {
        var reading = SwaggerJsonExport.Render("items", """
            {"openapi":"3.1.1","info":{"title":"Items","version":"1"},"paths":{"/items":{"post":{
              "requestBody":{"content":{"application/json":{"schema":{"type":"integer","examples":[18446744073709551615]}}}},
              "responses":{"200":{"description":"OK","content":{"application/json":{"schema":{"type":"object",
                "properties":{"receipt":{"type":"string","example":"saved42"}},"required":["receipt"],
                "example":{"receipt":"receipt101"}}}}}}
            }}}}
            """, SwaggerExportPreset.Reading);
        foreach (var text in new[] { reading.Html, reading.Markdown })
        {
            Assert.Contains("18446744073709551615", text);
            Assert.Contains("saved42", text);
            Assert.Contains("receipt101", text);
        }
        Assert.Contains("| receipt | 是 | string |", reading.Markdown);
        Assert.Contains("<td>receipt</td><td>是</td><td>string</td>", reading.Html);
    }
}
