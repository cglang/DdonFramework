using Ddon.Desktop.Core.Annotations;

namespace Test.Desktop.Avalonia.Services;

/// <summary>
/// 自动状态同步演示服务：通过桥接方法启动/停止模拟并修改状态对象。
/// </summary>
[BridgeService(Name = "Demo")]
public class DemoService
{
    private readonly DemoState _state;
    private readonly object _gate = new();
    private Timer? _timer;

    /// <summary>
    /// 创建演示服务。
    /// </summary>
    public DemoService(DemoState state)
    {
        _state = state;
    }

    /// <summary>
    /// 启动后台定时模拟：定时修改状态对象并调用 NotifyChanged，前端页面自动刷新。
    /// </summary>
    [BridgeMethod(Name = "Start")]
    public Task Start()
    {
        lock (_gate)
        {
            if (_timer is not null)
                return Task.CompletedTask;

            _state.Running = true;
            _state.Message = "运行中";

            _timer = new Timer(_ =>
            {
                lock (_gate)
                {
                    _state.Counter++;
                    _state.Speed = Math.Round(10 + Random.Shared.NextDouble() * 20, 1);
                }

                _state.NotifyChanged();
            }, null, TimeSpan.Zero, TimeSpan.FromMilliseconds(500));
        }

        _state.NotifyChanged();
        return Task.CompletedTask;
    }

    /// <summary>
    /// 停止后台定时模拟并更新状态。
    /// </summary>
    [BridgeMethod(Name = "Stop")]
    public Task Stop()
    {
        lock (_gate)
        {
            _timer?.Dispose();
            _timer = null;
            _state.Running = false;
            _state.Message = "已停止";
        }

        _state.NotifyChanged();
        return Task.CompletedTask;
    }

    /// <summary>
    /// 手动修改速度值，验证前端调用后端方法修改状态对象后页面自动同步。
    /// </summary>
    [BridgeMethod(Name = "SetSpeed")]
    public Task SetSpeed(double speed)
    {
        lock (_gate)
        {
            _state.Speed = speed;
            _state.Message = $"手动设置速度: {speed}";
        }

        _state.NotifyChanged();
        return Task.CompletedTask;
    }
}
