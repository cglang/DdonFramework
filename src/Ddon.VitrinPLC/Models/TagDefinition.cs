using System;

namespace Ddon.VitrinPLC.Models
{
    /// <summary>
    /// Tag 定义
    /// </summary>
    public sealed class TagDefinition
    {
        public string Name { get; init; }

        public string Address { get; init; }

        public PlcDataType Type { get; init; }

        /// <summary>
        /// String / Bytes 类型的长度（String 为字符数，Bytes 为字节数）
        /// </summary>
        public int Length { get; init; } = 0;

        public TagDefinition(string name, string address, PlcDataType type, int length = 0)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Tag name cannot be empty.", nameof(name));
            if (string.IsNullOrWhiteSpace(address)) throw new ArgumentException("Tag address cannot be empty.", nameof(address));
            Name = name;
            Address = address;
            Type = type;
            Length = length;
        }

        public override string ToString() => $"[{Type}] {Name} @ {Address}";
    }
}
