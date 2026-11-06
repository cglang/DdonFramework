using System;
using System.Text.RegularExpressions;
using Ddon.VitrinPLC.Abstractions;
using Ddon.VitrinPLC.Models;

namespace Ddon.VitrinPLC.AddressParsers;

/// <summary>
/// 西门子地址解析器。当前仅支持 DB 块：DB{n}.DB[DWBX]{offset}[.{bit}]
/// </summary>
public sealed class SiemensAddressParser : IPlcAddressParser
{
    private static readonly Regex SiemensDbRegex = new(
        @"^DB(?<db>\d+)\.DB(?<dtype>[DWBX])(?<offset>\d+)(?:\.(?<bit>\d+))?$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public ParsedAddress Parse(string address, PlcDataType type)
    {
        if (string.IsNullOrWhiteSpace(address))
            throw new ArgumentException("Address cannot be null or empty.", nameof(address));

        address = address.Trim();

        var m = SiemensDbRegex.Match(address);
        if (!m.Success)
            throw new NotSupportedException(
                $"不支持的西门子地址格式: '{address}'。当前仅支持 DB 块地址（如 DB1.DBD0 / DB1.DBW4 / DB1.DBX10.5），M/I/Q/T/C 区域已移除。");

        int db = int.Parse(m.Groups["db"].Value);
        string dtype = m.Groups["dtype"].Value.ToUpperInvariant();
        int offset = int.Parse(m.Groups["offset"].Value);
        int bit = m.Groups["bit"].Success ? int.Parse(m.Groups["bit"].Value) : 0;

        if (db <= 0)
            throw new NotSupportedException($"DB 块号必须大于 0: '{address}'。");

        if (dtype == "X" && !m.Groups["bit"].Success)
            throw new NotSupportedException($"位地址缺少位号: '{address}'，正确写法如 DB1.DBX10.5。");

        if (bit is < 0 or > 7)
            throw new NotSupportedException($"位号必须在 0~7 之间: '{address}'。");

        return new ParsedAddress
        {
            Original = address,
            RegionKey = $"DB{db}",
            Area = $"DB{db}",
            ByteOffset = offset,
            BitIndex = bit,
            DataType = type,
            IsBit = dtype == "X"
        };
    }
}
