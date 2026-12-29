using System.Windows.Threading;
using Ddon.Desktop.Core.Bridge;
using Ddon.Desktop.Core.Transport;
using Microsoft.Extensions.Logging;
using Microsoft.Web.WebView2.Core;

namespace Ddon.Desktop.Wpf.Transport;

/// <summary>
/// WPF WebView2 传输适配器：通过 CoreWebView2 消息通道收发桥接消息，协议分发由基类统一处理。
/// </summary>
public class WpfWebViewTransport : WebViewTransportBase
{
    private readonly ILogger<WpfWebViewTransport> _logger;

    /// <summary>当前绑定的 WebView2 实例。</summary>
    public CoreWebView2? WebView { get; set; }

    /// <summary>WebView2 所在的 UI 调度器。</summary>
    public Dispatcher? Dispatcher { get; set; }

    /// <summary>
    /// 创建 WPF WebView2 传输适配器。
    /// </summary>
    public WpfWebViewTransport(
        BridgeInvoker invoker,
        BridgeEventBus eventBus,
        ILogger<WpfWebViewTransport> logger)
        : base(invoker, eventBus)
    {
        _logger = logger;
    }

    /// <summary>
    /// 通过 WebView2 原生消息通道发送协议 JSON。
    /// </summary>
    protected override Task SendRawAsync(string json)
    {
        var dispatcher = Dispatcher;
        if (dispatcher is null || WebView is null)
            return Task.CompletedTask;

        return dispatcher.InvokeAsync(() =>
        {
            try
            {
                WebView?.PostWebMessageAsString(json);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "发送消息失败: Native → WebView");
            }
        }).Task;
    }

    /// <summary>
    /// 在 WebView2 页面中执行脚本。
    /// </summary>
    protected override Task SendScriptAsync(string script)
    {
        var dispatcher = Dispatcher;
        if (dispatcher is null || WebView is null)
            return Task.CompletedTask;

        return dispatcher.InvokeAsync(async () =>
        {
            try
            {
                if (WebView is not null)
                    await WebView.ExecuteScriptAsync(script);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "WebView 执行脚本错误: {Script}", script);
            }
        }).Task.Unwrap();
    }
}
