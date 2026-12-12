using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.OpenApi.Models;
using Microsoft.OpenApi.Writers;
using Swashbuckle.AspNetCore.Swagger;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Bing.Swashbuckle.Internals;

/// <summary>同步和异步 Swagger Provider 共用应用级 OpenAPI 3 快照缓存。</summary>
internal sealed class CachingSwaggerProvider : ISwaggerProvider, IAsyncSwaggerProvider
{
    private readonly SwaggerGenerator _generator;
    private readonly IApiDescriptionGroupCollectionProvider _descriptions;
    private readonly SwaggerDocumentCache _cache;
    private readonly SwaggerDocumentSnapshotAccessor _snapshots;

    public CachingSwaggerProvider(SwaggerGenerator generator, IApiDescriptionGroupCollectionProvider descriptions, SwaggerDocumentCache cache,
        SwaggerDocumentSnapshotAccessor snapshots)
    { _generator = generator; _descriptions = descriptions; _cache = cache; _snapshots = snapshots; }

    public OpenApiDocument GetSwagger(string documentName, string host = null, string basePath = null) =>
        _snapshots.Current != null ? _generator.GetSwagger(documentName, host, basePath) :
        _cache.GetAsync(documentName, host, basePath, _descriptions.ApiDescriptionGroups.Version,
            () => Task.FromResult(Serialize(_generator.GetSwagger(documentName, host, basePath))))
        .GetAwaiter().GetResult();

    public Task<OpenApiDocument> GetSwaggerAsync(string documentName, string host = null, string basePath = null) =>
        _snapshots.Current != null ? _generator.GetSwaggerAsync(documentName, host, basePath) :
        _cache.GetAsync(documentName, host, basePath, _descriptions.ApiDescriptionGroups.Version, async () =>
            Serialize(await _generator.GetSwaggerAsync(documentName, host, basePath).ConfigureAwait(false)));

    internal static string Serialize(OpenApiDocument document)
    {
        using var text = new StringWriter(CultureInfo.InvariantCulture);
        document.SerializeAsV3(new OpenApiJsonWriter(text));
        return text.ToString();
    }
}
