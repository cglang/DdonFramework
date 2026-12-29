using System.Text;
using Avalonia.Controls;
using Avalonia.Threading;
using Ddon.Desktop.Core.Bridge;
using Ddon.Desktop.Core.Transport;
using Microsoft.Extensions.Logging;

namespace Ddon.Desktop.Avalonia.Transport;

/// <summary>
/// Avalonia WebView 传输适配器：只负责通过脚本通道收发消息，协议分发由基类统一处理。
/// </summary>
public class AvaloniaWebViewTransport : WebViewTransportBase
{
    private readonly ILogger<AvaloniaWebViewTransport> _logger;

    /// <summary>当前绑定的 Avalonia NativeWebView 控件。</summary>
    public NativeWebView? WebView { get; set; }

    /// <summary>
    /// 创建 Avalonia WebView 传输适配器。
    /// </summary>
    public AvaloniaWebViewTransport(
        BridgeInvoker invoker,
        BridgeEventBus eventBus,
        ILogger<AvaloniaWebViewTransport> logger)
        : base(invoker, eventBus)
    {
        _logger = logger;
    }

    /// <summary>
    /// 通过页面内 window.ui.onMessage 投递协议 JSON。
    /// </summary>
    protected override async Task SendRawAsync(string json)
    {
        var safe = Convert.ToBase64String(Encoding.UTF8.GetBytes(json));
        var script = $"window.ui && window.ui.onMessage && window.ui.onMessage(atob('{safe}'))";
        try
        {
            // WebView 脚本必须在 UI 线程执行，后台线程推送事件时需切回 UI 线程
            await Dispatcher.UIThread.InvokeAsync(async () =>
            {
                if (WebView is not null)
                    await WebView.InvokeScript(script);
            });
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "发送消息失败: Native → WebView");
        }
    }

    /// <summary>
    /// 在 WebView 页面中执行脚本。
    /// </summary>
    protected override async Task SendScriptAsync(string script)
    {
        try
        {
            await Dispatcher.UIThread.InvokeAsync(async () =>
            {
                if (WebView is not null)
                    await WebView.InvokeScript(script);
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "WebView 执行脚本错误: {Script}", script);
        }
    }
}
