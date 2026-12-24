using System.Text.Json;

namespace Ddon.Plc.Core.Configuration;

/// <summary>
/// 点位地址配置文件加载器。支持两种格式：
/// 1) { "points": { "点位名": "DB6010.DBD540" } }
/// 2) { "点位名": "DB6010.DBD540" }
/// </summary>
public static class PlcAddressConfigLoader
{
    /// <summary>将相对路径解析为基于程序运行目录的绝对路径；传入绝对路径时直接规范化返回。</summary>
    /// <param name="path">配置文件路径（相对或绝对）。</param>
    /// <returns>规范化后的绝对路径。</returns>
    public static string ResolvePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("配置路径不能为空", nameof(path));
        return Path.IsPathRooted(path) ? Path.GetFullPath(path) : Path.GetFullPath(path, AppContext.BaseDirectory);
    }

    /// <summary>加载点位地址配置文件，返回“点位名称 -&gt; 西门子地址”的映射。</summary>
    /// <param name="path">配置文件路径；为空时不加载并返回空映射。</param>
    /// <param name="requireExists">为 true 时，未提供路径或文件不存在会抛出异常；为 false 时返回空映射。</param>
    /// <returns>大小写不敏感的点位地址映射。</returns>
    public static IReadOnlyDictionary<string, string> Load(string? path, bool requireExists = false)
    {
        // 使用大小写不敏感的比较器，便于点位名不区分大小写匹配
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(path))
        {
            if (requireExists) throw new ArgumentException("未指定点位地址配置文件路径", nameof(path));
            return result;
        }

        var fullPath = ResolvePath(path);
        if (!File.Exists(fullPath))
        {
            if (requireExists) throw new FileNotFoundException($"未找到点位地址配置文件：{fullPath}", fullPath);
            return result;
        }

        // 允许配置文件中出现注释和尾随逗号，方便手工维护
        using var stream = File.OpenRead(fullPath);
        using var doc = JsonDocument.Parse(stream, new JsonDocumentOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        });

        if (doc.RootElement.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException($"点位地址配置文件格式错误（根节点必须为对象）：{fullPath}");

        // 兼容两种格式：{ "points": { ... } } 与直接平铺的 { "点位名": "地址" }
        JsonElement pointsElement = doc.RootElement;
        if (doc.RootElement.TryGetProperty("points", out var points) && points.ValueKind == JsonValueKind.Object)
            pointsElement = points;

        // 仅收集值为非空字符串的条目，忽略其他类型和空值
        foreach (var prop in pointsElement.EnumerateObject())
        {
            if (prop.Value.ValueKind != JsonValueKind.String) continue;
            var address = prop.Value.GetString();
            if (string.IsNullOrWhiteSpace(address)) continue;
            result[prop.Name] = address.Trim();
        }

        return result;
    }
}
