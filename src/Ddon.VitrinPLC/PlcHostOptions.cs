using System.Collections.Generic;
using Ddon.VitrinPLC.Models;

namespace Ddon.VitrinPLC
{
    /// <summary>
    /// 单个 PLC 主机配置：Tags、Regions、扫描间隔、单轮扫描预算、字节序。
    /// 不包含协议/连接参数（由 <see cref="VitrinPlcBuilder"/> 的 Add* 方法承载）。
    /// </summary>
    public sealed class PlcHostOptions
    {
        public int ScanInterval { get; set; } = 200;

        /// <summary>单轮扫描预算（毫秒）。超过后跳过本轮剩余区域；0 表示不限制。</summary>
        public int ScanTimeout { get; set; }

        /// <summary>PLC 内存字节序。品牌默认值由 <see cref="VitrinPlcBuilder"/> 预设，用户可覆盖。</summary>
        public EndianFormat Endian { get; set; } = EndianFormat.ABCD;

        internal List<TagDefinition> Tags { get; } = new();

        internal List<RegionConfig> Regions { get; } = new();

        public PlcHostOptions MapTag(string name, string address, PlcDataType type, int stringLength = 0)
        {
            Tags.Add(new TagDefinition(name, address, type, stringLength));
            return this;
        }

        public PlcHostOptions MapRegion(string regionKey, string area, int startOffset, int length)
        {
            Regions.Add(new RegionConfig(regionKey, area, startOffset, length));
            return this;
        }
    }
}
