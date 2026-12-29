namespace Ddon.Desktop.Core.State;

/// <summary>
/// 自动同步状态基类：推荐通过 <see cref="Mutate"/> 在一把锁内修改一批属性并自动通知同步；
/// 状态对象的普通属性修改后也可手动调用 <see cref="NotifyChanged"/>。
/// </summary>
public abstract class BridgeState
{
    private readonly object _gate = new();

    /// <summary>状态变化通知事件，由状态同步管理器订阅</summary>
    internal event Action? Changed;

    /// <summary>
    /// 在一把锁内修改状态属性，修改完成后自动触发同步通知。
    /// </summary>
    public void Mutate(Action action)
    {
        if (action is null)
            throw new ArgumentNullException(nameof(action));

        lock (_gate)
            action();

        Changed?.Invoke();
    }

    /// <summary>
    /// 手动通知框架当前状态已更新；通过 <see cref="Mutate"/> 修改时无需再手动调用。
    /// </summary>
    public void NotifyChanged() => Changed?.Invoke();

    /// <summary>
    /// 在状态锁内读取或序列化，确保拿到的是完整一致的快照。
    /// </summary>
    internal T Read<T>(Func<T> reader)
    {
        lock (_gate)
            return reader();
    }
}
