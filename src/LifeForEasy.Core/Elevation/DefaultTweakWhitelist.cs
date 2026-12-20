using LifeForEasy.Core.Abstractions;
using LifeForEasy.Core.Tweaks;
using LifeForEasy.Core.Tweaks.BuiltIn;

namespace LifeForEasy.Core.Elevation;

/// <summary>
/// 默认优化项（安全区）的提权白名单。
///
/// 优化功能页的默认项不再由主进程直接写 HKCU，而是与深度项一样交给
/// 已提权的提权助手在同一进程中完成注册表写入与快照落库。
/// 该白名单从内置目录自动生成：只包含「不需要管理员权限且具备声明式绑定」的项，
/// 提权侧仍要求 Hive / 路径 / 名称逐字段一致，防止合法 Id 搭配伪造路径。
/// </summary>
public static class DefaultTweakWhitelist
{
    private static readonly Dictionary<string, List<Entry>> Entries = Build();

    /// <summary>白名单条目：配置项 Id + 绑定位置。</summary>
    public sealed record Entry(
        string TweakId,
        RegistryHive Hive,
        string RelativePath,
        string Name);

    /// <summary>判断是否为登记在册的默认项。</summary>
    public static bool Contains(string tweakId)
        => !string.IsNullOrWhiteSpace(tweakId) && Entries.ContainsKey(tweakId);

    /// <summary>校验请求的根键 / 路径 / 名称是否与目录登记一致。</summary>
    public static bool Matches(string tweakId, RegistryHive hive, string relativePath, string name)
        => Entries.TryGetValue(tweakId, out var entries)
           && entries.Any(entry =>
               entry.Hive == hive
               && string.Equals(entry.RelativePath, relativePath, StringComparison.OrdinalIgnoreCase)
               && string.Equals(entry.Name, name, StringComparison.Ordinal));

    /// <summary>取某个配置项登记的全部绑定位置（多值项按声明顺序）。</summary>
    public static IReadOnlyList<Entry> FindAll(string tweakId)
        => Entries.TryGetValue(tweakId, out var entries) ? entries : [];

    /// <summary>取首个登记位置（单值项即其唯一位置）。</summary>
    public static Entry? Find(string tweakId)
        => Entries.TryGetValue(tweakId, out var entries) ? entries.FirstOrDefault() : null;

    /// <summary>白名单中的全部 Id，供诊断与测试使用。</summary>
    public static IReadOnlyCollection<string> Ids => Entries.Keys.ToList();

    private static Dictionary<string, List<Entry>> Build()
    {
        var catalog = BuiltInCatalog.Create();
        var result = new Dictionary<string, List<Entry>>(StringComparer.Ordinal);

        foreach (var tweak in catalog.All.Where(t =>
                     !t.RequiresElevation && t.Binding is not null && t.Risk != RiskLevel.Deep))
        {
            if (!result.TryGetValue(tweak.Id, out var entries))
            {
                entries = [];
                result[tweak.Id] = entries;
            }

            // 多值绑定项（如完整右键菜单）的每一个值都必须单独登记，提权侧逐条校验。
            foreach (var binding in tweak.AllBindings)
            {
                entries.Add(new Entry(tweak.Id, binding.Hive, binding.RelativePath, binding.Name));
            }
        }

        return result;
    }
}
