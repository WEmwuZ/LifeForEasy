using LifeForEasy.Core.News;
using Xunit;

namespace LifeForEasy.Tests;

/// <summary>新闻三态行为测试。</summary>
public sealed class NewsStateMachineTests
{
    [Fact]
    public void 默认状态应为内嵌而非悬浮()
    {
        var prefs = new NewsPreferences();
        Assert.Equal(NewsDisplayMode.Embedded, prefs.Mode);
        Assert.False(NewsDisplayRules.IsFloating(prefs.Mode));
    }

    [Theory]
    [InlineData(NewsDisplayMode.Embedded, true)]
    [InlineData(NewsDisplayMode.FloatingUnpinned, true)]
    [InlineData(NewsDisplayMode.FloatingPinned, false)]
    public void 固定态下新闻不可点击(NewsDisplayMode mode, bool expectedClickable)
    {
        Assert.Equal(expectedClickable, NewsDisplayRules.AllowsItemClick(mode));
    }

    [Theory]
    [InlineData(NewsDisplayMode.Embedded)]
    [InlineData(NewsDisplayMode.FloatingUnpinned)]
    [InlineData(NewsDisplayMode.FloatingPinned)]
    public void 三种状态都应持续更新(NewsDisplayMode mode)
    {
        Assert.True(NewsDisplayRules.ShouldKeepRefreshing(mode));
    }

    [Fact]
    public void 固定态迁移必须经过未固定态()
    {
        Assert.False(NewsDisplayRules.CanTransition(NewsDisplayMode.FloatingPinned, NewsDisplayMode.Embedded));
        Assert.True(NewsDisplayRules.CanTransition(NewsDisplayMode.FloatingPinned, NewsDisplayMode.FloatingUnpinned));
        Assert.True(NewsDisplayRules.CanTransition(NewsDisplayMode.FloatingUnpinned, NewsDisplayMode.Embedded));
    }

    [Fact]
    public void 不再提醒后应免确认弹窗()
    {
        var prefs = new NewsPreferences();
        Assert.True(prefs.ShouldConfirmExternalOpen());

        prefs.SuppressOpenConfirmation = true;
        Assert.False(prefs.ShouldConfirmExternalOpen());
    }

    [Fact]
    public void 固定态应呈现锁定外观()
    {
        Assert.True(NewsDisplayRules.IsContentLocked(NewsDisplayMode.FloatingPinned));
        Assert.False(NewsDisplayRules.IsContentLocked(NewsDisplayMode.FloatingUnpinned));
    }
}