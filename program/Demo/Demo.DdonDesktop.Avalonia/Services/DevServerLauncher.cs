using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Demo.DdonDesktop.Avalonia.Services;

/// <summary>
/// 开发环境专用：启动 / 复用 Vite Dev Server（<c>npm run dev</c>）。
/// 正式环境不会使用该类（页面由 Kestrel 直接托管 wwwroot 发布版）。
/// </summary>
public sealed class DevServerLauncher : IHostedService
{
    private readonly IConfiguration _configuration;
    private readonly ILogger? _logger;
    private readonly StringBuilder _output = new();
    private readonly string _logFile = Path.Combine(AppContext.BaseDirectory, "logs", "dev-server.log");

    private Process? _process;

    public DevServerLauncher(IConfiguration configuration, ILogger? logger = null)
    {
        _configuration = configuration;
        _logger = logger;
    }

    public string Url => _configuration["Frontend:DevServerUrl"] ?? "http://localhost:5173/";

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        ResetLog();
        WriteLog($"前端开发服务器启动：{Url}");

        if (await IsReadyAsync(Url, cancellationToken))
        {
            _logger?.LogInformation("检测到已运行的前端开发服务器：{Url}（直接复用）", Url);
            WriteLog("检测到已运行的开发服务器，直接复用");
            return;
        }

        var directory = ResolveFrontendDirectory()
            ?? throw new DirectoryNotFoundException(
                "未找到 frontend 目录（包含 package.json）。请确认在前端项目根目录下运行，或配置 Frontend:ProjectPath。");

        _logger?.LogInformation("前端项目目录：{Directory}", directory);
        WriteLog($"前端项目目录：{directory}");

        if (!Directory.Exists(Path.Combine(directory, "node_modules")))
        {
            _logger?.LogInformation("未检测到 node_modules，正在执行 npm install ...");
            await RunOnceAsync(directory, "install", TimeSpan.FromMinutes(10), cancellationToken);
        }

        var port = new Uri(Url).Port;
        _logger?.LogInformation("正在启动 npm run dev（端口 {Port}）...", port);
        WriteLog($"执行命令：npm run dev -- --port {port} --strictPort");

        _process = StartProcess(directory, $"run dev -- --port {port} --strictPort");

        await WaitReadyAsync(Url, TimeSpan.FromMinutes(3), cancellationToken);
        _logger?.LogInformation("前端开发服务器已就绪：{Url}", Url);
        WriteLog($"开发服务器已就绪：{Url}");
    }

    public Task StopAsync(CancellationToken cancellationToken) => StopAsync();

    public Task StopAsync()
    {
        if (_process is null)
            return Task.CompletedTask;

        try
        {
            if (!_process.HasExited)
            {
                _logger?.LogInformation("正在停止前端开发服务器（PID {Pid}）...", _process.Id);
                _process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "停止前端开发服务器失败");
        }
        finally
        {
            _process.Dispose();
            _process = null;
        }

        return Task.CompletedTask;
    }

    // ------------------------------------------------------------------

    private async Task WaitReadyAsync(string url, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var deadline = DateTime.Now + timeout;

        while (DateTime.Now < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (_process is { HasExited: true })
                throw new InvalidOperationException(
                    $"npm run dev 已退出（退出码 {_process.ExitCode}）：\n{OutputTail()}");

            if (await IsReadyAsync(url, cancellationToken))
                return;

            await Task.Delay(400, cancellationToken);
        }

        throw new TimeoutException($"等待前端开发服务器超时：{url}\n{OutputTail()}");
    }

    private async Task<bool> IsReadyAsync(string url, CancellationToken cancellationToken)
    {
        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
            using var response = await client.GetAsync(url, cancellationToken);

            // 3xx 也算就绪（部分 Vite 版本会把 / 重定向到 /index.html）
            return response.IsSuccessStatusCode || (int)response.StatusCode is >= 300 and < 400;
        }
        catch
        {
            return false;
        }
    }

    private async Task RunOnceAsync(string directory, string arguments, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var process = StartProcess(directory, arguments);
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(timeout);

        try
        {
            await process.WaitForExitAsync(timeoutSource.Token);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch { /* ignore */ }
            throw new TimeoutException($"npm {arguments} 超时：\n{OutputTail()}");
        }

        if (process.ExitCode != 0)
            throw new InvalidOperationException($"npm {arguments} 失败（退出码 {process.ExitCode}）：\n{OutputTail()}");
    }

    private Process StartProcess(string directory, string arguments)
    {
        var fileName = OperatingSystem.IsWindows() ? "cmd.exe" : "npm";
        var argumentsLine = OperatingSystem.IsWindows() ? $"/c npm {arguments}" : arguments;

        var info = new ProcessStartInfo(fileName, argumentsLine)
        {
            WorkingDirectory = directory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        var process = new Process { StartInfo = info };
        process.OutputDataReceived += (_, e) => Append(e.Data);
        process.ErrorDataReceived += (_, e) => Append(e.Data);

        if (!process.Start())
            throw new InvalidOperationException("无法启动 npm 进程");

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return process;
    }

    private void Append(string? line)
    {
        if (string.IsNullOrWhiteSpace(line))
            return;

        lock (_output)
        {
            _output.AppendLine(line);
            if (_output.Length > 16_000)
                _output.Remove(0, _output.Length - 8_000);
        }

        WriteLog(line);
        _logger?.LogDebug("[vite] {Line}", line);
    }

    private void ResetLog()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_logFile)!);
            File.WriteAllText(_logFile, string.Empty);
        }
        catch
        {
            /* 日志写不进去不影响启动 */
        }
    }

    private void WriteLog(string line)
    {
        try
        {
            File.AppendAllText(_logFile, $"{DateTime.Now:HH:mm:ss} {line}{Environment.NewLine}");
        }
        catch
        {
            /* ignore */
        }
    }

    private string OutputTail()
    {
        lock (_output)
        {
            var text = _output.ToString();
            return text.Length <= 4_000 ? text : text[^4_000..];
        }
    }

    /// <summary>
    /// 查找 frontend 目录：优先配置项 Frontend:ProjectPath，
    /// 否则从程序目录向上查找（dotnet run 时程序目录位于 bin/Debug/...）。
    /// </summary>
    private string? ResolveFrontendDirectory()
    {
        var configured = _configuration["Frontend:ProjectPath"];
        if (!string.IsNullOrWhiteSpace(configured))
        {
            var path = Path.GetFullPath(configured, AppContext.BaseDirectory);
            if (File.Exists(Path.Combine(path, "package.json")))
                return path;
        }

        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "frontend");
            if (File.Exists(Path.Combine(candidate, "package.json")))
                return candidate;

            directory = directory.Parent;
        }

        var fallback = Path.Combine(AppContext.BaseDirectory, "frontend");
        return File.Exists(Path.Combine(fallback, "package.json")) ? fallback : null;
    }
}
