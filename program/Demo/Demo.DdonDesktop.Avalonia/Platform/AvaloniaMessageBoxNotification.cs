using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Threading;
using Ddon.Desktop.Core.Platform;

namespace Demo.DdonDesktop.Avalonia.Platform;

/// <summary>用 Avalonia 模态窗口实现的系统消息通知。</summary>
public sealed class AvaloniaMessageBoxNotification : INotification
{
    public Task ShowAsync(string title, string message)
    {
        if (Dispatcher.UIThread.CheckAccess())
            return ShowDialogAsync(title, message);

        return Dispatcher.UIThread.InvokeAsync(() => ShowDialogAsync(title, message));
    }

    private static async Task ShowDialogAsync(string title, string message)
    {
        var window = new Window
        {
            Title = title,
            Width = 400,
            Height = 180,
            MinWidth = 320,
            MinHeight = 150,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Thickness(20),
                Spacing = 16,
                Children =
                {
                    new TextBlock
                    {
                        Text = message,
                        TextWrapping = global::Avalonia.Media.TextWrapping.Wrap
                    },
                    new Button
                    {
                        Content = "确定",
                        HorizontalAlignment = HorizontalAlignment.Right,
                        MinWidth = 80
                    }
                }
            }
        };

        if (window.Content is StackPanel panel && panel.Children[1] is Button button)
            button.Click += (_, _) => window.Close();

        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime
            {
                MainWindow: { } owner
            } && owner != window)
        {
            await window.ShowDialog(owner);
        }
        else
        {
            window.Show();
        }
    }
}
