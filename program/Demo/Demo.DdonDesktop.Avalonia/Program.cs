using Avalonia;

namespace Demo.DdonDesktop.Avalonia;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        // WebApplication 的内容根目录取自当前工作目录，
        // 固定到程序目录，保证 appsettings.json / wwwroot 都能被找到
        Directory.SetCurrentDirectory(AppContext.BaseDirectory);

        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace()
            .StartWithClassicDesktopLifetime(args);
    }
}
