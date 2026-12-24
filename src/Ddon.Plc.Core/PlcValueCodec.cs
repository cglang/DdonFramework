using System.Buffers.Binary;
using System.Text;

namespace Ddon.Plc.Core;

/// <summary>点位值编解码器：负责在 .NET 类型与 PLC 原始字节之间进行转换读取与写入。</summary>
internal static class PlcValueCodec
{
    /// <summary>从字节缓冲区中按类型与字节序读取点位值。</summary>
    /// <param name="type">目标 .NET 类型。</param>
    /// <param name="buffer">原始字节缓冲区。</param>
    /// <param name="offset">起始字节偏移。</param>
    /// <param name="bitIndex">位号（仅 bool 使用）。</param>
    /// <param name="length">点位字节长度（仅 string/byte[] 使用）。</param>
    /// <param name="encoding">字符串编码。</param>
    /// <param name="endian">字节序。</param>
    /// <returns>解码后的点位值。</returns>
    public static object? Read(
        Type type,
        byte[] buffer,
        int offset,
        int bitIndex,
        int length,
        Encoding encoding,
        PlcEndian endian)
    {
        if (type == typeof(bool))
            // bool 点位：取指定字节的指定位
            return (buffer[offset] & (1 << bitIndex)) != 0;
        if (type == typeof(byte))
            return buffer[offset];
        if (type == typeof(sbyte))
            return (sbyte)buffer[offset];
        if (type == typeof(short))
            return endian == PlcEndian.BigEndian
                ? BinaryPrimitives.ReadInt16BigEndian(buffer.AsSpan(offset, 2))
                : BinaryPrimitives.ReadInt16LittleEndian(buffer.AsSpan(offset, 2));
        if (type == typeof(ushort))
            return endian == PlcEndian.BigEndian
                ? BinaryPrimitives.ReadUInt16BigEndian(buffer.AsSpan(offset, 2))
                : BinaryPrimitives.ReadUInt16LittleEndian(buffer.AsSpan(offset, 2));
        if (type == typeof(int))
            return endian == PlcEndian.BigEndian
                ? BinaryPrimitives.ReadInt32BigEndian(buffer.AsSpan(offset, 4))
                : BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(offset, 4));
        if (type == typeof(uint))
            return endian == PlcEndian.BigEndian
                ? BinaryPrimitives.ReadUInt32BigEndian(buffer.AsSpan(offset, 4))
                : BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(offset, 4));
        if (type == typeof(long))
            return endian == PlcEndian.BigEndian
                ? BinaryPrimitives.ReadInt64BigEndian(buffer.AsSpan(offset, 8))
                : BinaryPrimitives.ReadInt64LittleEndian(buffer.AsSpan(offset, 8));
        if (type == typeof(ulong))
            return endian == PlcEndian.BigEndian
                ? BinaryPrimitives.ReadUInt64BigEndian(buffer.AsSpan(offset, 8))
                : BinaryPrimitives.ReadUInt64LittleEndian(buffer.AsSpan(offset, 8));
        if (type == typeof(float))
        {
            // 浮点先按位读取整数，再按 IEEE754 位模式转换为 float
            var bits = endian == PlcEndian.BigEndian
                ? BinaryPrimitives.ReadInt32BigEndian(buffer.AsSpan(offset, 4))
                : BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(offset, 4));
            return BitConverter.Int32BitsToSingle(bits);
        }
        if (type == typeof(double))
        {
            // 双精度浮点先按位读取整数，再按 IEEE754 位模式转换为 double
            var bits = endian == PlcEndian.BigEndian
                ? BinaryPrimitives.ReadInt64BigEndian(buffer.AsSpan(offset, 8))
                : BinaryPrimitives.ReadInt64LittleEndian(buffer.AsSpan(offset, 8));
            return BitConverter.Int64BitsToDouble(bits);
        }
        if (type == typeof(string))
        {
            // 按编码解码字符串，并去除尾部填充的 '\0' 结束符
            var text = encoding.GetString(buffer, offset, length);
            return text.TrimEnd('\0');
        }
        if (type == typeof(byte[]))
        {
            // 拷贝指定长度的字节数组副本，避免外部修改缓冲区
            var bytes = new byte[length];
            Buffer.BlockCopy(buffer, offset, bytes, 0, length);
            return bytes;
        }

        throw new NotSupportedException($"不支持的数据类型：{type.Name}");
    }

    /// <summary>将 .NET 值按类型与字节序写入字节缓冲区。</summary>
    public static void Write(
        Type type,
        byte[] buffer,
        int offset,
        int bitIndex,
        int length,
        Encoding encoding,
        object? value,
        PlcEndian endian)
    {
        if (value is null)
        {
            // 值类型不允许写入 null；引用类型按字符串置空、字节数组置空处理
            if (type.IsValueType)
                throw new ArgumentNullException(nameof(value), $"点位类型 {type.Name} 不能写入 null。");
            value = type == typeof(string) ? string.Empty : Array.Empty<byte>();
        }

        if (type == typeof(bool))
        {
            // 根据目标位值设置或清除对应二进制位，保持同字节其他位不变
            var bit = (bool)value;
            if (bit) buffer[offset] = (byte)(buffer[offset] | (1 << bitIndex));
            else buffer[offset] = (byte)(buffer[offset] & ~(1 << bitIndex));
            return;
        }

        if (type == typeof(byte))
        {
            buffer[offset] = (byte)value;
            return;
        }

        if (type == typeof(sbyte))
        {
            buffer[offset] = (byte)(sbyte)value;
            return;
        }

        if (type == typeof(short))
        {
            var v = (short)value;
            if (endian == PlcEndian.BigEndian) BinaryPrimitives.WriteInt16BigEndian(buffer.AsSpan(offset, 2), v);
            else BinaryPrimitives.WriteInt16LittleEndian(buffer.AsSpan(offset, 2), v);
            return;
        }

        if (type == typeof(ushort))
        {
            var v = (ushort)value;
            if (endian == PlcEndian.BigEndian) BinaryPrimitives.WriteUInt16BigEndian(buffer.AsSpan(offset, 2), v);
            else BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(offset, 2), v);
            return;
        }

        if (type == typeof(int))
        {
            var v = (int)value;
            if (endian == PlcEndian.BigEndian) BinaryPrimitives.WriteInt32BigEndian(buffer.AsSpan(offset, 4), v);
            else BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(offset, 4), v);
            return;
        }

        if (type == typeof(uint))
        {
            var v = (uint)value;
            if (endian == PlcEndian.BigEndian) BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(offset, 4), v);
            else BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(offset, 4), v);
            return;
        }

        if (type == typeof(long))
        {
            var v = (long)value;
            if (endian == PlcEndian.BigEndian) BinaryPrimitives.WriteInt64BigEndian(buffer.AsSpan(offset, 8), v);
            else BinaryPrimitives.WriteInt64LittleEndian(buffer.AsSpan(offset, 8), v);
            return;
        }

        if (type == typeof(ulong))
        {
            var v = (ulong)value;
            if (endian == PlcEndian.BigEndian) BinaryPrimitives.WriteUInt64BigEndian(buffer.AsSpan(offset, 8), v);
            else BinaryPrimitives.WriteUInt64LittleEndian(buffer.AsSpan(offset, 8), v);
            return;
        }

        if (type == typeof(float))
        {
            var bits = BitConverter.SingleToInt32Bits((float)value);
            if (endian == PlcEndian.BigEndian) BinaryPrimitives.WriteInt32BigEndian(buffer.AsSpan(offset, 4), bits);
            else BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(offset, 4), bits);
            return;
        }

        if (type == typeof(double))
        {
            var bits = BitConverter.DoubleToInt64Bits((double)value);
            if (endian == PlcEndian.BigEndian) BinaryPrimitives.WriteInt64BigEndian(buffer.AsSpan(offset, 8), bits);
            else BinaryPrimitives.WriteInt64LittleEndian(buffer.AsSpan(offset, 8), bits);
            return;
        }

        if (type == typeof(string))
        {
            // 先编码再校验长度，避免越界；写入前清空目标区域以去除旧残留数据
            var bytes = encoding.GetBytes((string)value);
            if (bytes.Length > length)
                throw new ArgumentException($"字符串编码后长度 {bytes.Length} 超过点位长度 {length}（编码：{encoding.WebName}）。");
            Array.Clear(buffer, offset, length);
            Buffer.BlockCopy(bytes, 0, buffer, offset, bytes.Length);
            return;
        }

        if (type == typeof(byte[]))
        {
            // 校验长度后清空目标区域并拷贝字节数组
            var bytes = (byte[])value;
            if (bytes.Length > length)
                throw new ArgumentException($"字节数组长度 {bytes.Length} 超过点位长度 {length}。");
            Array.Clear(buffer, offset, length);
            Buffer.BlockCopy(bytes, 0, buffer, offset, bytes.Length);
            return;
        }

        throw new NotSupportedException($"不支持的数据类型：{type.Name}");
    }

    /// <summary>将单个点位值编码为独立字节数组（长度固定为点位长度）。</summary>
    public static byte[] EncodePayload(
        Type type,
        int length,
        Encoding encoding,
        object? value,
        PlcEndian endian)
    {
        var payload = new byte[length];
        Write(type, payload, 0, 0, length, encoding, value, endian);
        return payload;
    }

    /// <summary>比较两个点位值是否相等；对 byte[] 使用逐字节内容比较。</summary>
    public static bool ValuesEqual(object? left, object? right)
    {
        if (ReferenceEquals(left, right)) return true;
        if (left is null || right is null) return false;
        if (left is byte[] lb && right is byte[] rb) return lb.AsSpan().SequenceEqual(rb);
        return left.Equals(right);
    }

    /// <summary>为事件参数拷贝一份值（byte[] 会复制，防止外部修改影响原缓冲区）。</summary>
    public static object? CloneForEvent(object? value)
        => value is byte[] bytes ? bytes.ToArray() : value;
}
