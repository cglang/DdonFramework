using System.Windows;
using Ddon.Desktop.Wpf.Transport;

namespace Ddon.Desktop.Wpf;

public partial class MainWindow : Window
{
    private WpfWebViewTransport? _transport;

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

    /// <param name="transport">由 DI 传入的同一个 WpfWebViewTransport，保证后端事件能发送到当前窗口</param>
    public async Task InitializeWebViewAsync(string url, WpfWebViewTransport transport)
    {
        await WebView.EnsureCoreWebView2Async();

        WebView.CoreWebView2.Settings.AreDevToolsEnabled = EnableDevTools;
        WebView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = EnableDevTools;

        _transport = transport;
        _transport.WebView = WebView.CoreWebView2;
        _transport.Dispatcher = WebView.Dispatcher;

        // 把 WebView2 原生消息通道适配成与 Avalonia 相同的全局桥接函数
        await WebView.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(WebViewShimScript);

        WebView.CoreWebView2.WebMessageReceived += async (sender, args) =>
        {
            if (_transport is not null)
                await _transport.HandleMessage(args.TryGetWebMessageAsString());
        };

        WebView.CoreWebView2.NavigationCompleted += async (sender, args) =>
        {
            if (_transport is not null)
                await _transport.InjectBridgeAsync();
        };

        LoadingPanel.Visibility = Visibility.Collapsed;
        WebView.Visibility = Visibility.Visible;
        WebView.CoreWebView2.Navigate(url);
    }

    /// <summary>
    /// 注入到页面的适配脚本：让前端沿用同一套 invokeCSharpAction / window.ui.onMessage 协议。
    /// </summary>
    private const string WebViewShimScript = """
        window.platform = 'webview';
        window.chrome?.webview?.addEventListener('message', function (e) {
            if (window.ui && typeof window.ui.onMessage === 'function') {
                window.ui.onMessage(e.data);
            }
        });
        window.invokeCSharpAction = function (data) {
            window.chrome?.webview?.postMessage(data);
        };
        """;
}
