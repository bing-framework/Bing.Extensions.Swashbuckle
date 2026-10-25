using System.Diagnostics;
using System.Reflection;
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

    [Fact, Trait("Category", "PerformanceProbe")]
    public void Compare_generation_and_snapshot_restoration_at_fixed_size()
    {
        const int paths = 50, iterations = 40;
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
        using var services = CacheTests.CreateServices(new GenerationCounter(), explorer);
        var generator = services.GetRequiredService<SwaggerGenerator>();
        var cached = services.GetRequiredService<ISwaggerProvider>();
        for (var i = 0; i < 3; i++) { generator.GetSwagger("v1"); cached.GetSwagger("v1"); }
        var generated = Measure(() => generator.GetSwagger("v1"), iterations);
        var restored = Measure(() => cached.GetSwagger("v1"), iterations);
        _output.WriteLine($"CACHE_PROBE framework={System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}; paths={paths}; iterations={iterations}; generation_ms={generated.Milliseconds:F2}; restore_ms={restored.Milliseconds:F2}; generation_bytes={generated.Bytes}; restore_bytes={restored.Bytes}");
        Assert.Equal(paths, cached.GetSwagger("v1").Paths.Count);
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
    public class ProbeModel { public int Id { get; set; } public string Name { get; set; } public string[] Tags { get; set; } }
}
