using LifeForEasy.Core.Tweaks;
using Xunit;

namespace LifeForEasy.Tests;

/// <summary>新增-1：磁贴右键菜单逻辑测试（直属菜单项、无子菜单折叠、还原可用性与收藏文案）。</summary>
public sealed class TileContextMenuTests
{
    [Fact]
    public void 菜单应一次性平铺全部既有操作项且只有一条分隔线()
    {
        var actions = TileContextMenu.Build(canRevert: true, isFavorite: false);

        Assert.Equal(
            [
                TileContextActionKind.Execute,
                TileContextActionKind.Revert,
                TileContextActionKind.Separator,
                TileContextActionKind.Favorite,
                TileContextActionKind.Hide,
            ],
            actions.Select(a => a.Kind));

        // 五个直属槽位：4 个可点击操作 + 1 条分隔线；不存在子菜单项类型。
        Assert.Equal(5, actions.Count);
        Assert.Equal(4, actions.Count(a => !a.IsSeparator));
        Assert.Equal("立即执行", actions[0].Text);
        Assert.Equal("还原", actions[1].Text);
        Assert.Equal("收藏此磁贴", actions[3].Text);
        Assert.Equal("隐藏此磁贴", actions[4].Text);
        Assert.All(actions.Where(a => !a.IsSeparator), a => Assert.False(string.IsNullOrWhiteSpace(a.Glyph)));
        Assert.All(actions, a => Assert.False(a.IsSeparator && a.IsEnabled));
    }

    [Fact]
    public void 没有可还原快照时仅禁用还原其余操作保持可用()
    {
        var actions = TileContextMenu.Build(canRevert: false, isFavorite: false);

        Assert.Equal(
            [
                ("立即执行", true),
                ("还原", false),
                ("收藏此磁贴", true),
                ("隐藏此磁贴", true),
            ],
            actions.Where(a => !a.IsSeparator).Select(a => (a.Text, a.IsEnabled)));
    }

    [Fact]
    public void 已收藏时菜单项文案切换为取消收藏且其余不变()
    {
        var actions = TileContextMenu.Build(canRevert: true, isFavorite: true);
        var items = actions.Where(a => !a.IsSeparator).ToList();

        Assert.Equal("取消收藏", items[2].Text);
        Assert.Equal("立即执行", items[0].Text);
        Assert.Equal("还原", items[1].Text);
        Assert.Equal("隐藏此磁贴", items[3].Text);
        Assert.All(items, a => Assert.True(a.IsEnabled));
    }
}
