using System;
using System.Linq;

namespace Bing.Swashbuckle.Internals;

/// <summary>记录生成器首次读取的设置，识别 UseSwaggerEx 中已经过晚的修改。</summary>
internal sealed class SwaggerGenerationSettings
{
    private readonly Delegate _configure;
    private readonly Delegate _wrapper;
    private readonly Type _group;
    private readonly bool _versioned;
    private readonly string _enumPrefix;
    private readonly string _enumFormat;
    private readonly (string Version, string Description)[] _versions;

    public SwaggerGenerationSettings(SwaggerExOptions options)
    {
        _configure = options.AddSwaggerGenAction;
        _wrapper = options.GlobalResponseWrapperAction;
        _group = options.ApiGroupType;
        _versioned = options.EnableApiVersion;
        _enumPrefix = options.EnumPrefix;
        _enumFormat = options.EnumItemFormat;
        _versions = Versions(options);
    }

    public bool Matches(SwaggerExOptions options) => Equals(_configure, options.AddSwaggerGenAction)
        && Equals(_wrapper, options.GlobalResponseWrapperAction) && _group == options.ApiGroupType
        && _versioned == options.EnableApiVersion && _enumPrefix == options.EnumPrefix
        && _enumFormat == options.EnumItemFormat && _versions.SequenceEqual(Versions(options));

    private static (string, string)[] Versions(SwaggerExOptions options) => options.ApiVersions?
        .Select(version => (version.Version, version.Description)).ToArray() ?? Array.Empty<(string, string)>();
}
