using LifeForEasy.Core.Developer;

namespace LifeForEasy.App.WinUI.Services;

/// <summary>
/// 社区教程与开发者模式的独立轻量偏好实现（暂不接入 AppServices / UserPreferences）。
/// 打包模式下读写 <see cref="Windows.Storage.ApplicationData.Current"/> 的 LocalSettings；
/// 非打包或访问异常时退化为进程内内存。键名见 <see cref="CommunityTutorialKeys"/>：
///   - Developer.ModeEnabled：开发者模式（默认 false）
///   - Module.CommunityTutorials：模块开关（存储默认 true，受开发者模式门控）
/// 后续由 lead 将这两个键并入 UserPreferences 后，可把 <see cref="Shared"/> 替换为统一偏好实例。
/// </summary>
public sealed class CommunityTutorialPreferences : IBooleanSettingsBackend
{
    private static readonly Lazy<CommunityTutorialPreferences> LazyShared = new(() => new CommunityTutorialPreferences());

    private static readonly Lazy<CommunityTutorialSettings> LazySharedSettings =
        new(() => new CommunityTutorialSettings(new CommunityTutorialStore(LazyShared.Value)));

    private readonly Dictionary<string, bool> _fallback = new(StringComparer.Ordinal);

    /// <summary>应用内共享实例（进程内单例）。</summary>
    public static CommunityTutorialPreferences Shared => LazyShared.Value;

    /// <summary>
    /// 应用内共享的开发者模式/模块状态对象。设置页的开发者模式入口流程与社区教程页都使用它，
    /// 这样同一进程内的状态变化会通过 <see cref="CommunityTutorialSettings.Changed"/> 同步。
    /// </summary>
    public static CommunityTutorialSettings SharedSettings => LazySharedSettings.Value;

    /// <inheritdoc />
    public bool TryGetBool(string key, out bool value)
    {
        ArgumentNullException.ThrowIfNull(key);
        try
        {
            var values = Windows.Storage.ApplicationData.Current.LocalSettings.Values;
            if (values.TryGetValue(key, out var raw) && raw is bool saved)
            {
                value = saved;
                return true;
            }

            if (_fallback.TryGetValue(key, out value))
            {
                return true;
            }

            value = false;
            return false;
        }
        catch (Exception)
        {
            // 非打包模式下 ApplicationData 不可用，走内存兜底。
            return _fallback.TryGetValue(key, out value);
        }
    }

    /// <inheritdoc />
    public void SetBool(string key, bool value)
    {
        ArgumentNullException.ThrowIfNull(key);
        try
        {
            var values = Windows.Storage.ApplicationData.Current.LocalSettings.Values;
            values[key] = value;
        }
        catch (Exception)
        {
            _fallback[key] = value;
        }
    }
}
