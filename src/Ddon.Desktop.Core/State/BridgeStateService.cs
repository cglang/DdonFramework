using Ddon.Desktop.Core.Annotations;

namespace Ddon.Desktop.Core.State;

/// <summary>
/// 框架内部桥接服务：向前端提供状态快照拉取入口，由前端状态 SDK 自动调用。
/// </summary>
[BridgeService(Name = "__state")]
public class BridgeStateService
{
    private readonly BridgeStateManager _manager;

    /// <summary>
    /// 创建状态桥接服务。
    /// </summary>
    public BridgeStateService(BridgeStateManager manager)
    {
        _manager = manager;
    }

    /// <summary>
    /// 按状态名称获取当前完整快照与版本号；页面初始化时由前端 SDK 自动调用。
    /// </summary>
    [BridgeMethod(Name = "get")]
    public BridgeStateSnapshot? Get(string name) => _manager.GetSnapshot(name);
}
