using System;
using System.Collections.Generic;
using Ddon.VitrinPLC.Abstractions;
using Ddon.VitrinPLC.Models;

namespace Ddon.VitrinPLC;

/// <summary>
/// 默认读取规划器：按 RegionKey 分组，取 [minStart, maxEnd) 窗口，按 align 对齐并可按 maxBlockLength 拆分。
/// </summary>
public sealed class BlockReadPlanner : IPlcReadPlanner
{
    public static BlockReadPlanner Default { get; } = new();

    private readonly int _align;
    private readonly int _maxBlockLength;

    public BlockReadPlanner(int align = 1, int maxBlockLength = int.MaxValue)
    {
        _align = Math.Max(1, align);
        var max = Math.Max(_align, maxBlockLength);
        _maxBlockLength = max - max % _align;
    }

    public int Align => _align;
    public int MaxBlockLength => _maxBlockLength;

    public IReadOnlyList<PlcRegionPlan> Plan(IReadOnlyList<CompiledTag> tags)
    {
        if (tags is null || tags.Count == 0)
            return Array.Empty<PlcRegionPlan>();

        var groups = new Dictionary<string, List<CompiledTag>>(StringComparer.OrdinalIgnoreCase);
        foreach (var tag in tags)
        {
            if (!groups.TryGetValue(tag.RegionKey, out var list))
                groups[tag.RegionKey] = list = new List<CompiledTag>();
            list.Add(tag);
        }

        var regions = new List<PlcRegionPlan>(groups.Count);
        foreach (var (regionKey, list) in groups)
        {
            int start = int.MaxValue, end = 0;
            foreach (var tag in list)
            {
                start = Math.Min(start, tag.StartOffset);
                end = Math.Max(end, tag.EndOffset);
            }

            start = AlignDown(start);
            end = Math.Max(start + _align, AlignUp(end));

            var blocks = new List<PlcReadBlock>();
            for (var offset = start; offset < end; offset += _maxBlockLength)
                blocks.Add(new PlcReadBlock(regionKey, list[0].Area, offset, Math.Min(_maxBlockLength, end - offset)));

            regions.Add(new PlcRegionPlan
            {
                RegionKey = regionKey,
                Area = list[0].Area,
                StartOffset = start,
                Length = end - start,
                Blocks = blocks,
                Tags = list
            });
        }

        return regions;
    }

    private int AlignDown(int value) => value - value % _align;

    private int AlignUp(int value) => AlignDown(value + _align - 1);
}
