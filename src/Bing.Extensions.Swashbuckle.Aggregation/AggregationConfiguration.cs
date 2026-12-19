namespace Bing.Swashbuckle.Aggregation;

internal sealed class AggregationConfiguration
{
    internal TimeSpan Timeout { get; }
    internal int MaxResponseBytes { get; }
    internal TimeSpan CacheDuration { get; }
    internal IReadOnlyDictionary<string, RemoteDocument> Services { get; }

    internal AggregationConfiguration(SwaggerAggregationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.Timeout <= TimeSpan.Zero || options.Timeout.TotalMilliseconds > uint.MaxValue - 1)
            throw new ArgumentException("Aggregation Timeout must be a finite positive CancellationTokenSource timeout.", nameof(options));
        if (options.MaxResponseBytes <= 0)
            throw new ArgumentException("Aggregation MaxResponseBytes must be positive.", nameof(options));
        if (options.CacheDuration < TimeSpan.Zero)
            throw new ArgumentException("Aggregation CacheDuration cannot be negative.", nameof(options));

        Timeout = options.Timeout;
        MaxResponseBytes = options.MaxResponseBytes;
        CacheDuration = options.CacheDuration;
        var services = new Dictionary<string, RemoteDocument>(StringComparer.Ordinal);
        foreach (var item in options.Services)
        {
            ValidateServiceId(item.Key);
            var uri = ValidateDocumentUri(item.Key, item.Value?.DocumentUri);

            var headers = item.Value!.Headers.ToArray();
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, uri);
                foreach (var header in headers) request.Headers.Add(header.Key, header.Value);
            }
            catch (Exception error) when (error is ArgumentException or FormatException or InvalidOperationException)
            {
                throw new ArgumentException($"Aggregation service '{item.Key}' has an invalid request header.", nameof(options));
            }
            services.Add(item.Key, new RemoteDocument(uri, headers));
        }
        Services = services;
    }

    internal static void ValidateServiceId(string id)
    {
        if (string.IsNullOrEmpty(id) || id.Length > 64 || id.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_')))
            throw new ArgumentException("Aggregation service IDs must contain 1-64 ASCII letters, digits, hyphens or underscores.", "options");
    }

    internal static Uri ValidateDocumentUri(string id, Uri? uri)
    {
        if (uri == null || !uri.IsAbsoluteUri || uri.Scheme is not ("http" or "https") ||
            uri.UserInfo.Length != 0 || uri.Fragment.Length != 0)
            throw new ArgumentException($"Aggregation service '{id}' requires an absolute HTTP(S) URI without user-info or fragment.", "options");
        return uri;
    }
}

internal sealed record RemoteDocument(Uri Uri, KeyValuePair<string, string>[] Headers);
