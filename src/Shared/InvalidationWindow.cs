using System;
using System.Collections.Generic;

namespace Bing.Swashbuckle.Internal;

// 在缓存自身的锁内调用，版本检查与快照、在途任务失效保持原子性。
internal sealed class InvalidationWindow<TKey> where TKey : notnull
{
    private readonly Dictionary<TKey, long> _versions = new();
    private readonly Queue<TKey> _targets = new();

    internal bool TryAdvance(TKey target, long version, int capacity)
    {
        if (version <= 0) throw new ArgumentOutOfRangeException(nameof(version));
        if (_versions.TryGetValue(target, out var current))
        {
            if (version <= current) return false;
        }
        else
        {
            // 不为历史租户或 Host 无限保留版本。窗口外的重放最多触发一次额外失效。
            if (_targets.Count >= capacity) _versions.Remove(_targets.Dequeue());
            _targets.Enqueue(target);
        }
        _versions[target] = version;
        return true;
    }
}
