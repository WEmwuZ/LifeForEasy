using LifeForEasy.Core.Modules;
using LifeForEasy.Core.Tweaks;
using LifeForEasy.Core.Tweaks.BuiltIn;
using Xunit;

namespace LifeForEasy.Tests;

/// <summary>
/// 新增-3：磁贴管理纯逻辑测试。
/// 覆盖全量枚举（含隐藏/深度项）、按名称与标签搜索、标签筛选、仅看喜好、喜好置顶、
/// 收藏/隐藏持久化读写与双向状态一致性。不启动应用、不触碰真实注册表。
/// </summary>
public sealed class TileManagerTests
{
    private static readonly Dictionary<string, string> Names = new(StringComparer.Ordinal)
    {
        ["Explorer.ShowFileExtensions"] = "显示文件扩展名",
        ["Explorer.ShowHiddenFiles"] = "显示隐藏文件",
        ["Explorer.OpenToThisPc"] = "打开资源管理器时显示“此电脑”",
        ["Explorer.ShowFullPathInTitle"] = "标题栏显示完整路径",
        ["Performance.DisableTaskbarAnimations"] = "关闭任务栏动画",
        ["Performance.EnableThumbnails"] = "显示缩略图预览",
        ["Performance.FasterMenuDelay"] = "加快菜单弹出",
        ["Privacy.DisableSuggestedContent"] = "关闭“建议内容”",
        ["Privacy.DisableSoftLanding"] = "关闭“提示与技巧”",
        ["Privacy.DisableSyncProviderNotification"] = "关闭同步提供程序通知",
        ["Storage.ConfirmBeforeDelete"] = "删除文件前确认",
        ["Storage.ShowStatusBar"] = "显示状态栏",
        ["DeepSystem.LimitDiagnosticData"] = "诊断数据限制为“仅必需”",
        ["DeepSystem.DisableWebSearchInStart"] = "关闭开始菜单的联网搜索",
    };

    private static readonly Dictionary<string, string> CategoryLabels = new(StringComparer.Ordinal)
    {
        ["Appearance"] = "外观与交互",
        ["Performance"] = "性能与电源",
        ["Privacy"] = "隐私与通知",
        ["Storage"] = "存储与维护",
        ["DeepSystem"] = "深度系统项",
    };

    private static readonly Dictionary<string, string> CategoryTags = new(StringComparer.Ordinal)
    {
        ["Appearance"] = "外观",
        ["Performance"] = "性能",
        ["Privacy"] = "隐私",
        ["Storage"] = "存储",
        ["DeepSystem"] = "系统",
    };

    private sealed class FakeTilePreferences : ITilePreferences
    {
        private IReadOnlyList<string> _favoriteTweaks = [];
        private IReadOnlyList<string> _hiddenTweaks = [];

        public int FavoriteWrites { get; private set; }

        public int HiddenWrites { get; private set; }

        /// <summary>直接设置初始偏好，不计入写入次数（模拟已有配置）。</summary>
        public FakeTilePreferences Seed(IReadOnlyList<string> favorites, IReadOnlyList<string> hidden)
        {
            _favoriteTweaks = favorites;
            _hiddenTweaks = hidden;
            return this;
        }

        public IReadOnlyList<string> FavoriteTweaks
        {
            get => _favoriteTweaks;
            set
            {
                _favoriteTweaks = value;
                FavoriteWrites++;
            }
        }

        public IReadOnlyList<string> HiddenTweaks
        {
            get => _hiddenTweaks;
            set
            {
                _hiddenTweaks = value;
                HiddenWrites++;
            }
        }

        public int TotalWrites => FavoriteWrites + HiddenWrites;
    }

    private static TileDisplayInfo Describe(TweakDefinition definition) => new(
        Names.TryGetValue(definition.Id, out var name) ? name : definition.Id,
        CategoryLabels.TryGetValue(definition.CategoryId, out var label) ? label : definition.CategoryId,
        CategoryTags.TryGetValue(definition.CategoryId, out var tag) ? tag : "其他");

    private static TileManager CreateManager(
        TweakCatalog catalog,
        FakeTilePreferences preferences,
        Func<TweakDefinition, TileDisplayInfo>? describe = null)
        => new(catalog, preferences, describe ?? Describe);

    [Fact]
    public void 应枚举全部磁贴定义包括隐藏项与深度项()
    {
        var catalog = BuiltInCatalog.Create();
        var preferences = new FakeTilePreferences().Seed(
            ["Performance.FasterMenuDelay"],
            ["Explorer.ShowFileExtensions", "DeepSystem.DisableWebSearchInStart"]);

        var manager = CreateManager(catalog, preferences);

        Assert.Equal(catalog.All.Count, manager.TotalCount);
        Assert.Equal(catalog.All.Select(d => d.Id).OrderBy(x => x, StringComparer.Ordinal),
            manager.AllItems.Select(i => i.Id).OrderBy(x => x, StringComparer.Ordinal));
        Assert.Contains(manager.AllItems, i => i.Id == "DeepSystem.DisableWebSearchInStart" && i.IsHidden);
        Assert.Contains(manager.AllItems, i => i.Id == "Explorer.ShowFileExtensions" && i.IsHidden);
        Assert.Equal(2, manager.HiddenCount);
        Assert.Single(manager.AllItems, i => i.IsFavorite);
        Assert.Equal(1, manager.FavoriteCount);
        Assert.Equal(manager.TotalCount, manager.AllItems.Count(i => !i.IsHidden) + manager.HiddenCount);

        // 管理列表的默认查询不省略隐藏项。
        var all = manager.Query();
        Assert.Equal(catalog.All.Count, all.Count);
        Assert.Contains(all, i => i.Id == "Explorer.ShowFileExtensions");
        Assert.Contains(all, i => i.Id == "DeepSystem.DisableWebSearchInStart");
    }

    [Fact]
    public void 应提供包含深度分类在内的分类标签()
    {
        var manager = CreateManager(BuiltInCatalog.Create(), new FakeTilePreferences());

        Assert.Equal(
            ["Appearance", "Performance", "Privacy", "Storage", "DeepSystem"],
            manager.Categories.Select(c => c.Id));
        Assert.Equal("外观与交互", manager.Categories[0].Label);
        Assert.Equal("深度系统项", manager.Categories[^1].Label);
    }

    [Fact]
    public void 默认查询应把喜好磁贴排在列表头部且组内保持基础顺序()
    {
        var catalog = BuiltInCatalog.Create();
        var preferences = new FakeTilePreferences().Seed(
            // 偏好里收藏顺序与基础顺序不同，排序结果仍应按磁贴基础顺序稳定排列。
            ["Storage.ShowStatusBar", "Privacy.DisableSoftLanding", "Explorer.ShowFileExtensions"],
            []);
        var manager = CreateManager(catalog, preferences);

        var ordered = manager.Query();
        var favorites = ordered.Take(3).Select(i => i.Id).ToList();

        Assert.Equal(
            ["Explorer.ShowFileExtensions", "Privacy.DisableSoftLanding", "Storage.ShowStatusBar"],
            favorites);
        Assert.All(ordered.Take(3), i => Assert.True(i.IsFavorite));
        Assert.All(ordered.Skip(3), i => Assert.False(i.IsFavorite));
        Assert.Equal(manager.TotalCount, ordered.Count);

        // 未筛选的 AllItems 保持基础顺序，不被喜好打乱（界面显示由 Query 排序）。
        Assert.Equal(manager.TotalCount, manager.AllItems.Count);
        Assert.All(manager.AllItems.Select(i => i.BaseOrder), order => Assert.True(order >= 0));
    }

    [Fact]
    public void 搜索应按磁贴名称匹配并忽略首尾空白()
    {
        var manager = CreateManager(BuiltInCatalog.Create(), new FakeTilePreferences());

        var results = manager.Query("  扩展名  ");

        var item = Assert.Single(results);
        Assert.Equal("Explorer.ShowFileExtensions", item.Id);
        Assert.Equal("显示文件扩展名", item.Name);
    }

    [Fact]
    public void 搜索应按名称匹配且忽略英文大小写()
    {
        var catalog = new TweakCatalog();
        catalog.Register(new TweakDefinition
        {
            Id = "Test.Wallpaper",
            DisplayNameKey = "Test.Wallpaper.Name",
            CategoryId = "Appearance",
            Risk = RiskLevel.Safe,
            Scope = TweakScope.CurrentUser,
        });
        var manager = CreateManager(
            catalog,
            new FakeTilePreferences(),
            _ => new TileDisplayInfo("Wallpaper Boost", "Appearance & Interaction", "Visual"));

        Assert.Single(manager.Query("wAlLpApEr BoOsT"));
        Assert.Single(manager.Query("APPEARANCE"));
        Assert.Single(manager.Query("visual"));
        Assert.Empty(manager.Query("不存在的内容"));
    }

    [Fact]
    public void 搜索应匹配分类大标签()
    {
        var catalog = BuiltInCatalog.Create();
        var manager = CreateManager(catalog, new FakeTilePreferences());

        var results = manager.Query("外观与交互");

        Assert.Equal(
            catalog.ByCategory("Appearance").Select(d => d.Id).OrderBy(x => x, StringComparer.Ordinal),
            results.Select(i => i.Id).OrderBy(x => x, StringComparer.Ordinal));
        Assert.All(results, i => Assert.Equal("Appearance", i.CategoryId));
    }

    [Fact]
    public void 搜索应匹配归类小标签()
    {
        var catalog = new TweakCatalog();
        catalog.Register(new TweakDefinition
        {
            Id = "Test.TagOnly",
            DisplayNameKey = "Test.TagOnly.Name",
            CategoryId = "Privacy",
            Risk = RiskLevel.Safe,
            Scope = TweakScope.CurrentUser,
        });
        var manager = CreateManager(
            catalog,
            new FakeTilePreferences(),
            _ => new TileDisplayInfo("Display Name Without Keyword", "Category Label", "UniqueTagForPrivacy"));

        var byTag = Assert.Single(manager.Query("uniquetagforprivacy"));
        Assert.Equal("Test.TagOnly", byTag.Id);
        Assert.Equal("UniqueTagForPrivacy", byTag.CategoryTagText);
    }

    [Fact]
    public void 标签筛选应只返回该分类磁贴且仍包含该分类的隐藏项()
    {
        var catalog = BuiltInCatalog.Create();
        var privacyIds = catalog.ByCategory("Privacy").Select(d => d.Id).ToList();
        var preferences = new FakeTilePreferences().Seed([], [privacyIds[0]]);
        var manager = CreateManager(catalog, preferences);

        var results = manager.Query(categoryId: "Privacy");

        Assert.Equal(privacyIds.Count, results.Count);
        Assert.All(results, i => Assert.Equal("Privacy", i.CategoryId));
        Assert.Contains(results, i => i.Id == privacyIds[0] && i.IsHidden);
        Assert.Empty(manager.Query(categoryId: "NotARealCategory"));
    }

    [Fact]
    public void 仅看喜好只保留收藏且仍然置顶()
    {
        var catalog = BuiltInCatalog.Create();
        var preferences = new FakeTilePreferences().Seed(
            ["Storage.ShowStatusBar", "Privacy.DisableSoftLanding"],
            ["Privacy.DisableSoftLanding"]);
        var manager = CreateManager(catalog, preferences);

        var results = manager.Query(favoritesOnly: true);

        Assert.Equal(
            ["Privacy.DisableSoftLanding", "Storage.ShowStatusBar"],
            results.Select(i => i.Id));
        Assert.All(results, i => Assert.True(i.IsFavorite));
        Assert.Contains(results, i => i.Id == "Privacy.DisableSoftLanding" && i.IsHidden);

        // 没有任何喜好时返回空列表。
        var emptyManager = CreateManager(catalog, new FakeTilePreferences());
        Assert.Empty(emptyManager.Query(favoritesOnly: true));
    }

    [Fact]
    public void 名称搜索标签筛选与仅看喜好应可组合生效()
    {
        var catalog = BuiltInCatalog.Create();
        var preferences = new FakeTilePreferences().Seed(
            ["Privacy.DisableSuggestedContent", "Privacy.DisableSyncProviderNotification", "Explorer.ShowFileExtensions"],
            []);
        var manager = CreateManager(catalog, preferences);

        var results = manager.Query(searchText: "关闭", categoryId: "Privacy", favoritesOnly: true);

        Assert.Equal(
            ["Privacy.DisableSuggestedContent", "Privacy.DisableSyncProviderNotification"],
            results.Select(i => i.Id));
        Assert.All(results, i =>
        {
            Assert.Equal("Privacy", i.CategoryId);
            Assert.True(i.IsFavorite);
            Assert.Contains("关闭", i.Name);
        });

        // 同样的关键词与标签但不过滤喜好时，得到该分类全部匹配项。
        Assert.Equal(3, manager.Query(searchText: "关闭", categoryId: "Privacy").Count);
        Assert.Empty(manager.Query(searchText: "关闭", categoryId: "Appearance"));
        Assert.Empty(manager.Query(searchText: "不存在的关键词", categoryId: "Privacy", favoritesOnly: true));
    }

    [Fact]
    public void 筛选只读取偏好不应改动收藏或隐藏设置()
    {
        var catalog = BuiltInCatalog.Create();
        var preferences = new FakeTilePreferences().Seed(
            ["Storage.ShowStatusBar"],
            ["Explorer.ShowHiddenFiles"]);
        var manager = CreateManager(catalog, preferences);

        _ = manager.Query("关闭", "Privacy", favoritesOnly: false);
        _ = manager.Query(null, "Appearance", favoritesOnly: true);
        _ = manager.Query("   ", null, favoritesOnly: false);
        _ = manager.Query();

        Assert.Equal(0, preferences.TotalWrites);
        Assert.Equal(["Storage.ShowStatusBar"], preferences.FavoriteTweaks);
        Assert.Equal(["Explorer.ShowHiddenFiles"], preferences.HiddenTweaks);
    }

    [Fact]
    public void 切换收藏应写入偏好并立即改变列表排序且后续实例可读到()
    {
        var catalog = BuiltInCatalog.Create();
        var preferences = new FakeTilePreferences().Seed([], []);
        var manager = CreateManager(catalog, preferences);
        const string id = "Storage.ShowStatusBar";

        Assert.NotEqual(id, manager.Query()[0].Id);

        Assert.True(manager.ToggleFavorite(id));
        var toggled = manager.AllItems.Single(i => i.Id == id);

        Assert.True(toggled.IsFavorite);
        Assert.Equal("取消收藏", toggled.FavoriteActionText);
        Assert.Equal(1, preferences.FavoriteWrites);
        Assert.Equal([id], preferences.FavoriteTweaks);
        Assert.Equal(id, manager.Query()[0].Id);

        // 新建实例模拟重新打开管理界面：从同一偏好恢复。
        var reopened = CreateManager(catalog, preferences);
        Assert.True(reopened.AllItems.Single(i => i.Id == id).IsFavorite);
        Assert.Equal(id, reopened.Query()[0].Id);

        Assert.True(reopened.ToggleFavorite(id));
        var reverted = reopened.AllItems.Single(i => i.Id == id);
        Assert.False(reverted.IsFavorite);
        Assert.Equal("收藏", reverted.FavoriteActionText);
        Assert.Equal(2, preferences.FavoriteWrites);
        Assert.Equal(0, preferences.HiddenWrites);
        Assert.Empty(preferences.FavoriteTweaks);
        Assert.NotEqual(id, reopened.Query()[0].Id);
        Assert.False(CreateManager(catalog, preferences).AllItems.Single(i => i.Id == id).IsFavorite);
    }

    [Fact]
    public void 切换隐藏应写入偏好且不删除管理列表中的磁贴()
    {
        var catalog = BuiltInCatalog.Create();
        var preferences = new FakeTilePreferences().Seed([], []);
        var manager = CreateManager(catalog, preferences);
        const string id = "Privacy.DisableSoftLanding";
        var total = manager.TotalCount;

        Assert.False(manager.AllItems.Single(i => i.Id == id).IsHidden);
        Assert.Equal("隐藏", manager.AllItems.Single(i => i.Id == id).VisibilityActionText);

        Assert.True(manager.ToggleHidden(id));
        var toggled = manager.AllItems.Single(i => i.Id == id);

        Assert.True(toggled.IsHidden);
        Assert.False(toggled.IsVisible);
        Assert.Equal("显示", toggled.VisibilityActionText);
        Assert.Equal(1, preferences.HiddenWrites);
        Assert.Equal(0, preferences.FavoriteWrites);
        Assert.Equal([id], preferences.HiddenTweaks);
        Assert.Equal(total, manager.TotalCount);
        Assert.Contains(manager.Query(), i => i.Id == id && i.IsHidden);

        var reopened = CreateManager(catalog, preferences);
        Assert.True(reopened.AllItems.Single(i => i.Id == id).IsHidden);
        Assert.Contains(reopened.Query(), i => i.Id == id && i.IsHidden);

        Assert.True(reopened.ToggleHidden(id));
        var reverted = reopened.AllItems.Single(i => i.Id == id);
        Assert.False(reverted.IsHidden);
        Assert.True(reverted.IsVisible);
        Assert.Equal(2, preferences.HiddenWrites);
        Assert.Equal(0, preferences.FavoriteWrites);
        Assert.Empty(preferences.HiddenTweaks);
        Assert.False(CreateManager(catalog, preferences).AllItems.Single(i => i.Id == id).IsHidden);
    }

    [Fact]
    public void 恢复全部隐藏应只取消隐藏且不受收藏或筛选影响()
    {
        var catalog = BuiltInCatalog.Create();
        var preferences = new FakeTilePreferences().Seed(
            ["Storage.ShowStatusBar"],
            ["Privacy.DisableSuggestedContent", "Privacy.DisableSoftLanding", "Explorer.ShowHiddenFiles"]);
        var manager = CreateManager(catalog, preferences);

        // 与 ViewModel.ShowAllHidden 相同的恢复逻辑：逐个从 HiddenTweaks 移除全部隐藏 Id。
        foreach (var id in manager.AllItems.Where(i => i.IsHidden).Select(i => i.Id).ToList())
        {
            Assert.True(manager.SetHidden(id, false));
        }

        Assert.Empty(preferences.HiddenTweaks);
        Assert.Equal(0, manager.HiddenCount);
        Assert.All(manager.AllItems, i => Assert.False(i.IsHidden));
        Assert.Equal(["Storage.ShowStatusBar"], preferences.FavoriteTweaks);
        Assert.Equal(1, manager.FavoriteCount);
        Assert.Equal(manager.TotalCount, manager.Query().Count);
    }

    [Fact]
    public void 收藏与隐藏在切换时应互不干扰且可同时保留()
    {
        var catalog = BuiltInCatalog.Create();
        var preferences = new FakeTilePreferences();
        var manager = CreateManager(catalog, preferences);
        const string id = "Explorer.OpenToThisPc";

        Assert.True(manager.SetFavorite(id, true));
        Assert.True(manager.SetHidden(id, true));

        var item = manager.AllItems.Single(i => i.Id == id);
        Assert.True(item.IsFavorite);
        Assert.True(item.IsHidden);
        Assert.Contains(id, preferences.FavoriteTweaks);
        Assert.Contains(id, preferences.HiddenTweaks);

        Assert.True(manager.SetHidden(id, false));
        item = manager.AllItems.Single(i => i.Id == id);
        Assert.True(item.IsFavorite);
        Assert.False(item.IsHidden);
        Assert.Contains(id, preferences.FavoriteTweaks);
        Assert.DoesNotContain(id, preferences.HiddenTweaks);

        Assert.True(manager.SetFavorite(id, false));
        Assert.True(manager.SetHidden(id, true));
        item = manager.AllItems.Single(i => i.Id == id);
        Assert.False(item.IsFavorite);
        Assert.True(item.IsHidden);
        Assert.DoesNotContain(id, preferences.FavoriteTweaks);
        Assert.Contains(id, preferences.HiddenTweaks);
    }

    [Fact]
    public void 管理列表去除隐藏后应与优化功能页的可见排序规则一致()
    {
        var catalog = BuiltInCatalog.Create();
        var preferences = new FakeTilePreferences().Seed(
            ["Storage.ShowStatusBar", "Privacy.DisableSoftLanding"],
            ["Explorer.ShowFileExtensions", "DeepSystem.DisableWebSearchInStart"]);
        var manager = CreateManager(catalog, preferences);

        // 优化功能页 TileOptions 的规则：隐藏项不出现，收藏项置顶，其余保持计划中的基础顺序。
        var optimizeVisible = manager.AllItems
            .Where(i => !i.IsHidden)
            .OrderByDescending(i => i.IsFavorite)
            .Select(i => i.Id)
            .ToList();

        var managerVisible = manager.Query().Where(i => !i.IsHidden).Select(i => i.Id).ToList();

        Assert.Equal(optimizeVisible, managerVisible);
        Assert.Equal("Privacy.DisableSoftLanding", managerVisible[0]);
        Assert.Equal("Storage.ShowStatusBar", managerVisible[1]);
        Assert.DoesNotContain("Explorer.ShowFileExtensions", managerVisible);
        Assert.DoesNotContain("DeepSystem.DisableWebSearchInStart", managerVisible);
        Assert.Equal(manager.TotalCount - 2, managerVisible.Count);
    }

    [Fact]
    public void 收藏与隐藏写入应保留其它既有偏好且去除重复项()
    {
        var catalog = BuiltInCatalog.Create();
        var preferences = new FakeTilePreferences().Seed(
            ["Explorer.ShowFileExtensions", "Explorer.ShowFileExtensions", "Legacy.Removed"],
            ["Legacy.Hidden", "Legacy.Hidden"]);
        var manager = CreateManager(catalog, preferences);
        const string id = "Storage.ShowStatusBar";

        // 只写收藏时不触碰隐藏偏好。
        Assert.True(manager.SetFavorite(id, true));
        Assert.Equal(["Explorer.ShowFileExtensions", "Legacy.Removed", id], preferences.FavoriteTweaks);
        Assert.Equal(["Legacy.Hidden", "Legacy.Hidden"], preferences.HiddenTweaks);

        // 写隐藏时去除重复并保留未知 Id；收藏偏好不受影响。
        Assert.True(manager.SetHidden(id, true));
        Assert.Equal(["Legacy.Hidden", id], preferences.HiddenTweaks);
        Assert.Equal(["Explorer.ShowFileExtensions", "Legacy.Removed", id], preferences.FavoriteTweaks);

        Assert.True(manager.SetFavorite(id, false));
        Assert.Equal(["Explorer.ShowFileExtensions", "Legacy.Removed"], preferences.FavoriteTweaks);
        Assert.Equal(["Legacy.Hidden", id], preferences.HiddenTweaks);
    }

    [Fact]
    public void 未知磁贴Id应返回失败且不写入偏好()
    {
        var catalog = BuiltInCatalog.Create();
        var preferences = new FakeTilePreferences().Seed(["Storage.ShowStatusBar"], []);
        var manager = CreateManager(catalog, preferences);

        Assert.False(manager.SetFavorite("No.Such.Tile", true));
        Assert.False(manager.SetHidden("No.Such.Tile", true));
        Assert.False(manager.ToggleFavorite("No.Such.Tile"));
        Assert.False(manager.ToggleHidden("No.Such.Tile"));
        Assert.Equal(0, preferences.TotalWrites);

        Assert.Throws<ArgumentException>(() => manager.SetFavorite("   ", true));
        Assert.Equal(0, preferences.TotalWrites);
    }

    [Fact]
    public void 切换收藏或隐藏应通知界面刷新对应属性()
    {
        var catalog = BuiltInCatalog.Create();
        var manager = CreateManager(catalog, new FakeTilePreferences());
        var item = manager.AllItems.Single(i => i.Id == "Performance.FasterMenuDelay");
        var changed = new List<string?>();
        item.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        Assert.True(manager.SetFavorite(item.Id, true));
        Assert.Contains(nameof(TileManagerItem.IsFavorite), changed);
        Assert.Contains(nameof(TileManagerItem.FavoriteActionText), changed);

        changed.Clear();
        Assert.True(manager.SetHidden(item.Id, true));
        Assert.Contains(nameof(TileManagerItem.IsHidden), changed);
        Assert.Contains(nameof(TileManagerItem.IsVisible), changed);
        Assert.Contains(nameof(TileManagerItem.VisibilityActionText), changed);

        // 设置成相同状态不应重复通知。
        changed.Clear();
        Assert.True(manager.SetHidden(item.Id, true));
        Assert.Empty(changed);
    }
}
