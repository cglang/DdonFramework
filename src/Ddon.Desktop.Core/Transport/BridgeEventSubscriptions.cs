using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;

namespace Ddon.Desktop.Core.Transport;

/// <summary>
/// 事件订阅表。前端通过 <c>ui.publish</c> 触发的事件、以及原生端通过
/// <see cref="Transport.ITransport.EmitAsync"/> 触发的事件，都会走这里注册的处理器。
/// 同一个事件名允许多个订阅者（不同页面/组件可以各自订阅）。
/// </summary>
internal sealed class BridgeEventSubscriptions
{
    private readonly ConcurrentDictionary<string, List<Delegate>> _handlers =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>处理器内部异常回调：避免一个订阅者异常影响其它订阅者。</summary>
    public Action<string, Exception>? HandlerError { get; set; }

    public void Add(string eventName, Delegate handler)
    {
        if (string.IsNullOrWhiteSpace(eventName) || handler is null)
            return;

        var list = _handlers.GetOrAdd(eventName, _ => []);
        lock (list)
            list.Add(handler);
    }

    /// <summary>移除事件名下的全部订阅（与 <c>ui.off</c> 语义一致）。</summary>
    public void Remove(string eventName)
    {
        if (string.IsNullOrWhiteSpace(eventName))
            return;

        _handlers.TryRemove(eventName, out _);
    }

    public bool Contains(string eventName) => _handlers.ContainsKey(eventName);

    public int Count(string eventName)
    {
        return _handlers.TryGetValue(eventName, out var list)
            ? LockedCount(list)
            : 0;
    }

    private static int LockedCount(List<Delegate> list)
    {
        lock (list)
            return list.Count;
    }

    /// <summary>触发事件：按注册顺序调用所有处理器。</summary>
    public void Invoke(string eventName, object? data)
    {
        if (string.IsNullOrWhiteSpace(eventName))
            return;

        if (!_handlers.TryGetValue(eventName, out var list))
            return;

        Delegate[] snapshot;
        lock (list)
            snapshot = [.. list];

        foreach (var handler in snapshot)
        {
            try
            {
                var parameterType = handler.Method.GetParameters() is { Length: > 0 } parameters
                    ? parameters[0].ParameterType
                    : typeof(object);

                var payload = ConvertPayload(data, parameterType);
                handler.DynamicInvoke(payload);
            }
            catch (Exception ex)
            {
                HandlerError?.Invoke(eventName, ex is TargetInvocationException { InnerException: { } inner } ? inner : ex);
            }
        }
    }

    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    private static object? ConvertPayload(object? data, Type targetType)
    {
        if (data is null)
            return targetType.IsValueType ? Activator.CreateInstance(targetType) : null;

        if (targetType.IsInstanceOfType(data))
            return data;

        return data switch
        {
            JsonElement je => JsonSerializer.Deserialize(je.GetRawText(), targetType, _jsonOptions),
            _ => JsonSerializer.Deserialize(JsonSerializer.Serialize(data, _jsonOptions), targetType, _jsonOptions)
        };
    }
}
