namespace OpenCodex.Core.Services.MultiAgent;

public sealed partial class NativeClientSessionStore
{
    // index 内处理身份/引用/磁盘一致性；缓存发布与 session/child permit 等待均在释放后执行。
    /// <summary>
    /// 获取单个 index 锁范围；发布入口显式在排空发布列表后释放，不能持锁发布缓存。
    /// </summary>
    private async ValueTask<IndexScope> AcquireIndexScopeAsync(CancellationToken ct = default)
    {
        await _indexGate.WaitAsync(ct);
        return new IndexScope(_indexGate);
    }

    /// <summary>
    /// 同步释放路径保持原阻塞等待，不引入取消或异步调度。
    /// </summary>
    private IndexScope AcquireIndexScope()
    {
        _indexGate.Wait();
        return new IndexScope(_indexGate);
    }

    /// <summary>
    /// 定时 sweep 不等待正在使用的 index，未获得时不产生可释放租约。
    /// </summary>
    private IndexScope? TryAcquireIndexScope() => _indexGate.Wait(0) ? new IndexScope(_indexGate) : null;

    /// <summary>
    /// 只释放当前已获取的信号量，不关闭 store 或改变 session/group 生命周期。
    /// </summary>
    private readonly struct IndexScope(SemaphoreSlim gate) : IDisposable
    {
        public void Dispose() => gate.Release();
    }
}
