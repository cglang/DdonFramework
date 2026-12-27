using Ddon.Plc.Core;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Ddon.Plc.Siemens;

/// <summary>
/// PLC 后台扫描服务：按固定间隔连接 PLC 并调用 ScanAsync，让镜像属性随 PLC 数据更新。
/// 连接或扫描失败只记录日志并按重试间隔继续，不终止宿主。
/// </summary>
/// <typeparam name="TModel">PLC 镜像模型类型。</typeparam>
internal sealed class PlcScanHostedService<TModel> : BackgroundService where TModel : PlcMirrorBase
{
    /// <summary>连接或扫描失败后的重试间隔（毫秒）。</summary>
    private const int ErrorRetryDelayMs = 1000;

    /// <summary>被扫描的 PLC 镜像实例。</summary>
    private readonly TModel _plc;

    /// <summary>扫描间隔等宿主配置。</summary>
    private readonly SiemensPlcHostOptions _options;

    /// <summary>日志记录器。</summary>
    private readonly ILogger<PlcScanHostedService<TModel>> _logger;

    /// <summary>创建后台扫描服务。</summary>
    /// <param name="plc">PLC 镜像实例。</param>
    /// <param name="options">宿主配置。</param>
    /// <param name="logger">日志记录器。</param>
    public PlcScanHostedService(TModel plc, SiemensPlcHostOptions options, ILogger<PlcScanHostedService<TModel>> logger)
    {
        _plc = plc;
        _options = options;
        _logger = logger;
    }

    /// <summary>
    /// 停止宿主：先停止扫描循环，再主动断开 PLC 连接。断开失败只记录调试日志。
    /// </summary>
    /// <param name="cancellationToken">停止超时令牌。</param>
    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        try
        {
            await base.StopAsync(cancellationToken);
        }
        finally
        {
            try
            {
                await _plc.DisconnectAsync(CancellationToken.None);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "PLC {Model} 断开连接失败", typeof(TModel).Name);
            }
        }
    }

    /// <summary>循环执行：自动连接开启且未连接时先连接；已连接则扫描一次，再等待下一个间隔。</summary>
    /// <param name="stoppingToken">宿主停止时取消。</param>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var delayMs = _options.ScanIntervalMs;
            try
            {
                if (_options.AutoConnect && !_plc.IsConnected)
                    await _plc.ConnectAsync(stoppingToken);
                if (_plc.IsConnected)
                    await _plc.ScanAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "PLC {Model} 连接或扫描失败，{Delay}ms 后重试", typeof(TModel).Name, ErrorRetryDelayMs);
                delayMs = ErrorRetryDelayMs;
            }

            await Task.Delay(delayMs, stoppingToken);
        }
    }
}
