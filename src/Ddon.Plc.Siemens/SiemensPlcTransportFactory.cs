using Ddon.Plc.Core.Transport;

namespace Ddon.Plc.Siemens;

/// <summary>西门子 PLC 传输层工厂：按开关创建模拟传输层或真实 S7 传输层。</summary>
public sealed class SiemensPlcTransportFactory
{
    /// <summary>根据西门子连接参数与模拟开关创建传输层。</summary>
    /// <param name="options">西门子 PLC 连接参数。</param>
    /// <param name="simulation">是否创建模拟传输层。</param>
    public IPlcTransport Create(SiemensPlcOptions options, bool simulation)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (simulation)
            return new SimulatedPlcTransport(new SiemensAddressParser());

        return new SiemensPlcTransport(options);
    }
}
