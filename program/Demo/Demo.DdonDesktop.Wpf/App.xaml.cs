using System.IO;
using System.Windows;
using Ddon.Desktop.Core.Host;
using Ddon.Desktop.Core.Platform;
using Ddon.Desktop.Wpf.Platform;
using Demo.DdonDesktop.Wpf.Bridge;
using Demo.DdonDesktop.Wpf.Platform;
using Demo.DdonDesktop.Wpf.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Demo.DdonDesktop.Wpf;

/// <summary>
/// 演示宿主：窗口、Kestrel、WebView2、Bridge 的生命周期全部由
/// <see cref="Ddon.Desktop.Wpf.DesktopApplication"/> 负责，这里只做三件事：
/// 1. 决定「开发环境（Vite Dev Server）」还是「正式环境（wwwroot 发布版）」；
/// 2. 注册 Demo 的桥接服务与平台能力实现；
/// 3. 开发环境自动拉起 <c>npm run dev</c>。
/// </summary>
public partial class App : Ddon.Desktop.Wpf.DesktopApplication
{
    private string _mode = "Development";
    private bool _isDevelopment;
    private DevServerLauncher? _devServer;

    protected override void OnStartup(StartupEventArgs e)
    {
        try
        {
            // WebApplication 的内容根目录取自当前工作目录，
            // 固定到程序目录，保证 appsettings.json / wwwroot 都能被找到
            Directory.SetCurrentDirectory(AppContext.BaseDirectory);

            base.OnStartup(e);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Demo 启动失败：\n\n{ex}", "Ddon Desktop Demo",
                MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(-1);
        }
    }

    /// <summary>
    /// 环境决定前端地址：
    /// - 开发环境：<c>npm run dev</c> 启动的 Vite 实例（http://localhost:5173/）
    /// - 正式环境：Kestrel 直接托管的 wwwroot 发布版（http://127.0.0.1:5180/）
    /// 同时把最终环境的 URL 写入配置，供前端通过 demo.getHostInfo 展示。
    /// </summary>
    protected override IConfigurationBuilder CreateConfigurationBuilder()
    {
        var builder = base.CreateConfigurationBuilder();
        var probe = builder.Build();

        _mode = ResolveMode(probe);
        _isDevelopment = _mode.Equals("Development", StringComparison.OrdinalIgnoreCase);

        var backendUrl = (probe["HostUrls:BackendUrl"] ?? "http://127.0.0.1:5180").TrimEnd('/');
        var frontendUrl = _isDevelopment
            ? probe["Frontend:DevServerUrl"] ?? "http://localhost:5173/"
            : backendUrl + (probe["Frontend:ProductionPath"] ?? "/");

        return builder.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["HostUrls:BackendUrl"] = backendUrl,
            ["HostUrls:FrontendUrl"] = frontendUrl,
            ["Demo:Environment"] = _mode,
            ["Demo:BackendUrl"] = backendUrl,
            ["Demo:FrontendUrl"] = frontendUrl
        });
    }

    protected override void ConfigureHost(DesktopHostBuilder builder)
    {
        builder.ConfigureLogging(logging =>
        {
            logging.SetMinimumLevel(LogLevel.Information);
            logging.AddDebug();
        });

        builder.OnInitialized(async sp =>
        {
            if (!_isDevelopment)
                return;

            // 在 WebView 导航之前确保 Vite Dev Server 就绪
            var logger = sp.GetService<ILoggerFactory>()?.CreateLogger<DevServerLauncher>();
            _devServer = new DevServerLauncher(Configuration, logger);
            await _devServer.StartAsync();
        });
    }

    protected override void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        // Demo 业务桥接服务（[BridgeService(Name = "demo")]）
        services.AddSingleton<DemoBridgeService>();

        // 自定义桥接服务：把 [BridgeService] 全部能力汇总成一个服务
        services.AddSingleton<BridgeShowcaseService>();
        services.AddHttpContextAccessor();

        // 前端 → 原生端事件订阅（同时作为 HostedService 启动订阅）
        services.AddSingleton<ClientEventBridgeService>();
        services.AddHostedService(sp => sp.GetRequiredService<ClientEventBridgeService>());

        // Ddon 平台能力（WPF 实现），由 PlatformBridgeService 暴露给前端
        services.AddSingleton<IClipboard, WpfClipboard>();
        services.AddSingleton<IFileDialog, WpfFileDialog>();
        services.AddSingleton<INotification, WpfNotification>();
        services.AddSingleton<IShell, WpfShell>();
        services.AddSingleton<IOpenFolder, WpfOpenFolder>();
        services.AddSingleton<IProcess, WpfProcess>();
        services.AddSingleton<PlatformBridgeService>();
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        if (_devServer is not null)
            await _devServer.StopAsync();

        base.OnExit(e);
    }

    /// <summary>
    /// 环境解析优先级：命令行 --env=xxx / --dev / --prod
    /// → 环境变量 DDON_DEMO_ENV → appsettings 的 Demo:Environment → 编译配置（Debug/Release）。
    /// </summary>
    private static string ResolveMode(IConfiguration configuration)
    {
        var args = Environment.GetCommandLineArgs();

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];

            if (arg.StartsWith("--env=", StringComparison.OrdinalIgnoreCase))
                return Normalize(arg[(arg.IndexOf('=') + 1)..]);

            if (arg.Equals("--env", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                return Normalize(args[i + 1]);

            if (arg.Equals("--prod", StringComparison.OrdinalIgnoreCase) ||
                arg.Equals("--production", StringComparison.OrdinalIgnoreCase))
                return "Production";

            if (arg.Equals("--dev", StringComparison.OrdinalIgnoreCase) ||
                arg.Equals("--development", StringComparison.OrdinalIgnoreCase))
                return "Development";
        }

        var fromEnvironment = Environment.GetEnvironmentVariable("DDON_DEMO_ENV");
        if (!string.IsNullOrWhiteSpace(fromEnvironment))
            return Normalize(fromEnvironment);

        var fromConfiguration = configuration["Demo:Environment"];
        if (!string.IsNullOrWhiteSpace(fromConfiguration))
            return Normalize(fromConfiguration);

#if DEBUG
        return "Development";
#else
        return "Production";
#endif
    }

    private static string Normalize(string value) => value.Trim().ToLowerInvariant() switch
    {
        "dev" or "development" or "debug" => "Development",
        "prod" or "production" or "release" => "Production",
        _ => "Development"
    };
}
