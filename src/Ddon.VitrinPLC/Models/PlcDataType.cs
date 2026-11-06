namespace Ddon.VitrinPLC.Models
{
    // ─────────────────────────────────────────────
    // PLC 数据类型枚举
    //   String : ASCII 定长字节（其它编码请自行按 Byte 读写）
    // ─────────────────────────────────────────────
    public enum PlcDataType
    {
        Bool,
        Byte,
        Int16,
        UInt16,
        Int32,
        UInt32,
        Float,
        Double,
        String
    }
}
