using System.Collections.Generic;
using System.Globalization;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Bing.Swashbuckle.Filters.Operations;

/// <summary>按当前操作的版本写入弃用、退役与迁移信息。</summary>
internal sealed class ApiVersionDeprecationOperationFilter : IOperationFilter
{
    private readonly Dictionary<string, string> _successors;

    public ApiVersionDeprecationOperationFilter(Dictionary<string, string> successors) => _successors = successors;

    /// <inheritdoc />
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
#if NET10_0_OR_GREATER
        operation.Deprecated |= context.ApiDescription.IsDeprecated;
        var version = context.ApiDescription.ApiVersion;
        var policy = context.ApiDescription.SunsetPolicy;
        if (policy?.Date is { } date)
            operation.Extensions["x-sunset"] = new OpenApiString(date.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));
        if (policy?.HasLinks == true)
        {
            var links = new OpenApiArray();
            foreach (var link in policy.Links)
            {
                var item = new OpenApiObject
                {
                    ["rel"] = new OpenApiString(link.RelationType.ToString()),
                    ["href"] = new OpenApiString(link.LinkTarget.OriginalString)
                };
                if (link.Title.HasValue) item["title"] = new OpenApiString(link.Title.ToString());
                links.Add(item);
            }
            operation.Extensions["x-version-links"] = links;
        }
#else
        operation.Deprecated |= context.ApiDescription.IsDeprecated();
        var version = context.ApiDescription.GetApiVersion();
#endif
        if (version != null && _successors.TryGetValue(version.ToString(), out var successor) && !string.IsNullOrWhiteSpace(successor))
            operation.Extensions["x-successor-version"] = new OpenApiString(successor);
    }
}
