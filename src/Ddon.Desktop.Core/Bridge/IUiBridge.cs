using Ddon.Desktop.Core.Annotations;

namespace Ddon.Desktop.Core.Bridge;

public interface IUiBridge
{
    /// <summary>按事件模型的类型名（或 [BridgeEvent(Name)]）推送事件。</summary>
    Task PublishAsync<T>(T eventData) where T : class;

    /// <summary>按显式事件名推送事件（无需定义事件模型）。</summary>
    Task PublishAsync(string eventName, object? data = null);

    /// <summary>订阅「前端 → 原生端」事件。</summary>
    void On<T>(string eventName, Action<T> handler);

    /// <summary>取消事件名下的全部订阅。</summary>
    void Off(string eventName);
}
