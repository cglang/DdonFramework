namespace Ddon.Desktop.Core.State;

/// <summary>
/// 自动同步状态基类：状态对象的普通属性修改完成后调用 <see cref="NotifyChanged"/>，
/// 框架即可把最新快照同步给前端。
/// </summary>
public abstract class BridgeState
{
    /// <summary>状态变化通知事件，由状态同步管理器订阅</summary>
    internal event Action? Changed;

    /// <summary>
    /// 通知框架当前状态已更新；在一批属性修改完成后调用一次即可。
    /// </summary>
    public void NotifyChanged() => Changed?.Invoke();
}
