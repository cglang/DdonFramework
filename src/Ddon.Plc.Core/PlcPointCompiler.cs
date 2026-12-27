using System.Globalization;
using System.Reflection;
using System.Text;
using Ddon.Plc.Core.Attributes;

namespace Ddon.Plc.Core;

/// <summary>
/// 点位编译器：解析镜像类型上的 [PlcPoint] 特性，执行协议无关校验，
/// 并借助传输层提供的 <see cref="IPlcAddressParser"/> 完成协议地址解析。
/// </summary>
internal static class PlcPointCompiler
{
    static PlcPointCompiler()
    {
        // 注册代码页编码提供程序，使其支持 GBK 等非内置编码
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    /// <summary>编译指定镜像类型的所有点位属性。</summary>
    /// <param name="mirrorType">镜像类型。</param>
    /// <param name="addressConfig">点位名称到实际地址的映射配置。</param>
    /// <param name="addressParser">协议地址解析器。</param>
    /// <returns>以属性名为键的点位描述字典（大小写不敏感）。</returns>
    public static Dictionary<string, PlcPointDescriptor> Compile(
        Type mirrorType,
        IReadOnlyDictionary<string, string> addressConfig,
        IPlcAddressParser addressParser)
    {
        ArgumentNullException.ThrowIfNull(addressParser);

        var result = new Dictionary<string, PlcPointDescriptor>(StringComparer.OrdinalIgnoreCase);
        // 获取所有公开实例属性并逐一检查是否标注了 [PlcPoint]
        var properties = mirrorType.GetProperties(BindingFlags.Public | BindingFlags.Instance);

        foreach (var property in properties)
        {
            var attribute = property.GetCustomAttribute<PlcPointAttribute>(inherit: true);
            if (attribute is null) continue;

            // 普通点位属性必须可读可写；PlcPoint<T> 包裹属性只需 get（写入走 WriteAsync）
            var isWrapper = IsPlcPointWrapper(property.PropertyType);
            if (property.GetMethod is null || (!isWrapper && property.SetMethod is null))
                throw new InvalidOperationException($"点位属性 {mirrorType.Name}.{property.Name} 必须具有 get 访问器（普通属性还需 set）。");

            if (string.IsNullOrWhiteSpace(attribute.Address))
                throw new InvalidOperationException($"点位属性 {mirrorType.Name}.{property.Name} 的 Address 不能为空。");

            var rawAddress = attribute.Address.Trim();
            // 若配置中存在同名映射则使用映射地址，否则直接使用特性中的地址
            var resolvedAddress = addressConfig.TryGetValue(rawAddress, out var mapped) && !string.IsNullOrWhiteSpace(mapped)
                ? mapped.Trim()
                : rawAddress;

            var valueType = GetValueType(property.PropertyType);
            var length = GetPointLength(property, attribute);
            // 协议无关的类型/长度校验已在上方完成，协议地址语法与类型匹配由具体协议的解析器负责
            var parsed = addressParser.Parse(resolvedAddress, valueType, length);
            // 非字符串类型不需要编码，统一置为 ASCII 占位
            var encoding = ResolveEncoding(property, attribute);

            var descriptor = new PlcPointDescriptor
            {
                Property = property,
                PropertyName = property.Name,
                PropertyType = valueType,
                ConfigKey = rawAddress,
                ResolvedAddress = resolvedAddress,
                Area = parsed.Area,
                ByteOffset = parsed.ByteOffset,
                BitIndex = parsed.IsBit ? parsed.BitIndex : 0,
                IsBit = parsed.IsBit,
                Length = length,
                StringEncoding = encoding,
                Description = attribute.Description,
                ChangeHandlers = CompileChangeHandlers(mirrorType, property),
            };

            result[property.Name] = descriptor;
        }

        if (result.Count == 0)
            throw new InvalidOperationException($"类型 {mirrorType.Name} 未定义任何 [PlcPoint] 点位属性。");

        return result;
    }

    /// <summary>编译点位属性上的 [PlcOnChanged] 处理方法并校验签名。</summary>
    private static IReadOnlyList<PlcPointChangeHandlerDescriptor> CompileChangeHandlers(
        Type mirrorType,
        PropertyInfo property)
    {
        var attributes = property.GetCustomAttributes<PlcOnChangedAttribute>(inherit: true).ToList();
        if (attributes.Count == 0) return [];

        var result = new List<PlcPointChangeHandlerDescriptor>(attributes.Count);
        foreach (var attribute in attributes)
        {
            if (string.IsNullOrWhiteSpace(attribute.MethodName))
                throw new InvalidOperationException(
                    $"点位属性 {mirrorType.Name}.{property.Name} 的 PlcOnChanged 处理方法名不能为空。");

            var methods = mirrorType
                .GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .Where(x => string.Equals(x.Name, attribute.MethodName, StringComparison.Ordinal))
                .ToList();
            if (methods.Count == 0)
                throw new InvalidOperationException(
                    $"点位属性 {mirrorType.Name}.{property.Name} 绑定的变化处理方法 {attribute.MethodName} 不存在（必须是当前类的实例方法）。");
            if (methods.Count > 1)
                throw new InvalidOperationException(
                    $"点位属性 {mirrorType.Name}.{property.Name} 绑定的变化处理方法 {attribute.MethodName} 存在多个同名方法，请避免重载。");

            var method = methods[0];
            if (method.IsGenericMethodDefinition)
                throw new InvalidOperationException(
                    $"点位属性 {mirrorType.Name}.{property.Name} 绑定的变化处理方法 {attribute.MethodName} 不能是泛型方法。");

            var signature = ValidateChangeHandlerSignature(mirrorType, property, method);
            object? targetValue = null;
            if (attribute.Trigger == PlcChangeTrigger.RisingTo)
            {
                if (attribute.TargetValue is null)
                    throw new InvalidOperationException(
                        $"点位属性 {mirrorType.Name}.{property.Name} 的 PlcOnChanged Trigger=RisingTo 时必须指定 TargetValue。");
                targetValue = ConvertTargetValue(attribute.TargetValue, GetValueType(property.PropertyType), mirrorType, property);
            }

            result.Add(new PlcPointChangeHandlerDescriptor
            {
                MethodName = method.Name,
                Method = method,
                Trigger = attribute.Trigger,
                TargetValue = targetValue,
                Signature = signature,
                TriggerOnInitialScan = attribute.TriggerOnInitialScan,
            });
        }

        return result;
    }

    private static PlcChangeHandlerSignature ValidateChangeHandlerSignature(
        Type mirrorType,
        PropertyInfo property,
        MethodInfo method)
    {
        var returnType = method.ReturnType;
        if (returnType != typeof(void) && returnType != typeof(Task) && returnType != typeof(ValueTask))
            throw new InvalidOperationException(
                $"点位属性 {mirrorType.Name}.{property.Name} 绑定的变化处理方法 {method.Name} 返回类型必须为 void / Task / ValueTask，当前为 {returnType.Name}。");

        var parameters = method.GetParameters();
        if (parameters.Any(x => x.IsOut || x.ParameterType.IsByRef))
            throw new InvalidOperationException(
                $"点位属性 {mirrorType.Name}.{property.Name} 绑定的变化处理方法 {method.Name} 不支持 out/ref 参数。");

        var valueType = GetValueType(property.PropertyType);
        if (parameters.Length == 0)
            return PlcChangeHandlerSignature.None;
        if (parameters.Length == 1 && parameters[0].ParameterType == valueType)
            return PlcChangeHandlerSignature.NewValue;
        if (parameters.Length == 2 && parameters[0].ParameterType == valueType && parameters[1].ParameterType == valueType)
            return PlcChangeHandlerSignature.OldAndNew;
        if (parameters.Length == 3 && parameters[0].ParameterType == valueType && parameters[1].ParameterType == valueType
            && parameters[2].ParameterType == typeof(CancellationToken))
            return PlcChangeHandlerSignature.OldNewAndToken;

        throw new InvalidOperationException(
            $"点位属性 {mirrorType.Name}.{property.Name} 绑定的变化处理方法 {method.Name} 签名不支持。支持：" +
            $"M()、M({valueType.Name} newValue)、M({valueType.Name} oldValue, {valueType.Name} newValue)、" +
            $"M({valueType.Name} oldValue, {valueType.Name} newValue, CancellationToken)" +
            "（返回 void / Task / ValueTask）。");
    }

    private static object? ConvertTargetValue(
        object raw,
        Type targetType,
        Type mirrorType,
        PropertyInfo property)
    {
        if (targetType == typeof(bool))
        {
            if (raw is bool boolValue) return boolValue;
            if (raw is string text && bool.TryParse(text, out var parsed)) return parsed;
            throw new InvalidOperationException(
                $"点位属性 {mirrorType.Name}.{property.Name} 的 PlcOnChanged TargetValue 无法转换为 Boolean。");
        }

        if (targetType == typeof(string)) return raw.ToString();
        if (targetType == typeof(byte[]))
            throw new InvalidOperationException(
                $"点位属性 {mirrorType.Name}.{property.Name} 为 byte[] 类型，PlcOnChanged TargetValue 不支持字节数组目标值，请使用 AnyChange。");

        try
        {
            if (targetType == typeof(byte)) return Convert.ToByte(raw, CultureInfo.InvariantCulture);
            if (targetType == typeof(sbyte)) return Convert.ToSByte(raw, CultureInfo.InvariantCulture);
            if (targetType == typeof(short)) return Convert.ToInt16(raw, CultureInfo.InvariantCulture);
            if (targetType == typeof(ushort)) return Convert.ToUInt16(raw, CultureInfo.InvariantCulture);
            if (targetType == typeof(int)) return Convert.ToInt32(raw, CultureInfo.InvariantCulture);
            if (targetType == typeof(uint)) return Convert.ToUInt32(raw, CultureInfo.InvariantCulture);
            if (targetType == typeof(long)) return Convert.ToInt64(raw, CultureInfo.InvariantCulture);
            if (targetType == typeof(ulong)) return Convert.ToUInt64(raw, CultureInfo.InvariantCulture);
            if (targetType == typeof(float)) return Convert.ToSingle(raw, CultureInfo.InvariantCulture);
            if (targetType == typeof(double)) return Convert.ToDouble(raw, CultureInfo.InvariantCulture);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                $"点位属性 {mirrorType.Name}.{property.Name} 的 PlcOnChanged TargetValue（{raw}）无法转换为点位类型 {targetType.Name}。", ex);
        }

        throw new InvalidOperationException(
            $"点位属性 {mirrorType.Name}.{property.Name} 的 PlcOnChanged TargetValue 不支持点位类型 {targetType.Name}。");
    }

    /// <summary>判断属性类型是否为 PlcPoint&lt;T&gt; 包裹类型。</summary>
    private static bool IsPlcPointWrapper(Type propertyType)
        => propertyType.IsGenericType && propertyType.GetGenericTypeDefinition() == typeof(PlcPoint<>);

    /// <summary>取得点位的值类型：PlcPoint&lt;T&gt; 返回 T，其它类型原样返回。</summary>
    private static Type GetValueType(Type propertyType)
        => IsPlcPointWrapper(propertyType) ? propertyType.GetGenericArguments()[0] : propertyType;

    /// <summary>根据属性类型和特性配置计算点位占用的字节长度（协议无关）。</summary>
    private static int GetPointLength(PropertyInfo property, PlcPointAttribute attribute)
    {
        var type = GetValueType(property.PropertyType);
        if (type == typeof(bool)) return 1;
        if (type == typeof(byte) || type == typeof(sbyte)) return 1;
        if (type == typeof(short) || type == typeof(ushort)) return 2;
        if (type == typeof(int) || type == typeof(uint) || type == typeof(float)) return 4;
        if (type == typeof(long) || type == typeof(ulong) || type == typeof(double)) return 8;

        if (type == typeof(string) || type == typeof(byte[]))
        {
            if (attribute.Length <= 0)
                throw new InvalidOperationException($"点位属性 {property.DeclaringType?.Name}.{property.Name} 为 {type.Name} 类型，必须指定 Length 长度。");
            return attribute.Length;
        }

        throw new NotSupportedException(
            $"点位属性 {property.DeclaringType?.Name}.{property.Name} 的类型 {type.Name} 不受支持（地址：{attribute.Address}）。" +
            "支持 bool/byte/sbyte/short/ushort/int/uint/long/ulong/float/double/string/byte[]。");
    }

    /// <summary>解析字符串点位的字符编码，支持常见编码别名与 .NET 编码名。</summary>
    private static Encoding ResolveEncoding(PropertyInfo property, PlcPointAttribute attribute)
    {
        if (GetValueType(property.PropertyType) != typeof(string))
            // 非字符串点位无需编码
            return Encoding.ASCII;

        var name = string.IsNullOrWhiteSpace(attribute.Encoding) ? "ASCII" : attribute.Encoding.Trim();
        // 将编码名规范化（去除分隔符并转大写），以便兼容各种写法
        var normalized = name.Replace("-", string.Empty).Replace("_", string.Empty).ToUpperInvariant();
        switch (normalized)
        {
            case "UTF8": return Encoding.UTF8;
            case "ASCII": return Encoding.ASCII;
            case "UNICODE":
            case "UTF16":
            case "UTF16LE": return Encoding.Unicode;
            case "BIGENDIANUNICODE":
            case "UTF16BE": return Encoding.BigEndianUnicode;
            case "UTF32": return Encoding.UTF32;
            case "LATIN1":
            case "ISO88591": return Encoding.Latin1;
        }

        try
        {
            // 尝试交由 .NET 编码注册表解析（如 GBK、GB2312 等代码页）
            return Encoding.GetEncoding(name);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                $"点位属性 {property.DeclaringType?.Name}.{property.Name} 的字符串编码无效：{name}", ex);
        }
    }
}
