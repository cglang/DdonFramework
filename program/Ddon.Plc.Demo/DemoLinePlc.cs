using Ddon.Plc.Core.Attributes;
using Ddon.Plc.Core;
using Ddon.Plc.Core.Transport;

namespace Ddon.Plc.Demo;

/// <summary>
/// 示例：一台线体 PLC 对应一个镜像类，静态类型属性直接操作点位。
/// 地址通过配置文件名（Auto1PlanWeight 等）对应 plc-addresses.json 中的地址，可动态重载。
/// </summary>
public sealed class DemoLinePlc : PlcMirrorBase
{
    public DemoLinePlc(IPlcTransport transport, string configPath)
        : base(transport, configPath, PlcEndian.BigEndian)
    {
    }

    private int _weightChangeHandlerCount;

    /// <summary>Auto1PlanWeight 的默认 [PlcOnChanged] 处理方法被调用次数（首次扫描应不调用）。</summary>
    public int WeightChangeHandlerCount => Volatile.Read(ref _weightChangeHandlerCount);

    [PlcPoint("Auto1PlanWeight", Description = "自动1计划重量（×10）")]
    [PlcOnChanged(nameof(OnAuto1PlanWeightChanged))]
    public int Auto1PlanWeight
    {
        get => Get<int>();
        set => Set(value);
    }

    private void OnAuto1PlanWeightChanged(int oldValue, int newValue)
        => Interlocked.Increment(ref _weightChangeHandlerCount);

    private readonly List<(short OldValue, short NewValue)> _auto1ErrorChanges = [];

    /// <summary>Auto1Error 绑定处理方法捕获到的变化记录。</summary>
    public IReadOnlyList<(short OldValue, short NewValue)> Auto1ErrorChanges
    {
        get
        {
            lock (_auto1ErrorChanges) return _auto1ErrorChanges.ToArray();
        }
    }

    [PlcPoint("Auto1Error", Description = "自动1误差")]
    [PlcOnChanged(nameof(OnAuto1ErrorChanged), Trigger = PlcChangeTrigger.RisingTo, TargetValue = (short)1)]
    public short Auto1Error
    {
        get => Get<short>();
        set => Set(value);
    }

    private async Task OnAuto1ErrorChanged(short oldValue, short newValue, CancellationToken ct)
    {
        await Task.Yield();
        lock (_auto1ErrorChanges) _auto1ErrorChanges.Add((oldValue, newValue));
    }

    [PlcPoint("RunFlag", Description = "运行标志位")]
    public bool RunFlag
    {
        get => Get<bool>();
        set => Set(value);
    }

    [PlcPoint("LineName", Length = 16, Encoding = "ASCII", Description = "线体名称（ASCII）")]
    public string LineName
    {
        get => Get<string>();
        set => Set(value);
    }

    [PlcPoint("Temperature", Description = "温度")]
    public float Temperature
    {
        get => Get<float>();
        set => Set(value);
    }

    [PlcPoint("RecipeName", Length = 20, Encoding = "UTF8", Description = "配方名称（UTF8）")]
    public string RecipeName
    {
        get => Get<string>();
        set => Set(value);
    }

    [PlcPoint("RfidBytes", Length = 10, Description = "RFID 原始 10 字节")]
    public byte[] RfidBytes
    {
        get => Get<byte[]>();
        set => Set(value);
    }

    private int _statusWordInitialScanCount;

    /// <summary>StatusWord 显式首次扫描处理方法被调用次数。</summary>
    public int StatusWordInitialScanCount => Volatile.Read(ref _statusWordInitialScanCount);

    /// <summary>演示直接写死地址（不走配置名称）。</summary>
    [PlcPoint("DB30.DBW10", Description = "状态字（直接地址）")]
    [PlcOnChanged(nameof(OnStatusWordInitialScan), TriggerOnInitialScan = true)]
    public ushort StatusWord
    {
        get => Get<ushort>();
        set => Set(value);
    }

    private void OnStatusWordInitialScan(ushort oldValue, ushort newValue)
        => Interlocked.Increment(ref _statusWordInitialScanCount);
}
