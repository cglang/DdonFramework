using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using Ddon.Desktop.Core.Platform;

namespace Demo.DdonDesktop.Avalonia.Platform;

/// <summary>文件夹选择对话框（Avalonia StorageProvider）。</summary>
public sealed class AvaloniaOpenFolder : IOpenFolder
{
    public async Task<string?> OpenFolderAsync()
    {
        if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime
            {
                MainWindow: { } window
            })
            return null;

        var folders = await window.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "选择文件夹",
            AllowMultiple = false
        });

        return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
    }
}
