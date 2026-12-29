using Ddon.Desktop.Core.Bridge;
using Ddon.Desktop.Core.Protocol;
using Ddon.Desktop.Core.Transport;
using Microsoft.AspNetCore.Mvc;

namespace Ddon.Desktop.Core.Host;

/// <summary>
/// 浏览器模式的 HTTP 桥接入口：invoke 与事件发布复用统一桥接逻辑。
/// </summary>
[ApiController]
[Route("api/bridge")]
public class BridgeController : ControllerBase
{
    private readonly IBridgeDispatcher _dispatcher;
    private readonly BridgeInvoker _invoker;
    private readonly BridgeEventBus _eventBus;

    /// <summary>创建浏览器桥接控制器。</summary>
    public BridgeController(IBridgeDispatcher dispatcher, BridgeInvoker invoker, BridgeEventBus eventBus)
    {
        _dispatcher = dispatcher;
        _invoker = invoker;
        _eventBus = eventBus;
    }

    /// <summary>调用后端桥接方法。</summary>
    [HttpPost("invoke")]
    public async Task<IActionResult> Invoke([FromBody] BridgeRequest request)
        => Ok(await _invoker.InvokeAsync(request.Id, request.Method, request.Payload));

    /// <summary>浏览器模式前端发布事件给原生端订阅者。</summary>
    [HttpPost("event")]
    public async Task<IActionResult> Publish([FromBody] BridgeEvent bridgeEvent)
    {
        await _eventBus.EmitAsync(bridgeEvent.Name, bridgeEvent.Data);
        return Ok();
    }

    /// <summary>桥接能力自省：返回全部 [BridgeService] / [BridgeMethod]。</summary>
    [HttpGet("describe")]
    public IActionResult Describe() => Ok(_dispatcher.Describe());
}
