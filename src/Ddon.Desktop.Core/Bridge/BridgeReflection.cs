using System.Reflection;
using Ddon.Desktop.Core.Annotations;

namespace Ddon.Desktop.Core.Bridge;

/// <summary>
/// 桥接反射扫描：把 [BridgeService] / [BridgeMethod] 的约定集中在一处，
/// 供 <see cref="BridgeDispatcher"/>（调用）与前端自省（Describe）共用。
/// </summary>
internal static class BridgeReflection
{
    internal sealed record ServiceEntry(Type ServiceType, string ServiceName);

    internal sealed record MethodEntry(Type ServiceType, string ServiceName, MethodInfo Method, string MethodName);

    /// <summary>扫描所有已加载程序集中的桥接服务。</summary>
    public static IEnumerable<ServiceEntry> GetServices()
    {
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (assembly.IsDynamic)
                continue;

            Type[] types;
            try
            {
                types = assembly.GetExportedTypes();
            }
            catch
            {
                continue;
            }

            foreach (var type in types)
            {
                var attribute = type.GetCustomAttribute<BridgeServiceAttribute>();
                if (attribute is null)
                    continue;

                yield return new ServiceEntry(type, attribute.Name ?? type.Name);
            }
        }
    }

    /// <summary>枚举服务中带 [BridgeMethod] 的公开实例方法。</summary>
    public static IEnumerable<(MethodInfo Method, string Name)> GetMethods(Type serviceType)
    {
        foreach (var method in serviceType.GetMethods(BindingFlags.Public | BindingFlags.Instance))
        {
            // 跳过属性访问器与 object 自带方法
            if (method.IsSpecialName || method.DeclaringType == typeof(object))
                continue;

            var attribute = method.GetCustomAttribute<BridgeMethodAttribute>();
            if (attribute is null)
                continue;

            // 未显式指定 Name 时默认使用 camelCase，与前端调用/文档保持一致
            yield return (method, attribute.Name ?? ToCamelCase(method.Name));
        }
    }

    private static string ToCamelCase(string name)
    {
        if (string.IsNullOrEmpty(name) || char.IsLower(name[0]))
            return name;

        return char.ToLowerInvariant(name[0]) + name[1..];
    }

    /// <summary>按 <c>service.method</c> 或 <c>method</c> 查找桥接方法。</summary>
    public static MethodEntry? Find(string fullName)
    {
        if (string.IsNullOrWhiteSpace(fullName))
            return null;

        string? serviceFilter = null;
        string methodFilter;

        var dot = fullName.IndexOf('.');
        if (dot > 0)
        {
            serviceFilter = fullName[..dot];
            methodFilter = fullName[(dot + 1)..];
        }
        else
        {
            methodFilter = fullName;
        }

        foreach (var service in GetServices())
        {
            if (serviceFilter is not null &&
                !service.ServiceName.Equals(serviceFilter, StringComparison.OrdinalIgnoreCase))
                continue;

            foreach (var (method, methodName) in GetMethods(service.ServiceType))
            {
                if (methodName.Equals(methodFilter, StringComparison.OrdinalIgnoreCase))
                    return new MethodEntry(service.ServiceType, service.ServiceName, method, methodName);
            }
        }

        return null;
    }

    /// <summary>生成全部桥接服务描述。</summary>
    public static IReadOnlyList<BridgeServiceDescriptor> Describe()
    {
        // 同一服务名可能被多个类型占用（如多个程序集），按服务名合并
        var services = new Dictionary<string, (Type Type, List<BridgeMethodDescriptor> Methods)>(
            StringComparer.OrdinalIgnoreCase);

        foreach (var service in GetServices())
        {
            if (!services.TryGetValue(service.ServiceName, out var bucket))
            {
                bucket = (service.ServiceType, []);
                services[service.ServiceName] = bucket;
            }

            foreach (var (method, methodName) in GetMethods(service.ServiceType))
            {
                if (bucket.Methods.Any(m => m.Name.Equals(methodName, StringComparison.OrdinalIgnoreCase)))
                    continue;

                bucket.Methods.Add(DescribeMethod(service.ServiceName, method, methodName));
            }
        }

        return [.. services
            .OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .Select(pair => new BridgeServiceDescriptor
            {
                Name = pair.Key,
                TypeName = pair.Value.Type.FullName ?? pair.Value.Type.Name,
                Methods = pair.Value.Methods.OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToList()
            })];
    }

    private static BridgeMethodDescriptor DescribeMethod(string serviceName, MethodInfo method, string methodName)
    {
        var returnType = method.ReturnType;
        var isAsync = typeof(Task).IsAssignableFrom(returnType);

        if (isAsync)
        {
            returnType = returnType.IsGenericType ? returnType.GetGenericArguments()[0] : typeof(void);
        }

        return new BridgeMethodDescriptor
        {
            Name = methodName,
            FullName = $"{serviceName}.{methodName}",
            ReturnType = FriendlyName(returnType),
            IsAsync = isAsync,
            Parameters = [.. method.GetParameters().Select(parameter => new BridgeParameterDescriptor
            {
                Name = parameter.Name ?? string.Empty,
                Type = FriendlyName(parameter.ParameterType),
                Optional = parameter.IsOptional,
                DefaultValue = parameter.IsOptional
                    ? parameter.DefaultValue?.ToString()
                    : null
            })]
        };
    }

    /// <summary>把类型转换为便于前端展示的短名称。</summary>
    public static string FriendlyName(Type type)
    {
        if (type == typeof(void))
            return "void";
        if (type == typeof(string))
            return "string";
        if (type == typeof(bool))
            return "bool";
        if (type == typeof(int))
            return "int";
        if (type == typeof(long))
            return "long";
        if (type == typeof(double))
            return "double";
        if (type == typeof(decimal))
            return "decimal";
        if (type == typeof(DateTime))
            return "DateTime";

        var underlying = Nullable.GetUnderlyingType(type);
        if (underlying is not null)
            return $"{FriendlyName(underlying)}?";

        if (type.IsArray)
            return $"{FriendlyName(type.GetElementType()!)}[]";

        if (type.IsGenericType)
        {
            var name = type.Name;
            var tick = name.IndexOf('`');
            if (tick > 0)
                name = name[..tick];

            var arguments = string.Join(", ", type.GetGenericArguments().Select(FriendlyName));
            return $"{name}<{arguments}>";
        }

        return type.Name;
    }
}
