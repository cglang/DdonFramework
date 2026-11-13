using Ddon.Desktop.Core.Platform;

namespace Demo.DdonDesktop.Wpf.Platform;

/// <summary>文件夹选择对话框（.NET 8+ 的 WPF OpenFolderDialog）。</summary>
public sealed class WpfOpenFolder : IOpenFolder
{
    public Task<string?> OpenFolderAsync()
    {
        var result = System.Windows.Application.Current.Dispatcher.Invoke(() =>
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog
            {
                Title = "选择文件夹",
                Multiselect = false
            };

            return dialog.ShowDialog() == true ? dialog.FolderName : null;
        });

        return Task.FromResult(result);
    }
}
