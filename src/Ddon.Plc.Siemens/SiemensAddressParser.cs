using System.Text.RegularExpressions;
using Ddon.Plc.Core;

namespace Ddon.Plc.Siemens;

/// <summary>西门子 DB 地址解析器：解析 DBX/DBB/DBW/DBD 地址并执行西门子协议相关的地址校验。</summary>
public sealed class SiemensAddressParser : IPlcAddressParser
{
    /// <summary>匹配西门子 DB 地址，如 DB6010.DBD540、DB6010.DBW44、DB30.DBX1.1、DB6010.DBB100。</summary>
    private static readonly Regex AddressRegex = new(
        @"^DB(?<db>\d+)\.DB(?<kind>[XBWD])(?<offset>\d+)(?:\.(?<bit>\d+))?$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <inheritdoc />
    public PlcAddress Parse(string address, Type valueType, int length)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(address);
        ArgumentNullException.ThrowIfNull(valueType);

        var resolvedAddress = address.Trim();
        var match = AddressRegex.Match(resolvedAddress);
        if (!match.Success)
        {
            throw new InvalidOperationException(
                $"地址无效：'{resolvedAddress}'。" +
                "请使用西门子 DB 地址（如 DB6010.DBD540 / DB6010.DBW44 / DB30.DBX1.1 / DB6010.DBB100）。");
        }

        var db = int.Parse(match.Groups["db"].Value);
        if (db <= 0)
            throw new InvalidOperationException($"DB 块号必须大于 0：{resolvedAddress}");

        var kind = match.Groups["kind"].Value.ToUpperInvariant();
        var offset = int.Parse(match.Groups["offset"].Value);
        var hasBit = match.Groups["bit"].Success;
        var bitIndex = hasBit ? int.Parse(match.Groups["bit"].Value) : 0;
        var isBool = valueType == typeof(bool);

        if (kind == "X")
        {
            if (!isBool)
                throw new InvalidOperationException(
                    $"地址 {resolvedAddress} 为位地址，点位类型必须为 bool，当前类型为 {valueType.Name}。");
            if (!hasBit || bitIndex is < 0 or > 7)
                throw new InvalidOperationException($"位地址必须在 DBX 后指定 0~7 位号：{resolvedAddress}");
        }
        else
        {
            if (isBool)
                throw new InvalidOperationException(
                    $"bool 点位必须使用 DBX 位地址：{resolvedAddress}");
            if (hasBit)
                throw new InvalidOperationException($"仅 DBX 位地址允许指定位号：{resolvedAddress}");
            ValidateLength(kind, valueType, length, resolvedAddress);
        }

        return new PlcAddress($"DB{db}", offset, bitIndex, kind == "X");
    }

    /// <summary>校验地址类型（B/W/D）与点位类型的字节长度是否匹配。</summary>
    private static void ValidateLength(string kind, Type valueType, int length, string address)
    {
        // 字符串与 byte[] 的长度由属性 Length 决定，可放在任意非位地址上
        if (valueType == typeof(string) || valueType == typeof(byte[])) return;

        var expectedLength = kind switch
        {
            "B" => 1,
            "W" => 2,
            "D" => 4,
            _ => throw new InvalidOperationException($"不支持的地址类型：DB{kind}（{address}）。"),
        };

        if (expectedLength != length)
        {
            throw new InvalidOperationException(
                $"地址 {address} 的类型 DB{kind} 表示 {expectedLength} 字节，但点位类型 {valueType.Name} 需要 {length} 字节。");
        }
    }
}
