using LifeForEasy.Core.Catalog;
using Xunit;

namespace LifeForEasy.Tests;

/// <summary>软件导航「磁贴样式」纯逻辑测试：喜好置顶、隐藏过滤、右键菜单、偏好切换。仅用内存存储，不触碰系统。</summary>
public sealed class CatalogTileStyleTests
{
    private sealed class MemoryCatalogTilePreferences : ICatalogTilePreferences
    {
        public bool CatalogTileStyleEnabled { get; set; }
        public IReadOnlyList<string> CatalogFavoriteItems { get; set; } = [];
        public IReadOnlyList<string> CatalogHiddenItems { get; set; } = [];
    }

    private static CatalogItem Make(string id, CatalogSourceKind kind = CatalogSourceKind.OfficialWebsite)
        => new(id, id.ToUpperInvariant(), "工具", "Publisher", kind,
               kind == CatalogSourceKind.MicrosoftStore ? "9ABC" : null,
               "https://example.com/" + id);

    private static List<CatalogItem> MakeItems()
        =>
        [
            Make("a"),
            Make("b", CatalogSourceKind.MicrosoftStore),
            Make("c"),
            Make("d"),
        ];

    [Fact]
    public void 默认无收藏无隐藏时保持原目录顺序()
    {
        var result = CatalogTileLogic.Organize(MakeItems(), [], []);

        Assert.Equal(["a", "b", "c", "d"], result.Select(i => i.Id));
    }

    [Fact]
    public void 收藏条目排在前面且收藏之间保持目录顺序()
    {
        var result = CatalogTileLogic.Organize(MakeItems(), ["d", "b"], []);

        Assert.Equal(["b", "d", "a", "c"], result.Select(i => i.Id));
    }

    [Fact]
    public void 隐藏条目被过滤不出现在磁贴列表()
    {
        var result = CatalogTileLogic.Organize(MakeItems(), [], ["b", "c"]);

        Assert.Equal(["a", "d"], result.Select(i => i.Id));
    }

    [Fact]
    public void 收藏与隐藏同时存在时先隐藏再置顶()
    {
        var result = CatalogTileLogic.Organize(MakeItems(), ["b", "d"], ["b"]);

        Assert.Equal(["d", "a", "c"], result.Select(i => i.Id));
    }

    [Fact]
    public void 空白或未知收藏隐藏标识被忽略不影响结果()
    {
        var result = CatalogTileLogic.Organize(MakeItems(), ["", "  ", "unknown"], ["unknown2", ""]);

        Assert.Equal(["a", "b", "c", "d"], result.Select(i => i.Id));
    }

    [Fact]
    public void 四个指定应用在非收藏区按固定顺序排最前且其他顺序不变()
    {
        var items = new List<CatalogItem>
        {
            Make("alpha"),
            Make("7zip"),
            Make("beta"),
            Make("wechat"),
            Make("gamma"),
            Make("qq"),
            Make("delta"),
            Make("bilibili"),
        };

        var tiled = CatalogTileLogic.Organize(items, [], []);
        var listed = CatalogTileLogic.Prioritize(items);

        var expected = new[] { "wechat", "qq", "bilibili", "7zip", "alpha", "beta", "gamma", "delta" };
        Assert.Equal(expected, tiled.Select(i => i.Id));
        Assert.Equal(expected, listed.Select(i => i.Id));
    }

    [Fact]
    public void 收藏磁贴仍排在四个指定应用之前()
    {
        var items = new List<CatalogItem>
        {
            Make("alpha"),
            Make("7zip"),
            Make("wechat"),
            Make("qq"),
            Make("bilibili"),
            Make("beta"),
        };

        var result = CatalogTileLogic.Organize(items, ["beta", "alpha"], []);

        Assert.Equal(["alpha", "beta", "wechat", "qq", "bilibili", "7zip"], result.Select(i => i.Id));
    }

    [Fact]
    public void NormalizeIds去重去空白并保留顺序()
    {
        var ids = CatalogTileLogic.NormalizeIds([" a ", "b", "a", "", "  ", "b"]);

        Assert.Equal(["a", "b"], ids);
    }

    [Fact]
    public void 商店条目的右键菜单第一项为前往商店官网条目为前往官网()
    {
        var store = CatalogTileLogic.BuildContextMenu(Make("s", CatalogSourceKind.MicrosoftStore), false);
        var site = CatalogTileLogic.BuildContextMenu(Make("w"), false);

        Assert.Equal(CatalogTileActionKind.Open, store[0].Kind);
        Assert.Equal("前往商店", store[0].Text);
        Assert.Equal("前往官网", site[0].Text);
    }

    [Fact]
    public void 右键菜单包含完整直属项且无子菜单()
    {
        var menu = CatalogTileLogic.BuildContextMenu(Make("a"), false);

        // 前往官网 / 分隔线 / 收藏此磁贴 / 隐藏此磁贴
        Assert.Equal(4, menu.Count);
        Assert.Contains(menu, a => a.Kind == CatalogTileActionKind.Separator && a.IsSeparator);
        Assert.Contains(menu, a => a.Kind == CatalogTileActionKind.Favorite && a.Text == "收藏此磁贴");
        Assert.Contains(menu, a => a.Kind == CatalogTileActionKind.Hide && a.Text == "隐藏此磁贴");
        Assert.DoesNotContain(menu, a => a.Text.Contains("更多", StringComparison.Ordinal));
    }

    [Fact]
    public void 已收藏条目的右键菜单显示取消收藏()
    {
        var menu = CatalogTileLogic.BuildContextMenu(Make("a"), isFavorite: true);

        Assert.Contains(menu, a => a.Kind == CatalogTileActionKind.Favorite && a.Text == "取消收藏");
    }

    [Fact]
    public void 切换收藏写入偏好并可再次取消()
    {
        var preferences = new MemoryCatalogTilePreferences();

        Assert.True(CatalogTileLogic.ToggleFavorite(preferences, "a"));
        Assert.Equal(["a"], preferences.CatalogFavoriteItems);

        Assert.False(CatalogTileLogic.ToggleFavorite(preferences, "a"));
        Assert.Empty(preferences.CatalogFavoriteItems);
    }

    [Fact]
    public void 隐藏写入偏好且重复隐藏幂等恢复后移除()
    {
        var preferences = new MemoryCatalogTilePreferences();

        CatalogTileLogic.Hide(preferences, "b");
        CatalogTileLogic.Hide(preferences, "b");
        Assert.Equal(["b"], preferences.CatalogHiddenItems);

        CatalogTileLogic.Unhide(preferences, "b");
        Assert.Empty(preferences.CatalogHiddenItems);
    }

    [Fact]
    public void 偏好保存其他未知Id时切换收藏不丢失未知项()
    {
        var preferences = new MemoryCatalogTilePreferences { CatalogFavoriteItems = ["legacy-id"] };

        CatalogTileLogic.ToggleFavorite(preferences, "a");

        Assert.Equal(["legacy-id", "a"], preferences.CatalogFavoriteItems);
    }

    [Fact]
    public void 空白条目标识不写入任何偏好()
    {
        var preferences = new MemoryCatalogTilePreferences();

        Assert.False(CatalogTileLogic.ToggleFavorite(preferences, " "));
        CatalogTileLogic.Hide(preferences, "");
        CatalogTileLogic.Unhide(preferences, null!);

        Assert.Empty(preferences.CatalogFavoriteItems);
        Assert.Empty(preferences.CatalogHiddenItems);
    }
}
