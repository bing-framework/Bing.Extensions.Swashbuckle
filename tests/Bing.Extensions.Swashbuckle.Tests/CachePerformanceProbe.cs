using System.Diagnostics;
using System.Reflection;
using Bing.Swashbuckle;
using Bing.Swashbuckle.Internals;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.Extensions.DependencyInjection;
using Swashbuckle.AspNetCore.Swagger;
using Swashbuckle.AspNetCore.SwaggerGen;
using Xunit;
using Xunit.Abstractions;

namespace Bing.Extensions.Swashbuckle.Tests;

public class CachePerformanceProbe
{
    private readonly ITestOutputHelper _output;
    public CachePerformanceProbe(ITestOutputHelper output) => _output = output;

    [Theory, Trait("Category", "PerformanceProbe")]
    [InlineData(50, 40, 0)]
    [InlineData(500, 20, 0)]
    [InlineData(2000, 10, 0)]
    [InlineData(500, 20, 50000000)]
    public void Compare_generation_and_snapshot_restoration_at_fixed_size(int paths, int iterations, int filterWork)
    {
        using var services = CreateProbeServices(paths, filterWork);
        var generator = services.GetRequiredService<SwaggerGenerator>();
        var cached = services.GetRequiredService<ISwaggerProvider>();
        for (var i = 0; i < 3; i++) { generator.GetSwagger("v1"); cached.GetSwagger("v1"); }
        var generated = Measure(() => generator.GetSwagger("v1"), iterations);
        var restored = Measure(() => cached.GetSwagger("v1"), iterations);
        _output.WriteLine($"CACHE_PROBE framework={System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}; paths={paths}; iterations={iterations}; filter_work={filterWork}; generation_ms={generated.Milliseconds:F2}; restore_ms={restored.Milliseconds:F2}; generation_bytes={generated.Bytes}; restore_bytes={restored.Bytes}");
        Assert.Equal(paths, cached.GetSwagger("v1").Paths.Count);
    }

    [Theory, Trait("Category", "PerformanceProbe")]
    [InlineData(50, 40, 0)]
    [InlineData(500, 20, 0)]
    [InlineData(2000, 10, 0)]
    [InlineData(500, 20, 50000000)]
    public void Compare_json_and_graph_restoration_on_identical_documents(int paths, int iterations, int filterWork)
    {
        using var services = CreateProbeServices(paths, filterWork);
        var generator = services.GetRequiredService<SwaggerGenerator>();
        var snapshot = CachingSwaggerProvider.Serialize(generator.GetSwagger("v1"));
        var json = new SwaggerDocumentCache(new SwaggerCachingOptions { RestorationMode = SwaggerCacheRestorationMode.Json }, () => DateTimeOffset.UtcNow);
        var graph = new SwaggerDocumentCache(new SwaggerCachingOptions { RestorationMode = SwaggerCacheRestorationMode.ObjectGraph }, () => DateTimeOffset.UtcNow);
        Microsoft.OpenApi.Models.OpenApiDocument Restore(SwaggerDocumentCache cache) => cache.GetAsync("v1", null, null, 0, () => Task.FromResult(snapshot)).GetAwaiter().GetResult();
        for (var i = 0; i < 3; i++) { generator.GetSwagger("v1"); Restore(json); Restore(graph); }
        Assert.True(OpenApiGraphCloner.TryClone(LosslessOpenApiJson.ReadDocument(snapshot), out _));
        Assert.Equal(CachingSwaggerProvider.Serialize(Restore(json)), CachingSwaggerProvider.Serialize(Restore(graph)));
        var generated = Measure(() => generator.GetSwagger("v1"), iterations);
        var parsed = Measure(() => Restore(json), iterations);
        var cloned = Measure(() => Restore(graph), iterations);
        _output.WriteLine($"GRAPH_PROBE framework={System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}; paths={paths}; iterations={iterations}; filter_work={filterWork}; generation_ms={generated.Milliseconds:F2}; json_ms={parsed.Milliseconds:F2}; graph_ms={cloned.Milliseconds:F2}; generation_bytes={generated.Bytes}; json_bytes={parsed.Bytes}; graph_bytes={cloned.Bytes}; json_utf8_bytes={System.Text.Encoding.UTF8.GetByteCount(snapshot)}");
    }

    private static ServiceProvider CreateProbeServices(int paths, int filterWork)
    {
        var descriptions = Enumerable.Range(0, paths).Select(index =>
        {
            var description = new ApiDescription
            {
                HttpMethod = "GET", RelativePath = "probe/" + index,
                ActionDescriptor = new ControllerActionDescriptor
                {
                    RouteValues = new Dictionary<string, string> { ["controller"] = "Probe" },
                    ControllerName = "Probe", ActionName = nameof(ProbeController.Get),
                    ControllerTypeInfo = typeof(ProbeController).GetTypeInfo(),
                    MethodInfo = typeof(ProbeController).GetMethod(nameof(ProbeController.Get))
                }
            };
            description.SupportedResponseTypes.Add(new ApiResponseType { StatusCode = 200, Type = typeof(ProbeModel) });
            return description;
        }).ToArray();
        var explorer = new MutableDescriptions { Groups = new[] { new ApiDescriptionGroup("probe", descriptions) } };
        return CacheTests.CreateServices(new GenerationCounter(), explorer,
            options => options.DocumentFilter<CostFilter>(filterWork));
    }

    private static (double Milliseconds, long Bytes) Measure(Action action, int iterations)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        var timer = Stopwatch.StartNew();
        for (var i = 0; i < iterations; i++) action();
        timer.Stop();
        return (timer.Elapsed.TotalMilliseconds, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [NonController]
    public class ProbeController { public ProbeModel Get() => new(); }
    public sealed class CostFilter : IDocumentFilter
    {
        private readonly int _work;
        public CostFilter(int work) => _work = work;
        public void Apply(Microsoft.OpenApi.Models.OpenApiDocument document, DocumentFilterContext context)
        {
            // 可复现的纯 CPU 过滤器成本，不引入网络、睡眠或生产环境假设。
            ulong value = 17;
            for (var i = 0; i < _work; i++) value = unchecked(value * 6364136223846793005UL + (uint)i);
            document.Info.Description = value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
    }
    public class ProbeModel { public int Id { get; set; } public string Name { get; set; } public string[] Tags { get; set; } }
}
