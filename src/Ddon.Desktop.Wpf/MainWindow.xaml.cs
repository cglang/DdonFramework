using System.ComponentModel;
using System.Windows;
using Ddon.Desktop.Wpf.Transport;

namespace Ddon.Desktop.Wpf;

public partial class MainWindow : Window
{
    private WpfWebViewTransport? _transport;
    private Func<Task>? _onClosing;
    private bool _closing;
    private bool _closingCompleted;

    /// <summary>是否开启 WebView2 开发者工具（F12 / 右键检查）。</summary>
    public bool EnableDevTools { get; private set; } = true;

    public MainWindow()
    {
        InitializeComponent();
        Closing += OnClosing;
    }

    /// <summary>
    /// 注册关闭前的异步清理逻辑（如停止 DesktopHost）。
    /// </summary>
    public void SetOnClosing(Func<Task> onClosing)
    {
        _onClosing = onClosing;
    }

    /// <summary>
    /// 窗口关闭前先等待清理逻辑完成，再真正关闭，避免宿主未停止进程就退出。
    /// </summary>
    private async void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_closingCompleted || _onClosing is null)
            return;

        // 先取消本次关闭，等待清理完成后再调用 Close() 真正关闭
        e.Cancel = true;
        if (_closing)
            return;

        _closing = true;
        try
        {
            await _onClosing();
        }
        catch
        {
            // 清理异常不阻塞窗口退出
        }
        finally
        {
            _closingCompleted = true;
            _closing = false;
            Close();
        }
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
