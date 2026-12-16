namespace Ddon.Desktop.Core.Bridge;

/// <summary>桥接服务描述：由 <see cref="IBridgeDispatcher.Describe"/> 返回，供前端生成调用面板/文档。</summary>
public sealed class BridgeServiceDescriptor
{
    /// <summary>前端调用时使用的服务名（[BridgeService(Name)] 或类型名）。</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>服务完整类型名。</summary>
    public string TypeName { get; init; } = string.Empty;

    public IReadOnlyList<BridgeMethodDescriptor> Methods { get; init; } = [];
}

/// <summary>桥接方法描述。</summary>
public sealed class BridgeMethodDescriptor
{
    /// <summary>前端调用时使用的方法名（[BridgeMethod(Name)] 或方法名）。</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>完整调用名：<c>service.method</c>。</summary>
    public string FullName { get; init; } = string.Empty;

    /// <summary>返回值类型（Task&lt;T&gt; 会被展开为 T）。</summary>
    public string ReturnType { get; init; } = "void";

    /// <summary>是否为异步方法（返回 Task / Task&lt;T&gt;）。</summary>
    public bool IsAsync { get; init; }

    public IReadOnlyList<BridgeParameterDescriptor> Parameters { get; init; } = [];
}

/// <summary>桥接方法参数描述。</summary>
public sealed class BridgeParameterDescriptor
{
    public string Name { get; init; } = string.Empty;

    public string Type { get; init; } = string.Empty;

    public bool Optional { get; init; }

    public string? DefaultValue { get; init; }
}
