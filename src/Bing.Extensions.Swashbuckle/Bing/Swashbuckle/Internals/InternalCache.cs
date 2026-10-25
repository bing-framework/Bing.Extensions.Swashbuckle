using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

namespace Bing.Swashbuckle.Internals;

/// <summary>
/// 内部缓存
/// </summary>
internal static class InternalCache
{
    /// <summary>
    /// 枚举字典
    /// </summary>
    public static ConcurrentDictionary<Type, Lazy<IReadOnlyList<(object Value, string Name, string Description)>>> EnumDict;

    /// <summary>
    /// 静态构造函数
    /// </summary>
    static InternalCache()
    {
        EnumDict = new ConcurrentDictionary<Type, Lazy<IReadOnlyList<(object Value, string Name, string Description)>>>();
    }
}
