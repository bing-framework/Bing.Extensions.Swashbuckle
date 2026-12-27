using Bing.Swashbuckle;
using Bing.Swashbuckle.Knife4j;
using Microsoft.AspNetCore.Mvc;
using Microsoft.OpenApi.Models;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddControllers();
builder.Services.AddSwaggerEx(options =>
{
    options.AddSwaggerGenAction = gen =>
    {
        gen.SwaggerDoc("orders", new OpenApiInfo { Title = "Orders", Version = "1" });
        gen.SwaggerDoc("inventory", new OpenApiInfo { Title = "Inventory", Version = "1" });
    };
});

var app = builder.Build();
var jar = builder.Configuration["knife4j-jar"] ?? Environment.GetEnvironmentVariable("BING_KNIFE4J_JAR")
    ?? throw new InvalidOperationException("请使用 --knife4j-jar 指定 Knife4j 4.5.0 官方 JAR 的路径。");
app.UseSwaggerExWithKnife4jGroups(jar);
app.MapControllers();
app.MapGet("/", () => Results.Redirect("/swagger/resources/knife4j/")).ExcludeFromDescription();
app.Run();

[ApiController, Route("api/orders"), ApiExplorerSettings(GroupName = "orders")]
public sealed class OrdersController : ControllerBase
{
    [HttpGet, EndpointSummary("订单列表")]
    public string[] Get() => ["order-1", "order-2"];
}

[ApiController, Route("api/inventory"), ApiExplorerSettings(GroupName = "inventory")]
public sealed class InventoryController : ControllerBase
{
    [HttpGet, EndpointSummary("库存查询")]
    public int Get() => 12;
}
