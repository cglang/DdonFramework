using System;
using System.Text;
using Ddon.VitrinPLC.Models;

namespace Ddon.VitrinPLC
{
    public static class PlcCodec
    {
        private const int DefaultLength = 256;

        public static T Read<T>(BufferSlice data, ParsedAddress addr, int length = 0, EndianFormat endian = EndianFormat.ABCD)
        {
            var effectiveLength = length > 0 ? length : DefaultLength;

            object value = addr.DataType switch
            {
                PlcDataType.Bool => ReadBool(data, addr.ByteOffset, addr.BitIndex),
                PlcDataType.Byte => data.ReadByte(addr.ByteOffset),
                PlcDataType.Int16 => ReadInt16(data, addr.ByteOffset, endian),
                PlcDataType.UInt16 => ReadUInt16(data, addr.ByteOffset, endian),
                PlcDataType.Int32 => ReadInt32(data, addr.ByteOffset, endian),
                PlcDataType.UInt32 => ReadUInt32(data, addr.ByteOffset, endian),
                PlcDataType.Float => ReadFloat(data, addr.ByteOffset, endian),
                PlcDataType.Double => ReadDouble(data, addr.ByteOffset, endian),
                PlcDataType.String => ReadString(data, addr.ByteOffset, effectiveLength),
                PlcDataType.Bytes => data.ReadBytes(addr.ByteOffset, effectiveLength),
                _ => throw new NotSupportedException($"不支持的类型: {addr.DataType}")
            };

            if (value is T typed)
                return typed;

            return (T)Convert.ChangeType(value, typeof(T));
        }

        public static byte[] Encode<T>(T value, PlcDataType type, EndianFormat endian = EndianFormat.ABCD,
            int byteOffset = 0, int bitIndex = 0, int length = 0)
        {
            var effectiveLength = length > 0 ? length : DefaultLength;

            return type switch
            {
                PlcDataType.Bool => EncodeBool(Convert.ToBoolean(value), byteOffset, bitIndex),
                PlcDataType.Byte => new[] { Convert.ToByte(value) },
                PlcDataType.Int16 => EncodeInt16(Convert.ToInt16(value), endian),
                PlcDataType.UInt16 => EncodeUInt16(Convert.ToUInt16(value), endian),
                PlcDataType.Int32 => EncodeInt32(Convert.ToInt32(value), endian),
                PlcDataType.UInt32 => EncodeUInt32(Convert.ToUInt32(value), endian),
                PlcDataType.Float => EncodeFloat(Convert.ToSingle(value), endian),
                PlcDataType.Double => EncodeDouble(Convert.ToDouble(value), endian),
                PlcDataType.String => EncodeString(Convert.ToString(value), effectiveLength),
                PlcDataType.Bytes => EncodeBytes(value, effectiveLength),
                _ => throw new NotSupportedException($"不支持的类型: {type}")
            };
        }

        private static bool ReadBool(BufferSlice data, int byteOff, int bit)
            => (data.ReadByte(byteOff) & (1 << bit)) != 0;

        private static byte[] EncodeBool(bool val, int byteOff, int bit)
            => new[] { val ? (byte)(1 << bit) : (byte)0 };

        private static short ReadInt16(BufferSlice data, int off, EndianFormat endian)
        {
            if (endian is EndianFormat.ABCD or EndianFormat.BADC)
                return (short)((data.ReadByte(off) << 8) | data.ReadByte(off + 1));
            return (short)(data.ReadByte(off) | (data.ReadByte(off + 1) << 8));
        }

        private static ushort ReadUInt16(BufferSlice data, int off, EndianFormat endian)
            => (ushort)ReadInt16(data, off, endian);

        private static byte[] EncodeInt16(short v, EndianFormat endian)
        {
            if (endian is EndianFormat.ABCD or EndianFormat.BADC)
                return new[] { (byte)(v >> 8), (byte)v };
            return new[] { (byte)v, (byte)(v >> 8) };
        }

        private static byte[] EncodeUInt16(ushort v, EndianFormat endian) => EncodeInt16((short)v, endian);

        private static int ReadInt32(BufferSlice data, int off, EndianFormat endian)
        {
            return endian switch
            {
                EndianFormat.ABCD => (data.ReadByte(off) << 24) | (data.ReadByte(off + 1) << 16) | (data.ReadByte(off + 2) << 8) | data.ReadByte(off + 3),
                EndianFormat.BADC => (data.ReadByte(off + 1) << 24) | (data.ReadByte(off) << 16) | (data.ReadByte(off + 3) << 8) | data.ReadByte(off + 2),
                EndianFormat.CDAB => (data.ReadByte(off + 2) << 24) | (data.ReadByte(off + 3) << 16) | (data.ReadByte(off) << 8) | data.ReadByte(off + 1),
                EndianFormat.DCBA => data.ReadByte(off) | (data.ReadByte(off + 1) << 8) | (data.ReadByte(off + 2) << 16) | (data.ReadByte(off + 3) << 24),
                _ => throw new ArgumentOutOfRangeException(nameof(endian))
            };
        }

        private static uint ReadUInt32(BufferSlice data, int off, EndianFormat endian) => (uint)ReadInt32(data, off, endian);

        private static byte[] EncodeInt32(int v, EndianFormat endian)
        {
            return endian switch
            {
                EndianFormat.ABCD => new[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v },
                EndianFormat.BADC => new[] { (byte)(v >> 16), (byte)(v >> 24), (byte)v, (byte)(v >> 8) },
                EndianFormat.CDAB => new[] { (byte)(v >> 8), (byte)v, (byte)(v >> 24), (byte)(v >> 16) },
                EndianFormat.DCBA => new[] { (byte)v, (byte)(v >> 8), (byte)(v >> 16), (byte)(v >> 24) },
                _ => throw new ArgumentOutOfRangeException(nameof(endian))
            };
        }

        private static byte[] EncodeUInt32(uint v, EndianFormat endian) => EncodeInt32((int)v, endian);

        private static long ReadInt64(BufferSlice data, int off, EndianFormat endian)
        {
            return endian switch
            {
                EndianFormat.ABCD =>
                    ((long)data.ReadByte(off) << 56) | ((long)data.ReadByte(off + 1) << 48) |
                    ((long)data.ReadByte(off + 2) << 40) | ((long)data.ReadByte(off + 3) << 32) |
                    ((long)data.ReadByte(off + 4) << 24) | ((long)data.ReadByte(off + 5) << 16) |
                    ((long)data.ReadByte(off + 6) << 8) | data.ReadByte(off + 7),
                EndianFormat.BADC =>
                    ((long)data.ReadByte(off + 1) << 56) | ((long)data.ReadByte(off) << 48) |
                    ((long)data.ReadByte(off + 3) << 40) | ((long)data.ReadByte(off + 2) << 32) |
                    ((long)data.ReadByte(off + 5) << 24) | ((long)data.ReadByte(off + 4) << 16) |
                    ((long)data.ReadByte(off + 7) << 8) | data.ReadByte(off + 6),
                EndianFormat.CDAB =>
                    ((long)data.ReadByte(off + 2) << 56) | ((long)data.ReadByte(off + 3) << 48) |
                    ((long)data.ReadByte(off) << 40) | ((long)data.ReadByte(off + 1) << 32) |
                    ((long)data.ReadByte(off + 6) << 24) | ((long)data.ReadByte(off + 7) << 16) |
                    ((long)data.ReadByte(off + 4) << 8) | data.ReadByte(off + 5),
                EndianFormat.DCBA =>
                    ((long)data.ReadByte(off + 7) << 56) | ((long)data.ReadByte(off + 6) << 48) |
                    ((long)data.ReadByte(off + 5) << 40) | ((long)data.ReadByte(off + 4) << 32) |
                    ((long)data.ReadByte(off + 3) << 24) | ((long)data.ReadByte(off + 2) << 16) |
                    ((long)data.ReadByte(off + 1) << 8) | data.ReadByte(off),
                _ => throw new ArgumentOutOfRangeException(nameof(endian))
            };
        }

        private static byte[] EncodeInt64(long v, EndianFormat endian)
        {
            var b = new byte[8];
            for (var i = 0; i < 8; i++)
                b[i] = (byte)(v >> (56 - i * 8));

            return endian switch
            {
                EndianFormat.ABCD => b,
                EndianFormat.BADC => new[] { b[1], b[0], b[3], b[2], b[5], b[4], b[7], b[6] },
                EndianFormat.CDAB => new[] { b[2], b[3], b[0], b[1], b[6], b[7], b[4], b[5] },
                EndianFormat.DCBA => new[] { b[7], b[6], b[5], b[4], b[3], b[2], b[1], b[0] },
                _ => throw new ArgumentOutOfRangeException(nameof(endian))
            };
        }

        private static float ReadFloat(BufferSlice data, int off, EndianFormat endian)
            => BitConverter.Int32BitsToSingle(ReadInt32(data, off, endian));

        private static double ReadDouble(BufferSlice data, int off, EndianFormat endian)
            => BitConverter.Int64BitsToDouble(ReadInt64(data, off, endian));

        private static byte[] EncodeFloat(float v, EndianFormat endian)
            => EncodeInt32(BitConverter.SingleToInt32Bits(v), endian);

        private static byte[] EncodeDouble(double v, EndianFormat endian)
            => EncodeInt64(BitConverter.DoubleToInt64Bits(v), endian);

        private static string ReadString(BufferSlice data, int off, int len)
        {
            var bytes = data.ReadBytes(off, len);
            return Encoding.ASCII.GetString(bytes, 0, bytes.Length).TrimEnd('\0');
        }

        private static byte[] EncodeString(string s, int len)
        {
            var bytes = new byte[len];
            var enc = Encoding.ASCII.GetBytes(s ?? string.Empty);
            Buffer.BlockCopy(enc, 0, bytes, 0, Math.Min(enc.Length, len));
            return bytes;
        }

        private static byte[] EncodeBytes<T>(T value, int len)
        {
            byte[] source;
            if (value is byte[] bytes)
                source = bytes;
            else if (value is string text)
                source = Encoding.ASCII.GetBytes(text);
            else
                throw new NotSupportedException($"Bytes 类型仅支持 byte[] 或字符串，实际为 {value?.GetType().Name ?? "null"}");

            var result = new byte[len];
            Buffer.BlockCopy(source, 0, result, 0, Math.Min(source.Length, len));
            return result;
        }


    }
}
