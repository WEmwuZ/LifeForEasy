using LifeForEasy.Core.News;
using Xunit;

namespace LifeForEasy.Tests;

/// <summary>玻璃资讯悬浮窗的纯展示规则测试。</summary>
public sealed class NewsGlassWindowRulesTests
{
    [Theory]
    [InlineData(NewsDisplayMode.Embedded, "科技资讯")]
    [InlineData(NewsDisplayMode.FloatingUnpinned, "科技资讯")]
    [InlineData(NewsDisplayMode.FloatingPinned, "科技资讯 · 已固定")]
    public void 窗口标题应反映固定状态(NewsDisplayMode mode, string expected)
    {
        Assert.Equal(expected, NewsGlassWindowRules.Title(mode));
    }

    [Theory]
    [InlineData(NewsDisplayMode.Embedded, "")]
    [InlineData(NewsDisplayMode.FloatingUnpinned, "")]
    [InlineData(NewsDisplayMode.FloatingPinned, "已锁定")]
    public void 锁定徽章仅在固定态显示(NewsDisplayMode mode, string expected)
    {
        Assert.Equal(expected, NewsGlassWindowRules.LockBadgeText(mode));
    }

    [Theory]
    [InlineData(NewsDisplayMode.Embedded, false)]
    [InlineData(NewsDisplayMode.FloatingUnpinned, false)]
    [InlineData(NewsDisplayMode.FloatingPinned, true)]
    public void 锁定提示仅在固定态显示(NewsDisplayMode mode, bool expected)
    {
        Assert.Equal(expected, !string.IsNullOrEmpty(NewsGlassWindowRules.LockHintText(mode)));
    }

    [Fact]
    public void 固定按钮提示应说明当前操作()
    {
        Assert.Equal("固定悬浮窗，锁定条目点击", NewsGlassWindowRules.PinToolTipText(NewsDisplayMode.FloatingUnpinned));
        Assert.Equal("解除固定，恢复条目点击", NewsGlassWindowRules.PinToolTipText(NewsDisplayMode.FloatingPinned));
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, true, false)]
    public void 固定按钮图标应在未固定显示描边图钉与固定显示实心图钉间互斥切换(
        bool isPinned, bool expectPinnedIcon, bool expectUnpinnedIcon)
    {
        Assert.Equal(expectPinnedIcon, NewsGlassWindowRules.ShowPinnedPinIcon(isPinned));
        Assert.Equal(expectUnpinnedIcon, NewsGlassWindowRules.ShowUnpinnedPinIcon(isPinned));
        Assert.NotEqual(
            NewsGlassWindowRules.ShowPinnedPinIcon(isPinned),
            NewsGlassWindowRules.ShowUnpinnedPinIcon(isPinned));
    }

    [Fact]
    public void 刷新期间禁用按钮并显示进度文案()
    {
        Assert.True(NewsGlassWindowRules.CanRefresh(false));
        Assert.False(NewsGlassWindowRules.CanRefresh(true));
        Assert.Equal("刷新", NewsGlassWindowRules.RefreshButtonText(false));
        Assert.Equal("刷新中…", NewsGlassWindowRules.RefreshButtonText(true));
        Assert.Equal("重新获取科技资讯", NewsGlassWindowRules.RefreshToolTipText(false));
        Assert.Equal("正在刷新资讯，请稍候", NewsGlassWindowRules.RefreshToolTipText(true));
    }

    [Theory]
    [InlineData(false, true, false)]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    public void 不确定进度条应尊重减少动态(bool isRefreshing, bool animationsEnabled, bool expected)
    {
        Assert.Equal(expected, NewsGlassWindowRules.ShouldShowRefreshProgress(isRefreshing, animationsEnabled));
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, true, false)]
    public void 透明效果关闭或高对比度时应降级为实色(bool advancedEffectsEnabled, bool highContrast, bool expected)
    {
        Assert.Equal(expected, NewsGlassWindowRules.ShouldUseSystemBackdrop(advancedEffectsEnabled, highContrast));
    }

    [Theory]
    [InlineData(NewsDisplayMode.Embedded, false)]
    [InlineData(NewsDisplayMode.FloatingUnpinned, true)]
    [InlineData(NewsDisplayMode.FloatingPinned, true)]
    public void 变回内嵌后应关闭悬浮窗(NewsDisplayMode mode, bool expected)
    {
        Assert.Equal(expected, NewsGlassWindowRules.ShouldKeepWindowOpen(mode));
    }
}
