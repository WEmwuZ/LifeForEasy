using LifeForEasy.Core.Community;
using LifeForEasy.Core.Developer;
using Xunit;

namespace LifeForEasy.Tests;

/// <summary>
/// 新增-2：社区教程骨架的后端测试。
/// 覆盖：默认隐藏/不可用、非开发者模式不读取数据源、三类预设内容字段完整且带预设标记、
/// 模块开关持久化与“仅开发者模式下启用”的规则、退出开发者模式后的卸载与恢复。
/// 全部使用内存存储与可计数的假数据源，不启动应用、不联网、不接触真实 ApplicationData。
/// </summary>
public sealed class CommunityTutorialTests
{
    /// <summary>可计数的内存键值后端。</summary>
    private sealed class InMemoryBoolBackend : IBooleanSettingsBackend
    {
        private readonly Dictionary<string, bool> _values;

        public InMemoryBoolBackend(Dictionary<string, bool>? shared = null)
            => _values = shared ?? new Dictionary<string, bool>(StringComparer.Ordinal);

        public bool TryGetBool(string key, out bool value) => _values.TryGetValue(key, out value);

        public void SetBool(string key, bool value)
        {
            _values[key] = value;
            Writes.Add((key, value));
        }

        public List<(string Key, bool Value)> Writes { get; } = [];

        public bool Contains(string key) => _values.ContainsKey(key);

        public int Count => _values.Count;
    }

    /// <summary>记录 Load 调用次数的假数据源；未被调用时 LoadCount 为 0。</summary>
    private sealed class CountingTutorialSource : ICommunityTutorialSource
    {
        private readonly IReadOnlyList<CommunityTutorialItem> _items;

        public CountingTutorialSource(IReadOnlyList<CommunityTutorialItem>? items = null)
            => _items = items ?? CommunityTutorialPresets.CreateAll();

        public int LoadCount { get; private set; }

        public IReadOnlyList<CommunityTutorialItem> Load()
        {
            LoadCount++;
            return _items;
        }
    }

    private static (CommunityTutorialSettings Settings, CommunityTutorialLoader Loader, CountingTutorialSource Source, InMemoryBoolBackend Backend) CreateFixture()
    {
        var backend = new InMemoryBoolBackend();
        var settings = new CommunityTutorialSettings(new CommunityTutorialStore(backend));
        var source = new CountingTutorialSource();
        var loader = new CommunityTutorialLoader(source, settings);
        return (settings, loader, source, backend);
    }

    [Fact]
    public void 默认状态应为非开发者模式且模块不可用()
    {
        var (settings, loader, source, backend) = CreateFixture();

        Assert.False(settings.DeveloperModeEnabled);
        Assert.True(settings.CommunityTutorialModuleEnabled);
        Assert.False(settings.IsModuleAvailable);
        Assert.False(loader.HasLoaded);
        Assert.Empty(loader.Items);
        Assert.Equal(0, source.LoadCount);
        Assert.Equal(0, backend.Count);
    }

    [Fact]
    public void 非开发者模式下加载器不应读取数据源且保持为空()
    {
        var (settings, loader, source, _) = CreateFixture();

        var available = loader.LoadIfAvailable();

        Assert.False(available);
        Assert.Equal(0, source.LoadCount);
        Assert.False(loader.HasLoaded);
        Assert.Empty(loader.Items);
        Assert.False(settings.IsModuleAvailable);
    }

    [Fact]
    public void 即使把模块开关写成启用非开发者模式仍不可用且不读取数据()
    {
        var (settings, loader, source, backend) = CreateFixture();

        settings.CommunityTutorialModuleEnabled = false;
        settings.CommunityTutorialModuleEnabled = true;
        var available = loader.LoadIfAvailable();

        Assert.False(settings.IsModuleAvailable);
        Assert.False(available);
        Assert.Equal(0, source.LoadCount);
        Assert.Empty(loader.Items);
        Assert.True(backend.Contains(CommunityTutorialKeys.Module));
    }

    [Fact]
    public void 模块关闭时即使处于开发者模式也不可用且不读取数据()
    {
        var (settings, loader, source, _) = CreateFixture();
        settings.EnterDeveloperMode();
        settings.SetCommunityTutorialModuleEnabled(false);

        var available = loader.LoadIfAvailable();

        Assert.True(settings.DeveloperModeEnabled);
        Assert.False(settings.IsModuleAvailable);
        Assert.False(available);
        Assert.Equal(0, source.LoadCount);
        Assert.False(loader.HasLoaded);
        Assert.Empty(loader.Items);
    }

    [Fact]
    public void 开发者模式启用且模块启用后应可用并只读取一次数据源()
    {
        var (settings, loader, source, _) = CreateFixture();
        settings.EnterDeveloperMode();

        Assert.True(settings.IsModuleAvailable);
        Assert.True(loader.LoadIfAvailable());

        Assert.Equal(1, source.LoadCount);
        Assert.True(loader.HasLoaded);
        Assert.Equal(6, loader.Items.Count);

        // 同一可用状态下重复刷新不应重复读取。
        Assert.True(loader.LoadIfAvailable());
        Assert.True(loader.LoadIfAvailable());
        Assert.Equal(1, source.LoadCount);
    }

    [Fact]
    public void 退出开发者模式后再次加载应卸载已加载内容且不新增读取()
    {
        var (settings, loader, source, _) = CreateFixture();
        settings.EnterDeveloperMode();
        loader.LoadIfAvailable();
        Assert.Equal(1, source.LoadCount);
        Assert.NotEmpty(loader.Items);

        settings.ExitDeveloperMode();

        Assert.False(settings.IsModuleAvailable);
        Assert.False(loader.LoadIfAvailable());
        Assert.Equal(1, source.LoadCount);
        Assert.False(loader.HasLoaded);
        Assert.Empty(loader.Items);
    }

    [Fact]
    public void 退出开发者模式不应改写模块开关且再次进入后恢复可用()
    {
        var (settings, loader, source, backend) = CreateFixture();
        settings.EnterDeveloperMode();
        settings.SetCommunityTutorialModuleEnabled(false);
        settings.SetCommunityTutorialModuleEnabled(true);
        backend.Writes.Clear();
        loader.LoadIfAvailable();

        settings.ExitDeveloperMode();
        // 退出只写 Developer.ModeEnabled；模块开关存储值保持 true，不被改写。
        Assert.Equal([(CommunityTutorialKeys.DeveloperMode, false)], backend.Writes);
        Assert.True(backend.TryGetBool(CommunityTutorialKeys.Module, out var storedModule) && storedModule);
        Assert.True(settings.CommunityTutorialModuleEnabled);
        Assert.False(settings.IsModuleAvailable);
        // 退出后加载器自动卸载已缓存内容，不需要等到下次加载才清理。
        Assert.False(loader.HasLoaded);
        Assert.Empty(loader.Items);

        settings.EnterDeveloperMode();
        Assert.True(settings.IsModuleAvailable);
        // 退出后缓存已卸载，再次进入需要重新读取一次数据源。
        Assert.True(loader.LoadIfAvailable());
        Assert.Equal(2, source.LoadCount);
    }

    [Fact]
    public void 模块开关默认开启开发者模式开启后默认可用()
    {
        var (settings, _, _, _) = CreateFixture();

        // 未写过模块键时：默认存储值为 true；开发者模式打开后模块即默认可用。
        settings.EnterDeveloperMode();

        Assert.True(settings.CommunityTutorialModuleEnabled);
        Assert.True(settings.IsModuleAvailable);
    }

    [Fact]
    public void 模块开关与开发者模式应可持久化读写且新实例保持一致()
    {
        var shared = new Dictionary<string, bool>(StringComparer.Ordinal);
        var backend = new InMemoryBoolBackend(shared);
        var settings = new CommunityTutorialSettings(new CommunityTutorialStore(backend));

        settings.EnterDeveloperMode();
        settings.SetCommunityTutorialModuleEnabled(false);

        Assert.True(shared[CommunityTutorialKeys.DeveloperMode]);
        Assert.False(shared[CommunityTutorialKeys.Module]);
        Assert.False(settings.IsModuleAvailable);

        settings.SetCommunityTutorialModuleEnabled(true);
        Assert.True(shared[CommunityTutorialKeys.Module]);
        Assert.True(settings.IsModuleAvailable);

        // 模拟重启后从同一持久化后端新建实例。
        var restarted = new CommunityTutorialSettings(new CommunityTutorialStore(new InMemoryBoolBackend(shared)));
        Assert.True(restarted.DeveloperModeEnabled);
        Assert.True(restarted.CommunityTutorialModuleEnabled);
        Assert.True(restarted.IsModuleAvailable);
    }

    [Fact]
    public void 存储映射应读写约定的两个键()
    {
        var backend = new InMemoryBoolBackend();
        var store = new CommunityTutorialStore(backend);

        Assert.False(store.DeveloperModeEnabled);
        Assert.True(store.CommunityTutorialModuleEnabled);

        store.DeveloperModeEnabled = true;
        store.CommunityTutorialModuleEnabled = false;

        Assert.True(backend.Contains("Developer.ModeEnabled"));
        Assert.True(backend.Contains("Module.CommunityTutorials"));
    }

    [Fact]
    public void 三类预设内容都应存在且数量与字段完整()
    {
        var items = CommunityTutorialPresets.CreateAll();

        Assert.Equal(2, items.Count(i => i.Kind == CommunityTutorialKind.Text));
        Assert.Equal(2, items.Count(i => i.Kind == CommunityTutorialKind.Video));
        Assert.Equal(2, items.Count(i => i.Kind == CommunityTutorialKind.ShowcaseImage));

        foreach (var item in items)
        {
            Assert.StartsWith("preset.", item.Id);
            Assert.False(string.IsNullOrWhiteSpace(item.Title));
            Assert.False(string.IsNullOrWhiteSpace(item.Summary));
            Assert.False(string.IsNullOrWhiteSpace(item.Body));
            Assert.False(string.IsNullOrWhiteSpace(item.Category));
            Assert.False(string.IsNullOrWhiteSpace(item.Author));
            Assert.True(item.IsPresetExample);
            Assert.Equal(new DateTimeOffset(2026, 12, 17, 0, 0, 0, TimeSpan.FromHours(8)), item.UpdatedAt);
            Assert.Contains("预设", item.Title);

            switch (item.Kind)
            {
                case CommunityTutorialKind.Text:
                    Assert.Contains(CommunityTutorialPresets.PresetMarker, item.Body);
                    Assert.Null(item.VideoPlaceholder);
                    Assert.Null(item.ImageAlt);
                    break;
                case CommunityTutorialKind.Video:
                    Assert.Contains(CommunityTutorialPresets.PresetMarker, item.Body);
                    Assert.Equal("预设视频占位（骨架）", item.VideoPlaceholder);
                    Assert.False(string.IsNullOrWhiteSpace(item.VideoDuration));
                    Assert.False(string.IsNullOrWhiteSpace(item.CoverHint));
                    Assert.Null(item.ImageAlt);
                    break;
                case CommunityTutorialKind.ShowcaseImage:
                    Assert.Contains(CommunityTutorialPresets.PresetMarker, item.Body);
                    Assert.False(string.IsNullOrWhiteSpace(item.ImageAlt));
                    Assert.True(item.ImageAlt!.Length <= 120);
                    Assert.Matches("^#[0-9A-Fa-f]{8}$", item.PlaceholderColor!);
                    Assert.False(string.IsNullOrWhiteSpace(item.CoverHint));
                    Assert.Null(item.VideoPlaceholder);
                    break;
            }
        }
    }

    [Fact]
    public void 每条预设内容的摘要与正文都应带预设示例标记()
    {
        var items = CommunityTutorialPresets.CreateAll();

        foreach (var item in items)
        {
            Assert.Contains(CommunityTutorialPresets.PresetMarker, item.Summary);
            Assert.StartsWith(CommunityTutorialPresets.PresetMarker, item.Body, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void 预设条目的Id应唯一()
    {
        var items = CommunityTutorialPresets.CreateAll();

        var duplicated = items.GroupBy(i => i.Id, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => g.Key).ToList();

        Assert.Empty(duplicated);
        Assert.Equal(items.Count, items.Select(i => i.Id).Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void 每次调用预设生成应返回独立集合()
    {
        var first = CommunityTutorialPresets.CreateAll();
        var second = CommunityTutorialPresets.CreateAll();

        Assert.NotSame(first, second);
        Assert.Equal(first.Count, second.Count);
    }
}
