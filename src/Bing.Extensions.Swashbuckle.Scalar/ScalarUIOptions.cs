namespace Bing.Swashbuckle.Scalar;

/// <summary>Scalar 页面显示选项。留空时沿用官方默认配置。</summary>
public sealed class ScalarUIOptions
{
    /// <summary>官方主题名称，例如 purple。</summary>
    public string Theme { get; set; }

    /// <summary>隐藏搜索入口。</summary>
    public bool HideSearch { get; set; }

    /// <summary>隐藏调试按钮。业务接口访问仍由宿主授权控制。</summary>
    public bool HideTestRequestButton { get; set; }
}
