using System.Runtime.InteropServices;
using Avalonia;

namespace Test.Desktop.Avalonia
{
    internal class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            // Linux 下 WebKitGTK 直接读取原生环境变量 WEBKIT_INSPECTOR_SERVER 启动远程调试端口；
            // 全局环境指向被占用的端口会产生警告，本项目不需要远程 inspector，启动前从原生环境移除。
            if (OperatingSystem.IsLinux())
                unsetenv("WEBKIT_INSPECTOR_SERVER");

            AppBuilder.Configure<App>()
                .UsePlatformDetect()
                .LogToTrace()
                .StartWithClassicDesktopLifetime(args);
        }

        /// <summary>从当前进程的原生环境变量中移除指定变量（.NET 的环境变量 API 不会同步到原生 environ）。</summary>
        [DllImport("libc")]
        private static extern int unsetenv(string name);
    }
}
