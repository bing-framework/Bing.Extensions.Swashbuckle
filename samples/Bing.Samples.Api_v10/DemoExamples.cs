using System.ComponentModel;
using Bing.Swashbuckle.Examples;

public enum DemoState
{
    [Description("停用")] Disabled = -1,
    [Description("就绪")] Ready = 1
}
public record DemoRequest(string Name, DemoState State);
public record DemoItem(int Id, string Name, DemoState State);
public sealed class DemoRequestExamples : ISwaggerExamplesProvider<DemoRequest>
{
    public IEnumerable<SwaggerExample<DemoRequest>> GetExamples()
    {
        yield return new("default", new("正常商品", DemoState.Ready), "正常商品");
        yield return new("disabled", new("停用商品", DemoState.Disabled), "停用商品");
    }
}
public sealed class DemoItemExamples : ISwaggerExamplesProvider<DemoItem>
{
    public IEnumerable<SwaggerExample<DemoItem>> GetExamples()
    {
        yield return new("default", new(1, "正常商品", DemoState.Ready), "成功结果");
        yield return new("disabled", new(2, "停用商品", DemoState.Disabled), "停用结果");
    }
}
