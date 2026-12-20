using LifeForEasy.Core.Developer;

namespace LifeForEasy.Core.Community;

/// <summary>教程内容来源抽象。当前实现是本地预设；未来可替换为纯数据内容包来源。</summary>
public interface ICommunityTutorialSource
{
    /// <summary>读取全部教程条目。</summary>
    IReadOnlyList<CommunityTutorialItem> Load();
}

/// <summary>离线预设内容来源；没有任何网络访问，仅返回内置示例。</summary>
public sealed class PresetCommunityTutorialSource : ICommunityTutorialSource
{
    public IReadOnlyList<CommunityTutorialItem> Load() => CommunityTutorialPresets.CreateAll();
}

/// <summary>
/// 带开发者门控的延迟加载器。
/// 非开发者模式或模块关闭时，<see cref="LoadIfAvailable"/> 直接返回 false，
/// 永远不调用 <see cref="ICommunityTutorialSource.Load"/>，并清空此前已加载的条目。
/// 只有 <see cref="CommunityTutorialSettings.IsModuleAvailable"/> 为 true 时才读取一次并缓存，
/// 再次进入同一可用状态不会重复读取。
/// </summary>
public sealed class CommunityTutorialLoader
{
    private static readonly IReadOnlyList<CommunityTutorialItem> EmptyItems = Array.Empty<CommunityTutorialItem>();

    private readonly ICommunityTutorialSource _source;
    private readonly CommunityTutorialSettings _settings;
    private bool _attached;
    private IReadOnlyList<CommunityTutorialItem> _items = EmptyItems;

    public CommunityTutorialLoader(ICommunityTutorialSource source, CommunityTutorialSettings settings)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(settings);
        _source = source;
        _settings = settings;
        Attach();
    }

    /// <summary>当前已加载的条目；未加载或不可用时为空。</summary>
    public IReadOnlyList<CommunityTutorialItem> Items => _items;

    /// <summary>是否已成功加载并缓存内容。</summary>
    public bool HasLoaded { get; private set; }

    /// <summary>
    /// 仅在开发者模式且模块启用时加载。返回当前是否可用；
    /// 不可用时不读取数据源、不实例化教程数据，并卸载已加载内容。
    /// </summary>
    public bool LoadIfAvailable()
    {
        // 重新确保订阅：若此前 Detach 过（如页面离开），再次使用时恢复自动卸载能力。
        Attach();

        if (!_settings.IsModuleAvailable)
        {
            Clear();
            return false;
        }

        if (HasLoaded)
        {
            return true;
        }

        var loaded = _source.Load() ?? EmptyItems;
        _items = Array.AsReadOnly(loaded.ToArray());
        HasLoaded = true;
        return true;
    }

    /// <summary>清空已加载内容；不访问数据源。</summary>
    public void Clear()
    {
        _items = EmptyItems;
        HasLoaded = false;
    }

    /// <summary>取消对设置变化的订阅；之后退出开发者模式时不会再收到自动卸载通知。</summary>
    public void Detach()
    {
        if (_attached)
        {
            _settings.Changed -= OnSettingsChanged;
            _attached = false;
        }
    }

    private void Attach()
    {
        if (!_attached)
        {
            _settings.Changed += OnSettingsChanged;
            _attached = true;
        }
    }

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        // 一旦开发者模式关闭或模块关闭，立即卸载已加载的内容，不等到下一次显式加载。
        if (!_settings.IsModuleAvailable)
        {
            Clear();
        }
    }
}
