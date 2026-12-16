using System.Diagnostics;
using Ddon.Desktop.Core.Platform;

namespace Demo.DdonDesktop.Avalonia.Platform;

/// <summary>启动外部进程（记事本、cmd、控制面板等）。</summary>
public sealed class AvaloniaProcess : IProcess
{
    public Task<int> StartAsync(string fileName, string? arguments = null)
    {
        if (string.IsNullOrWhiteSpace(fileName))
            throw new ArgumentException("fileName 不能为空", nameof(fileName));

        var info = new ProcessStartInfo(fileName)
        {
            UseShellExecute = true,
            Arguments = arguments ?? string.Empty
        };

        var process = Process.Start(info)
            ?? throw new InvalidOperationException($"无法启动进程：{fileName}");

        return Task.FromResult(process.Id);
    }
}
