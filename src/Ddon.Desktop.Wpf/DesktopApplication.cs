using System.Windows;
using Ddon.Desktop.Core.Bridge;
using Ddon.Desktop.Core.Host;
using Ddon.Desktop.Core.Platform;
using Ddon.Desktop.Wpf.Platform;
using Ddon.Desktop.Wpf.Transport;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Ddon.Desktop.Wpf;

public abstract class DesktopApplication : Application
{
    private DesktopHost? _desktopHost;
    private MainWindow? _mainWindow;

    protected IConfiguration Configuration { get; private set; } = null!;

    protected abstract void ConfigureServices(IServiceCollection services, IConfiguration configuration);

    /// <summary>
    /// 在宿主构建前追加配置（日志、中间件、初始化动作等）。
    /// 该方法在 ConfigureServices 之前调用。
    /// </summary>
    protected virtual void ConfigureHost(DesktopHostBuilder builder)
    {
    }

    protected virtual IConfigurationBuilder CreateConfigurationBuilder()
    {
        return new ConfigurationBuilder()
            .SetBasePath(AppDomain.CurrentDomain.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: false, reloadOnChange: false)
            .AddJsonFile("appsettings.Production.json", optional: true, reloadOnChange: false);
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        Configuration = CreateConfigurationBuilder().Build();

        var backendUrls = Configuration.GetValue<string>("HostUrls:BackendUrl")
            ?? throw new Exception("未配置 HostUrls:BackendUrl");

        var navigateUrl = Configuration.GetValue<string>("HostUrls:FrontendUrl")
            ?? throw new Exception("未配置 HostUrls:FrontendUrl");

        var windowTitle = Configuration.GetValue<string>("Window:Title") ?? "Ddon Desktop";
        var loadingTitle = Configuration.GetValue<string>("Window:LoadingTitle") ?? "Ddon Desktop";
        var loadingText = Configuration.GetValue<string>("Window:LoadingText") ?? "正在启动服务...";
        var enableDevTools = Configuration.GetValue<bool?>("Window:DevTools") ?? true;

        _mainWindow = new MainWindow();
        _mainWindow.ApplyConfig(windowTitle, loadingTitle, loadingText, enableDevTools);
        _mainWindow.SetOnClosing(() => _desktopHost?.StopAsync() ?? Task.CompletedTask);
        _mainWindow.Show();

        _desktopHost = new DesktopHost();
        var app = await _desktopHost.StartAsync(e.Args, builder =>
        {
            ConfigureHost(builder);
            builder.UseUrls(backendUrls);
            builder.ConfigureServices(services =>
            {
                services.AddSingleton(Configuration);
                services.AddDesktop();
                // 窗口能力注册为桥接服务,前端通过 ui.invoke("window.xxx") 调用
                services.AddSingleton<IWindow>(_ => new WpfWindow(_mainWindow!));
                services.AddSingleton<WindowBridgeService>();
                services.AddDesktopTransport<WpfWebViewTransport>();
                ConfigureServices(services, Configuration);
            });
            builder.OnInitialized(async sp =>
            {
                _mainWindow!.SetLoadingText("正在准备浏览器引擎...");
                // 复用 DI 中的同一个 WpfWebViewTransport，否则后端事件无法发送到当前窗口
                var transport = sp.GetRequiredService<WpfWebViewTransport>();
                await _mainWindow.InitializeWebViewAsync(navigateUrl, transport);
            });
        });

        // 终端 Ctrl+C 会被 ASP.NET Core ConsoleLifetime 转换为 ApplicationStopping，
        // 这里将其转成关窗，触发 OnExit 前的窗口关闭流程并正常退出进程。
        app.Lifetime.ApplicationStopping.Register(() =>
        {
            _mainWindow?.Dispatcher.InvokeAsync(() => _mainWindow.Close());
        });
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        if (_desktopHost is not null)
            await _desktopHost.StopAsync();
        base.OnExit(e);
    }
}
