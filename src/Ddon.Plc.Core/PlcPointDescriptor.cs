using System.Reflection;
using System.Text;
using Ddon.Plc.Core.Attributes;

namespace Ddon.Plc.Core;

/// <summary>点位内部描述信息，由编译器解析 [PlcPoint] 特性后生成，供镜像读写与扫描使用。</summary>
internal sealed class PlcPointDescriptor
{
    /// <summary>对应的反射属性信息。</summary>
    public required PropertyInfo Property { get; init; }

    /// <summary>属性名称（点位名称）。</summary>
    public required string PropertyName { get; init; }

    /// <summary>属性 .NET 类型。</summary>
    public required Type PropertyType { get; init; }

    /// <summary>特性中标注的原始地址或配置名。</summary>
    public required string ConfigKey { get; init; }

    /// <summary>解析配置后得到的实际西门子地址。</summary>
    public required string ResolvedAddress { get; init; }

    /// <summary>PLC 区域名称，如 DB6010。</summary>
    public required string Area { get; init; }

    /// <summary>点位在区域内的字节偏移。</summary>
    public required int ByteOffset { get; init; }

    /// <summary>位号（0~7）；非位点位固定为 0。</summary>
    public required int BitIndex { get; init; }

    /// <summary>是否为位点位（DBX）。</summary>
    public required bool IsBit { get; init; }

    /// <summary>点位占用的字节长度。</summary>
    public required int Length { get; init; }

    /// <summary>字符串编码（仅 string 类型有效）。</summary>
    public required Encoding StringEncoding { get; init; }

    /// <summary>点位说明。</summary>
    public required string Description { get; init; }

    /// <summary>点位值变化事件处理方法列表（由 [PlcOnChanged] 编译得到）。</summary>
    public IReadOnlyList<PlcPointChangeHandlerDescriptor> ChangeHandlers { get; init; } = [];
}

/// <summary>点位值变化处理方法描述。</summary>
internal sealed class PlcPointChangeHandlerDescriptor
{
    public required string MethodName { get; init; }
    public required MethodInfo Method { get; init; }
    public required PlcChangeTrigger Trigger { get; init; }
    public required object? TargetValue { get; init; }
    public required PlcChangeHandlerSignature Signature { get; init; }
    /// <summary>是否允许在首次扫描时按触发条件派发。</summary>
    public required bool TriggerOnInitialScan { get; init; }
}

/// <summary>点位值变化处理方法签名类型。</summary>
internal enum PlcChangeHandlerSignature
{
    None = 0,
    NewValue = 1,
    OldAndNew = 2,
    OldNewAndToken = 3,
}

/// <summary>对外暴露的点位解析结果信息，用于查看当前点位映射与地址。</summary>
public sealed record PlcPointInfo(
    string PropertyName,
    string PropertyType,
    string ConfigKey,
    string Address,
    string Area,
    int ByteOffset,
    int BitIndex,
    bool IsBit,
    int Length,
    string Encoding,
    string Description);
