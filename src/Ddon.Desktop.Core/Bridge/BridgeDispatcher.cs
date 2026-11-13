using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using Ddon.Desktop.Core.Annotations;

namespace Ddon.Desktop.Core.Bridge;

public class BridgeDispatcher : IBridgeDispatcher
{
    private readonly IServiceProvider _serviceProvider;

    /// <summary>方法名 → 反射入口缓存；未找到时也缓存 null，避免每次调用都全量扫描程序集。</summary>
    private static readonly ConcurrentDictionary<string, BridgeReflection.MethodEntry?> _methods = new();

    public BridgeDispatcher(IServiceProvider serviceProvider)
    {
        _serviceProvider = serviceProvider;
    }

    public async Task<object?> DispatchAsync(string method, object? payload)
    {
        var entry = _methods.GetOrAdd(method, BridgeReflection.Find);

        if (entry is null)
            throw new InvalidOperationException($"Bridge method '{method}' not found");

        var service = _serviceProvider.GetService(entry.ServiceType)
            ?? throw new InvalidOperationException($"Service '{entry.ServiceType.Name}' not registered");

        var args = DeserializeArgs(entry.Method, payload);

        object? result;
        try
        {
            result = entry.Method.Invoke(service, args);
        }
        catch (TargetInvocationException tie)
        {
            throw tie.InnerException ?? tie;
        }

        if (result is not Task task)
            return result;

        await task;

        // 非泛型 Task 没有返回值，避免把内部的 VoidTaskResult 序列化成 {}
        var returnType = entry.Method.ReturnType;
        if (!returnType.IsGenericType)
            return null;

        var resultProperty = returnType.GetProperty("Result");
        return resultProperty?.GetValue(task);
    }

    public IReadOnlyList<BridgeServiceDescriptor> Describe() => BridgeReflection.Describe();

    private static object?[] DeserializeArgs(MethodInfo method, object? payload)
    {
        var parameters = method.GetParameters();
        if (parameters.Length == 0)
            return [];

        if (payload is null)
            return [.. parameters.Select(p => p.DefaultValue)];

        if (parameters.Length == 1)
        {
            var parameter = parameters[0];

            // 单参数且为简单类型时，允许前端传 { text: "..." } 形式的对象
            if (payload is JsonElement single &&
                single.ValueKind == JsonValueKind.Object &&
                IsSimpleType(parameter.ParameterType) &&
                TryGetProperty(single, parameter.Name!, out var property))
            {
                return [JsonSerializer.Deserialize(property.GetRawText(), parameter.ParameterType, _jsonOptions)];
            }

            var raw = RawValue(payload, parameter.ParameterType);
            return [raw];
        }

        if (payload is not JsonElement je)
            throw new InvalidOperationException("Multi-parameter methods require a JSON object payload");

        var args = new object?[parameters.Length];
        for (var i = 0; i < parameters.Length; i++)
        {
            var param = parameters[i];
            if (TryGetProperty(je, param.Name!, out var prop))
                args[i] = JsonSerializer.Deserialize(prop.GetRawText(), param.ParameterType, _jsonOptions);
            else
                args[i] = param.DefaultValue;
        }
        return args;
    }

    private static bool IsSimpleType(Type type)
    {
        var target = Nullable.GetUnderlyingType(type) ?? type;

        return target.IsPrimitive
               || target.IsEnum
               || target == typeof(string)
               || target == typeof(decimal)
               || target == typeof(DateTime)
               || target == typeof(DateTimeOffset)
               || target == typeof(TimeSpan)
               || target == typeof(Guid);
    }

    /// <summary>属性名匹配：先精确匹配，再忽略大小写，兼容前端 camelCase / PascalCase 两种写法。</summary>
    private static bool TryGetProperty(JsonElement element, string name, out JsonElement value)
    {
        if (element.TryGetProperty(name, out value))
            return true;

        foreach (var property in element.EnumerateObject())
        {
            if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static object? RawValue(object? value, Type targetType)
    {
        switch (value)
        {
            case null:
                return null;
            case JsonElement je:
                return JsonSerializer.Deserialize(je.GetRawText(), targetType, _jsonOptions);
        }

        if (targetType.IsInstanceOfType(value))
            return value;
        return JsonSerializer.Deserialize(JsonSerializer.Serialize(value), targetType, _jsonOptions);
    }

    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);
}
