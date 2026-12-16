using LifeForEasy.Core.News;
using Xunit;

namespace LifeForEasy.Tests;

/// <summary>新闻偏好的状态迁移测试。</summary>
public sealed class NewsPreferencesTests
{
    [Fact]
    public void 内嵌可切到未固定悬浮()
    {
        var prefs = new NewsPreferences();
        Assert.True(prefs.TrySetMode(NewsDisplayMode.FloatingUnpinned));
        Assert.Equal(NewsDisplayMode.FloatingUnpinned, prefs.Mode);
    }

    [Fact]
    public void 内嵌不能直接切到已固定()
    {
        var prefs = new NewsPreferences();
        Assert.False(prefs.TrySetMode(NewsDisplayMode.FloatingPinned));
        Assert.Equal(NewsDisplayMode.Embedded, prefs.Mode);
    }

    [Fact]
    public void 已固定可解除回到未固定()
    {
        var prefs = new NewsPreferences();
        prefs.TrySetMode(NewsDisplayMode.FloatingUnpinned);
        prefs.TrySetMode(NewsDisplayMode.FloatingPinned);

        Assert.True(prefs.TrySetMode(NewsDisplayMode.FloatingUnpinned));
        Assert.Equal(NewsDisplayMode.FloatingUnpinned, prefs.Mode);
    }

    [Fact]
    public void 重复设置同一状态应被拒绝()
    {
        var prefs = new NewsPreferences();
        Assert.False(prefs.TrySetMode(NewsDisplayMode.Embedded));
    }
}