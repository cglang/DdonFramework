namespace Ddon.Desktop.Core.Bridge;

public interface IBridgeDispatcher
{
    Task<object?> DispatchAsync(string method, object? payload);

    /// <summary>
    /// 列出当前应用内所有可被前端调用的桥接服务与方法（自省能力）。
    /// </summary>
    IReadOnlyList<BridgeServiceDescriptor> Describe();
}
