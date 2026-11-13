using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Ddon.Desktop.Core.Platform;

namespace Ddon.Desktop.Wpf.Platform;

public class WpfWindow : IWindow
{
    private readonly Window _window;

    public WpfWindow(Window window)
    {
        _window = window;
    }

    private void Invoke(Action action)
    {
        if (_window.Dispatcher.CheckAccess())
            action();
        else
            _window.Dispatcher.Invoke(action);
    }

    public void Minimize() => Invoke(() => _window.WindowState = WindowState.Minimized);
    public void Maximize() => Invoke(() => _window.WindowState = WindowState.Maximized);
    public void Restore() => Invoke(() => _window.WindowState = WindowState.Normal);
    public void Close() => Invoke(() => _window.Close());
    public void SetTitle(string title) => Invoke(() => _window.Title = title);

    public void WindowDrag()
    {
        Invoke(() =>
        {
            // DragMove 仅在鼠标左键按下时有效
            if (Mouse.LeftButton == MouseButtonState.Pressed)
                _window.DragMove();
        });
    }
}
