using Ddon.Desktop.Core.Platform;

namespace Ddon.Desktop.Wpf.Platform;

public class WpfClipboard : IClipboard
{
    public Task<string> GetTextAsync()
    {
        var text = System.Windows.Application.Current.Dispatcher.Invoke(
            () => System.Windows.Clipboard.GetText() ?? string.Empty);
        return Task.FromResult(text);
    }

    public Task SetTextAsync(string text)
    {
        System.Windows.Application.Current.Dispatcher.Invoke(
            () => System.Windows.Clipboard.SetText(text));
        return Task.CompletedTask;
    }
}
