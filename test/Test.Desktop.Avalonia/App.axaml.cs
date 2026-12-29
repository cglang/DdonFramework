using Ddon.Desktop.Avalonia;
using Ddon.Desktop.Core.Host;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Test.Desktop.Avalonia.Services;

namespace Test.Desktop.Avalonia;

public partial class App : DesktopApplication
{
    protected override void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<AuthService>();
        services.AddSingleton<PlcReadService>();
        // 自动同步演示：DemoState 的属性变化会自动刷新前端页面
        services.AddBridgeState<DemoState>("demo");
        services.AddSingleton<DemoService>();
    }
}
