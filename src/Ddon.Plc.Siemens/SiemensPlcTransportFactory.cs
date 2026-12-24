using Ddon.Plc.Core.Configuration;
using Ddon.Plc.Core.Transport;

namespace Ddon.Plc.Siemens;

/// <summary>西门子 PLC 传输层工厂：按开关创建模拟传输层或真实 S7 传输层。</summary>
public sealed class SiemensPlcTransportFactory : IPlcTransportFactory
{
    public IPlcTransport Create(PlcEndpointConfig endpoint, bool simulation)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        if (simulation)
            return new SimulatedPlcTransport(new SiemensAddressParser());

        return new SiemensPlcTransport(new SiemensPlcOptions
        {
            Ip = endpoint.Ip,
            Port = endpoint.Port,
            Rack = endpoint.Rack,
            Slot = endpoint.Slot,
            CpuType = endpoint.CpuType,
            ReadTimeoutMs = endpoint.ReadTimeoutMs,
            WriteTimeoutMs = endpoint.WriteTimeoutMs,
        });
    }
}
