using System.Threading;
using System.Threading.Tasks;
using Ddon.VitrinPLC.Models;

namespace Ddon.VitrinPLC.Abstractions
{
    /// <summary>
    /// 可选能力：协议支持"按位写"时由 Client 按需实现。
    /// 实现后，Bool 点位写入不再走「读镜像旧字节 → 改位 → 整字节写回」，而是交给 PLC 侧保证原子性。
    /// 未实现的 Client 保持原有整字节写（RMW）行为，完全兼容。
    /// </summary>
    public interface IPlcBitWriter
    {
        Task WriteBitAsync(ParsedAddress address, bool value, CancellationToken ct = default);
    }
}
