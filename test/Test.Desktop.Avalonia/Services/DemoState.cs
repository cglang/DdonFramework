using Ddon.Desktop.Core.State;

namespace Test.Desktop.Avalonia.Services;

/// <summary>
/// 自动同步演示状态：普通自动属性即可，修改完成后调用 NotifyChanged 通知前端刷新。
/// </summary>
public class DemoState : BridgeState
{
    /// <summary>是否正在运行</summary>
    public bool Running { get; set; }

    /// <summary>当前速度</summary>
    public double Speed { get; set; }

    /// <summary>后台定时累计的计数值</summary>
    public int Counter { get; set; }

    /// <summary>状态说明文本</summary>
    public string Message { get; set; } = "未启动";
}
