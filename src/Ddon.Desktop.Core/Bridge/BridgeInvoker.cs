using Ddon.Desktop.Core.Protocol;

namespace Ddon.Desktop.Core.Bridge;

/// <summary>
/// 统一桥接调用入口：执行方法并把结果或异常包装成统一的 BridgeResponse。
/// </summary>
public sealed class BridgeInvoker
{
    private readonly IBridgeDispatcher _dispatcher;

    /// <summary>创建桥接调用器。</summary>
    public BridgeInvoker(IBridgeDispatcher dispatcher)
    {
        _dispatcher = dispatcher;
    }

    /// <summary>执行一次桥接调用并返回统一响应。</summary>
    public async Task<BridgeResponse> InvokeAsync(string id, string method, object? payload)
    {
        try
        {
            var data = await _dispatcher.DispatchAsync(method, payload);
            return new BridgeResponse
            {
                Id = id,
                Success = true,
                Data = data
            };
        }
        catch (Exception ex)
        {
            return new BridgeResponse
            {
                Id = id,
                Success = false,
                Error = ex.Message
            };
        }
    }
}
