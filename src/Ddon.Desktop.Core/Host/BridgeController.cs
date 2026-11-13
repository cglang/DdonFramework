using Ddon.Desktop.Core.Bridge;
using Ddon.Desktop.Core.Protocol;
using Ddon.Desktop.Core.Transport;
using Microsoft.AspNetCore.Mvc;

namespace Ddon.Desktop.Core.Host;

[ApiController]
[Route("api/bridge")]
public class BridgeController : ControllerBase
{
    private readonly IBridgeDispatcher _dispatcher;
    private readonly ITransport? _transport;

    public BridgeController(IBridgeDispatcher dispatcher, IServiceProvider serviceProvider)
    {
        _dispatcher = dispatcher;
        // 浏览器模式下由 BrowserTransport 承担事件总线；未注册传输层时仅为空实现
        _transport = serviceProvider.GetService(typeof(ITransport)) as ITransport;
    }

    [HttpPost("invoke")]
    public async Task<IActionResult> Invoke([FromBody] BridgeRequest request)
    {
        try
        {
            var result = await _dispatcher.DispatchAsync(request.Method, request.Payload);
            return Ok(new BridgeResponse
            {
                Id = request.Id,
                Success = true,
                Data = result
            });
        }
        catch (Exception ex)
        {
            return Ok(new BridgeResponse
            {
                Id = request.Id,
                Success = false,
                Error = ex.Message
            });
        }
    }

    /// <summary>浏览器模式下前端发布事件 → 原生端订阅者。</summary>
    [HttpPost("event")]
    public async Task<IActionResult> Publish([FromBody] BridgeEvent bridgeEvent)
    {
        if (_transport is not null)
            await _transport.EmitAsync(bridgeEvent.Name, bridgeEvent.Data);

        return Ok();
    }

    /// <summary>桥接能力自省：返回全部 [BridgeService] / [BridgeMethod]。</summary>
    [HttpGet("describe")]
    public IActionResult Describe() => Ok(_dispatcher.Describe());
}
