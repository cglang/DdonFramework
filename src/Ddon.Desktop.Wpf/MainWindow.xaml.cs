using System.Windows;
using System.Windows.Threading;
using Ddon.Desktop.Core.Bridge;
using Ddon.Desktop.Core.Transport;

namespace Ddon.Desktop.Wpf;

public partial class MainWindow : Window
{
    private WebViewTransport? _transport;

    public IBridgeDispatcher? BridgeDispatcher { get; set; }

    /// <summary>是否开启 WebView2 开发者工具（F12 / 右键检查）。</summary>
    public bool EnableDevTools { get; private set; } = true;

    public MainWindow()
    {
        InitializeComponent();
    }

    public void ApplyConfig(string title, string loadingTitle, string loadingText, bool enableDevTools = true)
    {
        Title = title;
        LoadingTitleBlock.Text = loadingTitle;
        LoadingTextBlock.Text = loadingText;
        EnableDevTools = enableDevTools;
    }

    public void SetLoadingText(string text)
    {
        Dispatcher.Invoke(() => LoadingTextBlock.Text = text);
    }

    /// <param name="transport">由 DI 传入的同一个 WebViewTransport，保证后端 PublishAsync 能发到前端</param>
    public async Task InitializeWebViewAsync(string url, WebViewTransport? transport = null)
    {
        await WebView.EnsureCoreWebView2Async();

        WebView.CoreWebView2.Settings.AreDevToolsEnabled = EnableDevTools;
        WebView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = EnableDevTools;

        _transport = transport ?? new WebViewTransport();
        _transport.ChromeWebView = WebView.CoreWebView2;
        _transport.Dispatcher = action => WebView.Dispatcher.Invoke(action);
        _transport.OnInvoke = async (method, payload) =>
        {
            if (BridgeDispatcher is not null)
                return await BridgeDispatcher.DispatchAsync(method, payload);
            throw new InvalidOperationException("Dispatcher not configured");
        };

        WebView.CoreWebView2.WebMessageReceived += async (sender, args) =>
        {
            if (_transport is not null)
                await _transport.HandleMessage(args.TryGetWebMessageAsString());
        };

        LoadingPanel.Visibility = Visibility.Collapsed;
        WebView.Visibility = Visibility.Visible;
        WebView.CoreWebView2.Navigate(url);
    }
}
