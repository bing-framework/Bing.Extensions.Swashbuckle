namespace Bing.Swashbuckle;

/// <summary>使当前应用的文档快照失效；正在处理的请求仍可完成，但结果不重新入缓存。</summary>
public interface ISwaggerDocumentCache
{
    /// <summary>清除当前应用的所有文档快照。</summary>
    void Clear();

    /// <summary>清除指定文档名的所有 Host、BasePath 和版本快照。</summary>
    void Invalidate(string documentName);
}
