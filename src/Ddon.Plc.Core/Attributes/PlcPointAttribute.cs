namespace Ddon.Plc.Core.Attributes;

/// <summary>
/// 标记实体属性对应 PLC 点位。地址可以直接写西门子地址（如 DB6010.DBD540），
/// 也可以写配置文件名（配置文件中映射为该名称对应的地址）。
/// </summary>
[AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = true)]
public sealed class PlcPointAttribute : Attribute
{
    /// <summary>构造点位特性。</summary>
    /// <param name="address">西门子点位地址或配置文件中的点位名称。</param>
    public PlcPointAttribute(string address)
    {
        Address = address;
    }

    /// <summary>西门子点位地址或配置文件中的点位名称。</summary>
    public string Address { get; }

    /// <summary>读取字节长度：字符串与 byte[] 必填；数值类型可省略（按类型自动计算）。</summary>
    public int Length { get; set; }

    /// <summary>字符串编码，如 ASCII、UTF8、Unicode、GBK；默认 ASCII。</summary>
    public string Encoding { get; set; } = "ASCII";

    /// <summary>点位说明。</summary>
    public string Description { get; set; } = string.Empty;
}
