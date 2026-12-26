using Bing.Swashbuckle.Filters.Operations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Bing.Swashbuckle.Internals;

internal sealed class ConfigureSwaggerGenOptions : IConfigureOptions<SwaggerGenOptions>
{
    private readonly BuildContext _context;
    public ConfigureSwaggerGenOptions(BuildContext context) => _context = context;
    public void Configure(SwaggerGenOptions options)
    {
        if (_context.ExOptions.EnableApiVersion)
            options.OperationFilter<ApiVersionDeprecationOperationFilter>(_context.ExOptions.ApiVersionSuccessors);
        _context.ExOptions.InitSwaggerGenOptions(options);
        _context.Build(options);
        _context.GenerationSettings = new SwaggerGenerationSettings(_context.ExOptions);
    }
}
