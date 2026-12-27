using Ddon.Plc.Core;
using Ddon.Plc.Siemens;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>PLC 镜像模型的依赖注入注册扩展（西门子实现）。</summary>
public static class ServiceCollectionSiemensPlcExtensions
{
    /// <summary>
    /// 注册 PLC 镜像模型 <typeparamref name="TModel"/>（单例）及其后台定时扫描服务。
    /// 连接参数与点位配置路径从容器中的 <see cref="IConfiguration"/> 的 <paramref name="sectionName"/> 节点读取，字段见 <see cref="SiemensPlcHostOptions"/>。
    /// 模型类需提供构造函数 (IPlcTransport transport, string addressConfigPath)。
    /// </summary>
    /// <typeparam name="TModel">PLC 镜像模型类型。</typeparam>
    /// <param name="services">服务集合。</param>
    /// <param name="sectionName">该 PLC 在配置中的节点名，如 "LinePlc"。</param>
    public static IServiceCollection AddSiemensPlc<TModel>(this IServiceCollection services, string sectionName)
        where TModel : PlcMirrorBase
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(sectionName);

        services.AddSingleton(sp =>
        {
            var options = BindOptions<TModel>(sp, sectionName);
            // 传输层与模型一一对应，不注册为全局 IPlcTransport 以免多台 PLC 互相覆盖
            var transport = new SiemensPlcTransportFactory().Create(options, options.UseSimulation);
            var model = ActivatorUtilities.CreateInstance<TModel>(sp, transport, options.AddressConfigPath);
            // 默认挂载点位读写与变化处理异常日志，用户仍可订阅事件做自定义处理
            model.AttachLogger(sp.GetRequiredService<ILogger<TModel>>());
            return model;
        });

        services.AddSingleton<IHostedService>(sp => new PlcScanHostedService<TModel>(
            sp.GetRequiredService<TModel>(),
            BindOptions<TModel>(sp, sectionName),
            sp.GetRequiredService<ILogger<PlcScanHostedService<TModel>>>()));

        return services;
    }

    /// <summary>从容器中的配置绑定并校验指定节点的 PLC 宿主配置。</summary>
    /// <typeparam name="TModel">PLC 镜像模型类型，用于错误信息。</typeparam>
    /// <param name="sp">服务提供者。</param>
    /// <param name="sectionName">配置节点名。</param>
    private static SiemensPlcHostOptions BindOptions<TModel>(IServiceProvider sp, string sectionName)
    {
        var options = new SiemensPlcHostOptions();
        sp.GetRequiredService<IConfiguration>().GetSection(sectionName).Bind(options);
        if (string.IsNullOrWhiteSpace(options.AddressConfigPath))
            throw new InvalidOperationException($"PLC {typeof(TModel).Name}（配置节点 {sectionName}）缺少 AddressConfigPath。");
        if (options.ScanIntervalMs <= 0)
            throw new InvalidOperationException($"PLC {typeof(TModel).Name}（配置节点 {sectionName}）的 ScanIntervalMs 必须大于 0。");
        return options;
    }
}
