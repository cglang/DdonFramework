using Ddon.Desktop.Core.Platform;

namespace Ddon.Desktop.Wpf.Platform;

public class WpfFileDialog : IFileDialog
{
    public Task<string?> OpenFileAsync(string filter)
    {
        var result = System.Windows.Application.Current.Dispatcher.Invoke(() =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Filter = filter
            };

            return dialog.ShowDialog() == true ? dialog.FileName : null;
        });

        return Task.FromResult(result);
    }

    public Task<string?> SaveFileAsync(string filter, string defaultName)
    {
        var result = System.Windows.Application.Current.Dispatcher.Invoke(() =>
        {
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Filter = filter,
                FileName = defaultName
            };

            return dialog.ShowDialog() == true ? dialog.FileName : null;
        });

        return Task.FromResult(result);
    }
}
