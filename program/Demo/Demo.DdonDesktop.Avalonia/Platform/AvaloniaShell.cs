using System.Diagnostics;
using System.IO;
using Ddon.Desktop.Core.Platform;

namespace Demo.DdonDesktop.Avalonia.Platform;

/// <summary>用系统默认程序打开 URL / 文件 / 目录。</summary>
public sealed class AvaloniaShell : IShell
{
    public Task OpenUrlAsync(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
            throw new ArgumentException("url 不能为空", nameof(url));

        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        return Task.CompletedTask;
    }

    public Task OpenFileAsync(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            throw new ArgumentException("filePath 不能为空", nameof(filePath));

        if (!File.Exists(filePath) && !Directory.Exists(filePath))
            throw new FileNotFoundException($"路径不存在：{filePath}", filePath);

        Process.Start(new ProcessStartInfo(filePath) { UseShellExecute = true });
        return Task.CompletedTask;
    }
}
