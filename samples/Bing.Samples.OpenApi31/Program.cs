using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.OpenApi;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddAuthentication("Bearer").AddBearerToken("Bearer");
builder.Services.AddAuthorization();
foreach (var version in new[] { "3.0", "3.1" })
{
    builder.Services.AddOpenApi(version, options =>
    {
        options.OpenApiVersion = version == "3.1" ? OpenApiSpecVersion.OpenApi3_1 : OpenApiSpecVersion.OpenApi3_0;
        options.AddSchemaTransformer((schema, context, _) =>
        {
            if (context.JsonTypeInfo.Type == typeof(Order))
                schema.Properties!["id"] = new OpenApiSchema { Type = JsonSchemaType.Integer, Format = "int32", Examples = [JsonValue.Create(42)!] };
            return Task.CompletedTask;
        });
        options.AddDocumentTransformer((document, _, _) =>
        {
            // 固定示例地址，避免本机临时端口影响两种格式的比较。
            document.Servers = [new OpenApiServer { Url = "https://example.test" }];
            document.AddComponent("Bearer", new OpenApiSecurityScheme { Type = SecuritySchemeType.Http, Scheme = "bearer" });
            var get = document.Paths["/api/orders/{id}"].Operations![HttpMethod.Get];
            get.Security = [new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference("Bearer", document)] = [] }];
            // 在独立进程里模拟主库的操作扩展，验证新版写入器是否保留字段。
            get.Deprecated = true;
            get.Extensions = new Dictionary<string, IOpenApiExtension>()
            {
                ["x-sunset"] = new JsonNodeExtension("2030-01-01T00:00:00Z"),
                ["x-successor-version"] = new JsonNodeExtension("v2"),
                ["x-version-links"] = new JsonNodeExtension(new JsonArray(new JsonObject
                {
                    ["rel"] = "sunset", ["href"] = "https://example.test/migrate"
                }))
            };
            return Task.CompletedTask;
        });
    });
}

var app = builder.Build();
app.MapOpenApi();
app.MapGet("/api/orders/{id:int}", (int id) =>
    new Page<Order>([new Order { Id = id, Payment = new Card("1234") }]))
    .WithName("GetOrder").RequireAuthorization();
app.MapPost("/api/files", (IFormFile file) => Results.Ok(file.Length))
    .WithName("UploadFile").DisableAntiforgery();
app.Run();

/// <summary>验证泛型集合的模型引用。</summary>
public record Page<T>(T[] Items);

/// <summary>同时包含必填、可选与多态属性的订单。</summary>
public class Order
{
    /// <summary>订单编号。</summary>
    public required int Id { get; init; }
    /// <summary>可省略的备注。</summary>
    public string? Note { get; init; }
    /// <summary>支付方式。</summary>
    public required Payment Payment { get; init; }
}

/// <summary>用显式判别值区分支付方式。</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(Card), "card")]
[JsonDerivedType(typeof(Cash), "cash")]
public abstract record Payment;

/// <summary>银行卡支付。</summary>
public record Card(string LastFour) : Payment;

/// <summary>现金支付。</summary>
public record Cash(string Currency) : Payment;
