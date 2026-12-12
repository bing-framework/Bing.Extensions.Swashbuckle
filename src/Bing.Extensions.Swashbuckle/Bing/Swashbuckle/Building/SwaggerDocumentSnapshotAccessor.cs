using System;
using System.Threading;

namespace Bing.Swashbuckle;

/// <summary>应用独立的当前构建快照访问器；可注入同步过滤器或其内部作用域中的示例 Provider。</summary>
public sealed class SwaggerDocumentSnapshotAccessor
{
    private readonly AsyncLocal<Frame> _current = new AsyncLocal<Frame>();

    /// <summary>仅在异步构建入口进入 Provider 期间存在；普通同步生成和准备阶段通常为空。</summary>
    public SwaggerDocumentSnapshot Current => _current.Value?.Snapshot;

    internal IDisposable Push(SwaggerDocumentSnapshot snapshot)
    {
        var previous = _current.Value;
        var frame = new Frame { Snapshot = snapshot };
        _current.Value = frame;
        return new Restore(this, frame, previous);
    }

    private sealed class Frame
    {
        public SwaggerDocumentSnapshot Snapshot;
    }

    private sealed class Restore : IDisposable
    {
        private readonly SwaggerDocumentSnapshotAccessor _owner;
        private readonly Frame _frame;
        private readonly Frame _previous;
        private bool _disposed;

        public Restore(SwaggerDocumentSnapshotAccessor owner, Frame frame, Frame previous)
        { _owner = owner; _frame = frame; _previous = previous; }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            // 同时清空由子任务捕获的 frame，构建完成后不继续暴露旧快照。
            _frame.Snapshot = null;
            _owner._current.Value = _previous;
        }
    }
}
