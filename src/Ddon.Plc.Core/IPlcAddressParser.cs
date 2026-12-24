namespace Ddon.Plc.Core;

/// <summary>协议无关的已解析 PLC 点位地址。</summary>
/// <param name="Area">PLC 区域名（由具体协议定义，如西门子的 DB6010）。</param>
/// <param name="ByteOffset">区域内的起始字节偏移。</param>
/// <param name="BitIndex">位号（仅位点位有效，非位点位为 0）。</param>
/// <param name="IsBit">是否为位点位。</param>
public sealed record PlcAddress(string Area, int ByteOffset, int BitIndex, bool IsBit);

/// <summary>
/// PLC 地址解析器：由具体协议的传输实现提供，负责把协议地址文本解析为协议无关的 <see cref="PlcAddress"/>，
/// 并执行协议相关的地址校验（地址语法、区域号、位号范围、地址类型与属性类型的匹配等）。
/// </summary>
public interface IPlcAddressParser
{
    /// <summary>解析指定地址，并按属性类型与字节长度做协议相关校验。</summary>
    /// <param name="address">实际协议地址文本。</param>
    /// <param name="valueType">点位属性对应的 .NET 类型。</param>
    /// <param name="length">点位占用的字节长度。</param>
    /// <returns>协议无关的解析结果。</returns>
    PlcAddress Parse(string address, Type valueType, int length);
}
