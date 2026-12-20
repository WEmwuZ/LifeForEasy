using LifeForEasy.Core.Abstractions;
using LifeForEasy.Core.Tweaks.BuiltIn;

namespace LifeForEasy.Core.Elevation;

/// <summary>
/// 提权可执行的配置项白名单。
///
/// 这是提权助手的核心防线。仅校验 TweakId 不够：攻击者可以伪造一个合法 Id
/// 但把 RelativePath 改成任意位置。因此白名单同时登记每项的
/// 根键 + 相对路径 + 值名称，提权侧要求请求内容必须与之逐字段一致。
///
/// 规则：只有需要提权的项才应出现在这里。
/// </summary>
public static class ElevatedWhitelist
{
    /// <summary>一条白名单登记。</summary>
    public sealed record Entry(
        string TweakId,
        RegistryHive Hive,
        string RelativePath,
        string Name);

    private static readonly Dictionary<string, List<Entry>> Entries = BuildWhitelist();

    /// <summary>判断某个 Id 是否在白名单内。</summary>
    public static bool Contains(string tweakId)
        => !string.IsNullOrWhiteSpace(tweakId) && Entries.ContainsKey(tweakId);

    /// <summary>取白名单登记，不存在返回 null。</summary>
    public static Entry? Find(string tweakId)
        => Entries.TryGetValue(tweakId, out var entries) ? entries.FirstOrDefault() : null;

    /// <summary>取某个配置项登记的全部绑定位置（多值项按声明顺序）。</summary>
    public static IReadOnlyList<Entry> FindAll(string tweakId)
        => Entries.TryGetValue(tweakId, out var entries) ? entries : [];

    /// <summary>白名单内容快照，供诊断与测试。</summary>
    public static IReadOnlyCollection<string> Ids => Entries.Keys.ToList();

    /// <summary>白名单条目总数。</summary>
    public static int Count => Entries.Count;

    /// <summary>
    /// 校验一项请求是否与白名单登记完全一致。
    /// 任何字段不符都拒绝，防止"合法 Id + 伪造路径"的组合。
    /// </summary>
    public static bool Matches(string tweakId, RegistryHive hive, string relativePath, string name)
    {
        if (!Entries.TryGetValue(tweakId, out var entries))
        {
            return false;
        }

        return entries.Any(entry =>
            entry.Hive == hive
            && string.Equals(entry.RelativePath, relativePath, StringComparison.OrdinalIgnoreCase)
            && string.Equals(entry.Name, name, StringComparison.Ordinal));
    }

    private static Dictionary<string, List<Entry>> BuildWhitelist()
    {
        // 从内置目录筛出需要提权且有声明式绑定的项，
        // 新增深度项时白名单自动跟随，不需要手工同步两份清单。
        var catalog = BuiltInCatalog.Create();
        var result = new Dictionary<string, List<Entry>>(StringComparer.Ordinal);

        foreach (var tweak in catalog.All.Where(t => t.RequiresElevation))
        {
            if (tweak.Binding is null)
            {
                // 委托式深度项无法通过路径校验，不能进入提权白名单。
                continue;
            }

            if (!result.TryGetValue(tweak.Id, out var entries))
            {
                entries = [];
                result[tweak.Id] = entries;
            }

            foreach (var binding in tweak.AllBindings)
            {
                entries.Add(new Entry(tweak.Id, binding.Hive, binding.RelativePath, binding.Name));
            }
        }

        return result;
    }
}
