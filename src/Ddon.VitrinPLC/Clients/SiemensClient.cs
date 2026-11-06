using System;
using System.IO;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Ddon.VitrinPLC.Abstractions;
using Ddon.VitrinPLC.AddressParsers;
using Ddon.VitrinPLC.Models;
using S7.Net;

namespace Ddon.VitrinPLC.Clients
{
    /// <summary>
    /// 西门子 S7 协议客户端，基于 S7.Net 库实现。
    /// </summary>
    public sealed class SiemensClient : IPlcClient, IPlcBitWriter, IPlcFailureClassifier
    {
        private readonly SiemensOptions _options;
        private readonly ILogger<SiemensClient> _logger;
        private readonly SemaphoreSlim _semaphore = new(1, 1);

        private S7.Net.Plc _plc;

        public string Name => _options.Name;
        public bool IsConnected => _plc?.IsConnected ?? false;
        public IPlcAddressParser Parser { get; } = new SiemensAddressParser();
        public IPlcReadPlanner Planner { get; } = new BlockReadPlanner(maxBlockLength: 200);

        public SiemensClient(SiemensOptions options, ILogger<SiemensClient> logger)
        {
            _options = options;
            _logger = logger;
        }

        public async Task ConnectAsync(CancellationToken ct = default)
        {
            _plc = new S7.Net.Plc(_options.CpuType, _options.Ip, _options.Port, (short)_options.Rack, (short)_options.Slot)
            {
                ReadTimeout = _options.ReadTimeout,
                WriteTimeout = _options.WriteTimeout
            };

            if (!_plc.IsConnected)
                await _plc.OpenAsync(ct);

            _logger.LogInformation("西门子 PLC 已连接（读超时 {ReadTimeout}ms / 写超时 {WriteTimeout}ms）。",
                _options.ReadTimeout, _options.WriteTimeout);
        }

        public async Task DisconnectAsync(CancellationToken ct = default)
        {
            _plc?.Close();
            _logger.LogInformation("西门子 PLC 已断开。");
            await Task.CompletedTask;
        }

        public async Task<byte[]> ReadBytesAsync(string area, int start, int length, CancellationToken ct = default)
        {
            await _semaphore.WaitAsync(ct);
            try
            {
                _logger.LogTrace("读取: {Area} offset={Start} len={Length}", area, start, length);

                var dbNumber = ParseDbNumber(area);

                return await _plc.ReadBytesAsync(DataType.DataBlock, dbNumber, start, length, ct);
            }
            finally
            {
                _semaphore.Release();
            }
        }

        public async Task WriteBytesAsync(ParsedAddress address, byte[] data, CancellationToken ct = default)
        {
            await _semaphore.WaitAsync(ct);
            try
            {
                _logger.LogTrace("写入: {Address} ({Bytes} bytes)", address.Original, data.Length);

                var dbNum = ParseDbNumber(address.Area);

                await _plc.WriteBytesAsync(DataType.DataBlock, dbNum, address.ByteOffset, data);
            }
            finally
            {
                _semaphore.Release();
            }
        }

        public Task WriteBytesAsync(string address, byte[] data, CancellationToken ct = default) =>
            WriteBytesAsync(Parser.Parse(address, PlcDataType.Byte), data, ct);

        public async Task WriteBitAsync(ParsedAddress address, bool value, CancellationToken ct = default)
        {
            await _semaphore.WaitAsync(ct);
            try
            {
                _logger.LogTrace("写位: {Address} = {Value}", address.Original, value);

                var dbNum = ParseDbNumber(address.Area);

                await _plc.WriteBitAsync(DataType.DataBlock, dbNum, address.ByteOffset, address.BitIndex, value, ct);
            }
            finally
            {
                _semaphore.Release();
            }
        }

        public PlcFailureKind Classify(Exception exception) => exception switch
        {
            S7.Net.PlcException { ErrorCode: S7.Net.ErrorCode.ConnectionError or S7.Net.ErrorCode.IPAddressNotAvailable
                or S7.Net.ErrorCode.SendData or S7.Net.ErrorCode.ReadData or S7.Net.ErrorCode.WriteData }
                => PlcFailureKind.Connection,
            S7.Net.PlcException => PlcFailureKind.Configuration,
            IOException or SocketException or TimeoutException or ObjectDisposedException => PlcFailureKind.Connection,
            _ => PlcFailureKind.Unknown
        };

        private static int ParseDbNumber(string area)
        {
            area = area.Trim().ToUpperInvariant();
            if (area.StartsWith("DB") && int.TryParse(area[2..], out var db) && db > 0)
                return db;

            throw new NotSupportedException(
                $"当前仅支持西门子 DB 块，无法识别的区域: '{area}'（M/I/Q/T/C 已移除）。");
        }

        public void Dispose()
        {
            _plc?.Close();
            _semaphore.Dispose();
        }
    }

    public sealed class SiemensOptions
    {
        public string Name { get; set; } = "Siemens-Main";
        public string Ip { get; set; } = "192.168.1.10";
        public int Port { get; set; } = 102;
        public int Rack { get; set; } = 0;
        public int Slot { get; set; } = 1;
        public CpuType CpuType { get; set; } = CpuType.S71500;

        /// <summary>读超时（毫秒）。S7.Net 默认 10000ms 过长，掉线时会长时间阻塞扫描。</summary>
        public int ReadTimeout { get; set; } = 2000;

        /// <summary>写超时（毫秒）。</summary>
        public int WriteTimeout { get; set; } = 2000;
    }
}
