using Ddon.Plc.Core.Configuration;

namespace Ddon.Plc.Core.Transport;

/// <summary>PLC 传输层工厂：根据端点配置与模拟开关创建对应协议的传输实现。</summary>
public interface IPlcTransportFactory
{
    /// <summary>创建传输层实例。</summary>
    /// <param name="endpoint">端点连接配置。</param>
    /// <param name="simulation">是否使用模拟传输层。</param>
    IPlcTransport Create(PlcEndpointConfig endpoint, bool simulation);
}
