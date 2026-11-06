using System;
using System.Collections.Generic;
using Ddon.VitrinPLC.Models;

namespace Ddon.VitrinPLC.Abstractions;

public sealed record PlcReadBlock(string RegionKey, string Area, int StartOffset, int Length);

public sealed class PlcRegionPlan
{
    public string RegionKey { get; init; }
    public string Area { get; init; }
    public int StartOffset { get; init; }
    public int Length { get; init; }
    public IReadOnlyList<PlcReadBlock> Blocks { get; init; } = Array.Empty<PlcReadBlock>();
    public IReadOnlyList<CompiledTag> Tags { get; init; } = Array.Empty<CompiledTag>();
}

public interface IPlcReadPlanner
{
    IReadOnlyList<PlcRegionPlan> Plan(IReadOnlyList<CompiledTag> tags);
}
