using System.Globalization;
using Microsoft.Extensions.Logging;

namespace Ddon.Plc.Core;

/// <summary>镜像模型的日志挂载扩展：把点位读写与变化处理异常输出到 ILogger，用户仍可继续订阅事件做自定义处理。</summary>
public static class PlcMirrorLoggingExtensions
{
    /// <summary>
    /// 挂载默认日志：读取/镜像写入记为 Debug，PLC 写入记为 Information，[PlcOnChanged] 处理异常记为 Error。
    /// </summary>
    /// <param name="mirror">要挂载日志的镜像模型。</param>
    /// <param name="logger">日志记录器。</param>
    /// <param name="deviceName">日志中的设备名；默认使用模型类型名。</param>
    public static void AttachLogger(this PlcMirrorBase mirror, ILogger logger, string? deviceName = null)
    {
        ArgumentNullException.ThrowIfNull(mirror);
        ArgumentNullException.ThrowIfNull(logger);
        var device = deviceName ?? mirror.GetType().Name;

        mirror.HandlerError += (_, e) => logger.LogError(
            e.Exception,
            "[点位变化处理] {Device}.{Property} 处理方法 {Method} 执行失败",
            device, e.PropertyName, e.MethodName);

        mirror.PointAccessed += args =>
        {
            var value = FormatValue(args.Value);
            switch (args.Kind)
            {
                case PlcPointAccessKind.Read:
                    logger.LogDebug("[点位读取] {Device}.{Property} 地址={Address} 值={Value}",
                        device, args.PropertyName, args.Address, value);
                    break;
                case PlcPointAccessKind.LocalSet:
                    logger.LogDebug("[镜像写入] {Device}.{Property} 地址={Address} 值={Value}",
                        device, args.PropertyName, args.Address, value);
                    break;
                case PlcPointAccessKind.PlcWrite:
                    logger.LogInformation("[点位写入] {Device}.{Property} 地址={Address} 值={Value}",
                        device, args.PropertyName, args.Address, value);
                    break;
            }
        };
    }

    /// <summary>把点位值格式化为日志文本：byte[] 输出十六进制，其它类型按不变文化转字符串。</summary>
    /// <param name="value">点位值。</param>
    private static string FormatValue(object? value) => value switch
    {
        null => "null",
        bool boolean => boolean ? "true" : "false",
        byte[] bytes => Convert.ToHexString(bytes),
        string text => text,
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture) ?? string.Empty,
        _ => value.ToString() ?? string.Empty,
    };
}
