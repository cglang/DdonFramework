namespace Ddon.Plc.Core.Attributes;

/// <summary>点位值变化触发条件。</summary>
public enum PlcChangeTrigger
{
    /// <summary>值发生任意变化（旧值与新值不同）。</summary>
    AnyChange = 0,

    /// <summary>数值上升：bool false→true 或数值旧值 &lt; 新值。</summary>
    RisingEdge = 1,

    /// <summary>数值下降：bool true→false 或数值旧值 &gt; 新值。</summary>
    FallingEdge = 2,

    /// <summary>变化为指定目标值：新值等于 TargetValue 且旧值不等于 TargetValue。</summary>
    RisingTo = 3,
}

/// <summary>
/// 点位值变化事件绑定：PLC 扫描发现该点位值发生变化时，自动调用当前镜像类中的指定方法。
/// 处理方法可以是实例私有方法，支持签名：
/// void/ Task/ ValueTask M()、
/// M(T newValue)、
/// M(T oldValue, T newValue)、
/// M(T oldValue, T newValue, CancellationToken)。
/// </summary>
[AttributeUsage(AttributeTargets.Property, AllowMultiple = true, Inherited = true)]
public sealed class PlcOnChangedAttribute : Attribute
{
    /// <summary>绑定点位值变化时调用的方法名（当前镜像类及其基类中的实例方法）。</summary>
    public PlcOnChangedAttribute(string methodName)
    {
        MethodName = methodName;
    }

    /// <summary>处理方法名。</summary>
    public string MethodName { get; }

    /// <summary>触发条件，默认任意变化。</summary>
    public PlcChangeTrigger Trigger { get; set; } = PlcChangeTrigger.AnyChange;

    /// <summary>当 <see cref="Trigger"/> 为 <see cref="PlcChangeTrigger.RisingTo"/> 时的目标值（可自动转换为点位属性类型）。</summary>
    public object? TargetValue { get; set; }

    /// <summary>
    /// 是否在首次扫描时也按触发条件派发处理方法。默认 false：首次扫描默认静默，
    /// 既不锁存变化也不派发任何 [PlcOnChanged] 处理方法；仅在显式设置为 true 时首次扫描才可能派发。
    /// </summary>
    public bool TriggerOnInitialScan { get; set; }
}
