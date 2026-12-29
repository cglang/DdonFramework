using System.Text.Json;

namespace Ddon.Desktop.Core.Transport;

/// <summary>
/// 桥接消息协议工具：统一信封 { type, data } 的 JSON 序列化选项与格式。
/// </summary>
public static class BridgeMessageProtocol
{
    /// <summary>统一 JSON 序列化选项（camelCase + 忽略大小写）。</summary>
    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>把消息类型与负载序列化为前端可识别的信封 JSON。</summary>
    public static string SerializeEnvelope(string type, object data)
        => JsonSerializer.Serialize(new { type, data }, JsonOptions);
}
