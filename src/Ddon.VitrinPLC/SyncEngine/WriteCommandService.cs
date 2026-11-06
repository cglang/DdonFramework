using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Ddon.VitrinPLC.Abstractions;
using Ddon.VitrinPLC.Models;

namespace Ddon.VitrinPLC.SyncEngine
{
    /// <summary>
    /// 写命令服务。
    /// 执行原则：直接写 PLC，不修改本地镜像，返回结果注明"需扫描确认"。
    /// </summary>
    public sealed class WriteCommandService : IWriteCommandService
    {
        private readonly IPlcClient _client;
        private readonly EndianFormat _endian;
        private readonly ILogger<WriteCommandService> _logger;

        public WriteCommandService(
            IPlcClient client,
            EndianFormat endian,
            ILogger<WriteCommandService> logger)
        {
            _client = client;
            _endian = endian;
            _logger = logger;
        }

        public async Task<WriteResult> ExecuteAsync<T>(CompiledTag tag, T value, CancellationToken ct = default)
        {
            try
            {
                var addr = tag.Address;
                var bytes = PlcCodec.Encode(value, tag.Type, _endian, addr.ByteOffset, addr.BitIndex, tag.StringLength);

                _logger.LogDebug("写入 PLC: {Tag}={Value} @ {Address} ({Bytes} bytes)",
                    tag.Name, value, addr.Original, bytes.Length);

                await _client.WriteBytesAsync(addr, bytes, ct);

                _logger.LogInformation("写入成功: {Tag}={Value} (等待扫描确认)", tag.Name, value);
                return WriteResult.Ok(tag.Name, value);
            }
            catch (OperationCanceledException)
            {
                return WriteResult.Fail(tag.Name, "操作已取消");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "写入失败: {Tag}", tag.Name);
                return WriteResult.Fail(tag.Name, ex.Message, ex);
            }
        }
    }
}
