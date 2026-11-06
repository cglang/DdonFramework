using System;
using System.Threading;
using System.Threading.Tasks;
using Ddon.VitrinPLC.Abstractions;
using Ddon.VitrinPLC.AddressParsers;
using Ddon.VitrinPLC.Models;

namespace Ddon.VitrinPLC.Clients.Mitsubishi;

public sealed class McProtocolClient : IPlcClient
{
    private const int MaxWords = 900;

    private readonly McProtocol _protocol;

    public string Name { get; }

    public bool IsConnected => _protocol.Connected;
    public IPlcAddressParser Parser { get; } = new MitsubishiAddressParser();
    public IPlcReadPlanner Planner { get; } = new BlockReadPlanner(align: 2, maxBlockLength: MaxWords * 2);

    public McProtocolClient(string name, string host, int port, McProtocolFrame frame)
    {
        Name = name;
        _protocol = new McProtocol(host, port, frame);
    }

    public async Task ConnectAsync(CancellationToken ct = default)
    {
        await _protocol.OpenAsync(ct);
    }

    public Task DisconnectAsync(CancellationToken ct = default)
    {
        _protocol.Close();
        return Task.CompletedTask;
    }

    public async Task<byte[]> ReadBytesAsync(string area, int start, int length, CancellationToken ct = default)
    {
        var deviceType = McProtocolBase.GetDeviceType(area);
        var isBit = McProtocolBase.IsBitDevice(deviceType);

        if (isBit)
        {
            var deviceAddress = start * 8;
            var devicePoints = length * 8;
            return await _protocol.ReadDeviceBlock(deviceType, deviceAddress, devicePoints);
        }

        var wordAddress = start / 2;
        var wordCount = length / 2;

        if (wordCount <= MaxWords)
            return await _protocol.ReadDeviceBlock(deviceType, wordAddress, wordCount);

        var result = new byte[wordCount * 2];
        var offset = 0;
        while (wordCount > 0)
        {
            var chunk = Math.Min(wordCount, MaxWords);
            var chunkData = await _protocol.ReadDeviceBlock(deviceType, wordAddress, chunk);
            Buffer.BlockCopy(chunkData, 0, result, offset, chunkData.Length);
            wordAddress += chunk;
            wordCount -= chunk;
            offset += chunkData.Length;
        }
        return result;
    }

    public async Task WriteBytesAsync(ParsedAddress address, byte[] data, CancellationToken ct = default)
    {
        var deviceType = McProtocolBase.GetDeviceType(address.Area);

        var devicePoints = data.Length / 2;
        var deviceAddress = address.ByteOffset / 2;

        await _protocol.WriteDeviceBlock(deviceType, deviceAddress, devicePoints, data);
    }

    public Task WriteBytesAsync(string address, byte[] data, CancellationToken ct = default) =>
        WriteBytesAsync(Parser.Parse(address, PlcDataType.Int16), data, ct);

    public void Dispose()
    {
        _protocol.Dispose();
    }
}