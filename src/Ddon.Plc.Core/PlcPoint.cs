using System.Runtime.CompilerServices;

namespace Ddon.Plc.Core;

/// <summary>
/// 点位包裹类型：属性类型声明为 <c>PlcPoint&lt;T&gt;</c> 时，可通过 <c>模型.属性.Value</c> 读取镜像值，
/// 通过 <c>await 模型.属性.WriteAsync(值)</c> 直接写入 PLC（不修改镜像，镜像在下一次 ScanAsync 时更新）。
/// 属性 getter 写作 <c>=&gt; new(this)</c>，点位名由 <see cref="CallerMemberNameAttribute"/> 自动取得。
/// </summary>
/// <typeparam name="T">点位值类型，需与 [PlcPoint] 标注的类型一致。</typeparam>
public sealed class PlcPoint<T>
{
    /// <summary>所属的镜像模型。</summary>
    private readonly PlcMirrorBase _owner;

    /// <summary>点位属性名。</summary>
    private readonly string _propertyName;

    /// <summary>创建绑定到指定镜像模型的点位包裹。</summary>
    /// <param name="owner">所属镜像模型（通常传 <c>this</c>）。</param>
    /// <param name="propertyName">点位属性名；默认由调用方属性名自动传入。</param>
    public PlcPoint(PlcMirrorBase owner, [CallerMemberName] string? propertyName = null)
    {
        ArgumentNullException.ThrowIfNull(owner);
        _owner = owner;
        _propertyName = propertyName ?? throw new ArgumentNullException(nameof(propertyName));
    }

    /// <summary>当前镜像值（最新一次扫描到的 PLC 数据）。</summary>
    public T Value => _owner.GetPointValue<T>(_propertyName);

    /// <summary>直接把值写入 PLC；成功后镜像不变，下一次 ScanAsync 时才更新 <see cref="Value"/>。</summary>
    /// <param name="value">要写入的值。</param>
    /// <param name="ct">取消令牌。</param>
    public Task WriteAsync(T value, CancellationToken ct = default)
        => _owner.WritePointToPlcAsync(_propertyName, value, ct);
}
