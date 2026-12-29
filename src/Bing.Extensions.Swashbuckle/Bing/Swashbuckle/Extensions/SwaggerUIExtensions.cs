using System.Linq;
using System.Reflection;
using Bing.Swashbuckle.Internals;
using Microsoft.AspNetCore.Builder;
using Swashbuckle.AspNetCore.SwaggerUI;

// ReSharper disable once CheckNamespace
namespace Bing.Swashbuckle;

/// <summary>
/// SwaggerUI 扩展
/// </summary>
// ReSharper disable once InconsistentNaming
public static class SwaggerUIExtensions
{
    /// <summary>
    /// 使用宿主脚本预注册的函数，禁用回调/插件字符串求值。
    /// 通过 InjectJavascript 加载脚本并设置 window.BingSwaggerCallbackRegistry；ContentSecurityPolicy 可启用完整的受控页面策略。
    /// </summary>
    public static void UseRegisteredCallbacks(this SwaggerUIOptions options, string requestInterceptor = null,
        string responseInterceptor = null, string onComplete = null, params string[] plugins)
    {
        if (options == null) throw new System.ArgumentNullException(nameof(options));
        options.ConfigObject.AdditionalItems["bing_registered_callbacks"] = System.Text.Json.JsonSerializer.Serialize(new
        {
            requestInterceptor, responseInterceptor, onComplete, plugins = plugins ?? System.Array.Empty<string>()
        });
    }

    #region UseDefaultUI(使用默认的UI)

    /// <summary>
    /// 使用默认的UI
    /// </summary>
    /// <param name="options">SwaggerUI配置</param>
    // ReSharper disable once InconsistentNaming
    public static void UseDefaultSwaggerUI(this SwaggerUIOptions options)
    {
        options.DefaultModelExpandDepth(2);// 接口列表折叠配置
        options.DefaultModelRendering(ModelRendering.Example);// 控制首次呈现API时模型的显示方式（模型|示例）。
        options.DefaultModelsExpandDepth(-1);// 隐藏model
        options.DisplayOperationId();// 显示控制器接口方法名
        options.DisplayRequestDuration();// 显示请求持续时间（以毫秒为单位）
        options.DocExpansion(DocExpansion.None);// 文档显示方式：显示控制器
        options.EnableDeepLinking();// 启用深层连接，用于指定Url自动跳转到相应标签
        options.EnableFilter();// 启用过滤文本框
                               //options.MaxDisplayedTags(1);// 控制显示的最大接口数量。
        options.ShowExtensions();// 显示扩展信息
        options.ShowCommonExtensions();// 显示扩展信息（正则表达式、最小值长度、最大值长度、最小值、最大值）
        options.EnableValidator();// 启用swagger-ui内置的验证器
                                  //options.SupportedSubmitMethods();// 用于控制支持HTTP的提交方法
                                  //options.EnableTryItOutByDefault();// 默认应用 TryItOut 操作
    }

    #endregion

    #region UseCustomIndex(使用自定义首页)

    /// <summary>
    /// 使用自定义首页
    /// </summary>
    /// <param name="options">SwaggerUI选项</param>
    public static void UseCustomSwaggerIndex(this SwaggerUIOptions options)
    {
        var currentAssembly = typeof(SwaggerExOptions).GetTypeInfo().Assembly;
        options.IndexStream = () => currentAssembly.GetManifestResourceStream($"Bing.Swashbuckle.Resources.index.html");
    }

    #endregion

    #region UseTokenStorage(使用令牌存储)

    /// <summary>
    /// 使用令牌存储。解决刷新页面导致令牌丢失问题，前提必须使用 <see cref="UseCustomSwaggerIndex"/> 方法
    /// </summary>
    /// <param name="options">SwaggerUI选项</param>
    /// <param name="securityDefinition">授权定义。对应于 AddSecurityDefinition 中的 name</param>
    /// <param name="cacheType">缓存类型</param>
    public static void UseTokenStorage(this SwaggerUIOptions options, string securityDefinition, WebCacheType cacheType = WebCacheType.Session)
    {
        UseTokenStorage(options, settings => { settings.SecurityDefinitions.Add(securityDefinition); settings.CacheType = cacheType; });
    }

    /// <summary>配置多方案授权存储；默认按 UI 路径和文档地址隔离，旧记录不自动恢复。</summary>
    public static void UseTokenStorage(this SwaggerUIOptions options, System.Action<SwaggerTokenStorageOptions> configure)
    {
        if (configure == null) throw new System.ArgumentNullException(nameof(configure));
        var settings = new SwaggerTokenStorageOptions();
        configure(settings);
        if (settings.SecurityDefinitions.Count == 0 || settings.SecurityDefinitions.Any(string.IsNullOrWhiteSpace))
            throw new System.ArgumentException("At least one non-empty security definition is required.", nameof(configure));
        if (!System.Enum.IsDefined(typeof(WebCacheType), settings.CacheType)) throw new System.ArgumentOutOfRangeException(nameof(configure));
        options.ConfigObject.AdditionalItems["token_storage_cache_type"] = settings.CacheType.ToString();
        options.ConfigObject.AdditionalItems["token_storage_security_definitions"] =
            System.Text.Json.JsonSerializer.Serialize(settings.SecurityDefinitions.Distinct(System.StringComparer.Ordinal).ToArray());
        options.ConfigObject.AdditionalItems["token_storage_share_documents"] = settings.ShareBetweenDocuments;
        options.ConfigObject.AdditionalItems.Remove("token_storage_security_definition");
        options.ConfigObject.PersistAuthorization = false;
    }

    #endregion

    #region UseInternalResources(使用内部资源)

    /// <summary>
    /// 使用内部资源。
    /// </summary>
    /// <param name="options">SwaggerUI选项</param>
    public static void UseInternalResources(this SwaggerUIOptions options)
    {
        options.InjectJavascript("resources?name=jquery-3.7.1.min.js");
        options.InjectJavascript("resources?name=jquery.initialize.min.js");
        //options.InjectJavascript("/swagger/resources?name=export.js");
        options.InjectStylesheet("resources?name=swagger-common.css");
    }

    #endregion

    #region UseTranslate(使用翻译)

    /// <summary>
    /// 使用翻译。
    /// </summary>
    /// <param name="options">SwaggerUI选项</param>
    /// <param name="language">语言</param>
    public static void UseTranslate(this SwaggerUIOptions options, string language = "zh-cn")
    {
        options.InjectJavascript($"resources/getLanguage?name={language}");
        options.InjectJavascript("resources?name=translate.js");
    }

    #endregion

    #region UseCdn(配置CDN)

    /// <summary>
    /// 当前目标框架默认使用的 Swagger UI 前端版本。
    /// </summary>
#if NET10_0
    private const string SwaggerUiVersion = "5.34.1";
#elif NET8_0_OR_GREATER
    private const string SwaggerUiVersion = "5.33.3";
#else
    private const string SwaggerUiVersion = "5.22.0";
#endif

    /// <summary>
    /// 设置 Swagger UI 样式、脚本和预设脚本的 CDN 地址。
    /// </summary>
    /// <param name="options">SwaggerUI选项</param>
    /// <param name="cdnDomain">CDN域名</param>
    /// <param name="version">Swagger UI 前端版本，省略时由运行时加载的扩展程序集选择。</param>
    public static void UseCdn(this SwaggerUIOptions options, string cdnDomain = "https://unpkg.com", string version = null)
    {
        version ??= SwaggerUiVersion;
        var baseUrl = $"{cdnDomain.TrimEnd('/')}/swagger-ui-dist@{version}";
        options.StylesPath = $"{baseUrl}/swagger-ui.css";
        options.ScriptBundlePath = $"{baseUrl}/swagger-ui-bundle.js";
        options.ScriptPresetsPath = $"{baseUrl}/swagger-ui-standalone-preset.js";
    }

    #endregion

    /// <summary>
    /// 添加信息
    /// </summary>
    /// <param name="options">SwaggerUI选项配置</param>
    /// <param name="name">名称</param>
    /// <param name="url">地址</param>
    internal static void AddInfo(this SwaggerUIOptions options, string name, string url)
    {
        if (options.ExistsApiVersion(name, url))
            return;
        options.SwaggerEndpoint(url, name);
    }

    /// <summary>
    /// 是否存在Api版本
    /// </summary>
    /// <param name="options">SwaggerUI选项</param>
    /// <param name="name">名称</param>
    /// <param name="url">地址</param>
    internal static bool ExistsApiVersion(this SwaggerUIOptions options, string name, string url)
    {
        if (options?.ConfigObject?.Urls == null)
            return false;
        return options.ConfigObject.Urls.Any(x => x.Name == name || x.Url == url);
    }
}
