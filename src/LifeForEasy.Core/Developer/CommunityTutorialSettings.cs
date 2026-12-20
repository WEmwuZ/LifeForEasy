namespace LifeForEasy.Core.Developer;

/// <summary>社区教程所需的布尔偏好键与默认值；后续集成 UserPreferences 时沿用这些键。</summary>
public static class CommunityTutorialKeys
{
    /// <summary>开发者模式开关（默认关闭）。</summary>
    public const string DeveloperMode = "Developer.ModeEnabled";

    /// <summary>社区教程模块开关（存储默认开启；实际生效受开发者模式门控）。</summary>
    public const string Module = "Module.CommunityTutorials";

    /// <summary>开发者模式默认值：关闭，入口与模块均隐藏。</summary>
    public const bool DefaultDeveloperModeEnabled = false;

    /// <summary>
    /// 社区教程模块开关的默认存储值：开启。
    /// 它只表示“进入开发者模式后默认可用”；非开发者模式下仍由门控强制隐藏/不可用。
    /// </summary>
    public const bool DefaultModuleEnabled = true;
}

/// <summary>开发者模式与社区教程模块开关的读写契约（持久化由后端实现）。</summary>
public interface ICommunityTutorialStore
{
    /// <summary>开发者模式是否已开启。</summary>
    bool DeveloperModeEnabled { get; set; }

    /// <summary>社区教程模块开关的存储值（不包含开发者模式门控）。</summary>
    bool CommunityTutorialModuleEnabled { get; set; }
}

/// <summary>最小键值布尔存储后端；App.WinUI 用 ApplicationData + 内存兜底实现，测试用内存字典实现。</summary>
public interface IBooleanSettingsBackend
{
    /// <summary>尝试读取指定键的布尔值；键不存在时返回 false。</summary>
    bool TryGetBool(string key, out bool value);

    /// <summary>写入指定键的布尔值。</summary>
    void SetBool(string key, bool value);
}

/// <summary>
/// 社区教程的持久化映射：把开发者模式与模块开关读写到 <see cref="IBooleanSettingsBackend"/>，
/// 缺省时返回 <see cref="CommunityTutorialKeys"/> 中的默认值。不直接接触 ApplicationData/注册表。
/// </summary>
public sealed class CommunityTutorialStore : ICommunityTutorialStore
{
    private readonly IBooleanSettingsBackend _backend;

    public CommunityTutorialStore(IBooleanSettingsBackend backend)
    {
        ArgumentNullException.ThrowIfNull(backend);
        _backend = backend;
    }

    /// <inheritdoc />
    public bool DeveloperModeEnabled
    {
        get => _backend.TryGetBool(CommunityTutorialKeys.DeveloperMode, out var value)
            ? value
            : CommunityTutorialKeys.DefaultDeveloperModeEnabled;
        set => _backend.SetBool(CommunityTutorialKeys.DeveloperMode, value);
    }

    /// <inheritdoc />
    public bool CommunityTutorialModuleEnabled
    {
        get => _backend.TryGetBool(CommunityTutorialKeys.Module, out var value)
            ? value
            : CommunityTutorialKeys.DefaultModuleEnabled;
        set => _backend.SetBool(CommunityTutorialKeys.Module, value);
    }
}

/// <summary>
/// 开发者模式与社区教程模块的有效状态。
/// 核心规则：<see cref="IsModuleAvailable"/> = 开发者模式已开启 且 模块开关已开启。
/// 退出开发者模式不会改写已保存的模块开关，只是让模块重新不可用；再次进入后恢复用户之前的选择。
/// </summary>
public sealed class CommunityTutorialSettings
{
    private readonly ICommunityTutorialStore _store;

    public CommunityTutorialSettings(ICommunityTutorialStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
    }

    /// <summary>开发者模式或模块开关发生变化时触发（仅在值确实变化时）。</summary>
    public event EventHandler? Changed;

    /// <summary>开发者模式状态（持久化）。</summary>
    public bool DeveloperModeEnabled
    {
        get => _store.DeveloperModeEnabled;
        set
        {
            if (_store.DeveloperModeEnabled == value)
            {
                return;
            }

            _store.DeveloperModeEnabled = value;
            OnChanged();
        }
    }

    /// <summary>社区教程模块开关的存储值（持久化）。</summary>
    public bool CommunityTutorialModuleEnabled
    {
        get => _store.CommunityTutorialModuleEnabled;
        set
        {
            if (_store.CommunityTutorialModuleEnabled == value)
            {
                return;
            }

            _store.CommunityTutorialModuleEnabled = value;
            OnChanged();
        }
    }

    /// <summary>模块当前是否真正可用：仅开发者模式且模块启用时为 true。</summary>
    public bool IsModuleAvailable => DeveloperModeEnabled && CommunityTutorialModuleEnabled;

    /// <summary>进入开发者模式并持久化。</summary>
    public void EnterDeveloperMode() => DeveloperModeEnabled = true;

    /// <summary>退出开发者模式并持久化；模块开关的存储值保持不变。</summary>
    public void ExitDeveloperMode() => DeveloperModeEnabled = false;

    /// <summary>设置社区教程模块开关并持久化。</summary>
    public void SetCommunityTutorialModuleEnabled(bool enabled) => CommunityTutorialModuleEnabled = enabled;

    private void OnChanged() => Changed?.Invoke(this, EventArgs.Empty);
}
