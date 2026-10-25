using System;

namespace Bing.Swashbuckle.Examples;

/// <summary>配置 Swagger 示例输出。</summary>
public sealed class SwaggerExamplesOptions
{
    /// <summary>获取或设置示例写入模式，默认写入多个示例。</summary>
    public SwaggerExamplesMode Mode { get; set; } = SwaggerExamplesMode.Multiple;

    internal SwaggerExamplesOptions CloneAndValidate()
    {
        if (!Enum.IsDefined(typeof(SwaggerExamplesMode), Mode))
        {
            throw new ArgumentOutOfRangeException(nameof(Mode), Mode, "Unsupported Swagger examples mode.");
        }

        return new SwaggerExamplesOptions { Mode = Mode };
    }
}
