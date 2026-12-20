using LifeForEasy.Core.Tweaks;
using LifeForEasy.Core.Tweaks.BuiltIn;
using Xunit;

namespace LifeForEasy.Tests;

/// <summary>
/// 优化功能「优化风格」新增功能测试（A0.020-fix2，纯 Core 规则，不触碰注册表）：
///   - 四种风格及展示顺序；
///   - 每种风格只引用内置目录中真实存在的声明式安全项；
///   - 各风格映射与界面确认文案可用的数据完整。
/// </summary>
public sealed class OptimizeStyleTests
{
    [Fact]
    public void 风格应为四种且展示顺序符合要求()
    {
        Assert.Equal(["简单优化", "性能优化", "功耗优化", "静音优化"],
            OptimizeStyles.All.Select(s => s.DisplayName).ToArray());
        Assert.Equal(
            [OptimizeStyle.Simple, OptimizeStyle.Performance, OptimizeStyle.Power, OptimizeStyle.Quiet],
            OptimizeStyles.All.Select(s => s.Style).ToArray());
    }

    [Fact]
    public void 每种风格都应引用目录中存在的声明式安全项且无重复()
    {
        var catalog = BuiltInCatalog.Create();

        foreach (var definition in OptimizeStyles.All)
        {
            Assert.NotEmpty(definition.TweakIds);
            Assert.Equal(definition.TweakIds.Count, definition.TweakIds.Distinct(StringComparer.Ordinal).Count());
            Assert.False(string.IsNullOrWhiteSpace(definition.Description));
            Assert.Same(definition, OptimizeStyles.Get(definition.Style));

            foreach (var id in definition.TweakIds)
            {
                var tweak = catalog.Find(id);
                Assert.NotNull(tweak);
                Assert.NotNull(tweak!.Binding);
                Assert.NotEqual(RiskLevel.Deep, tweak.Risk);
            }
        }
    }

    [Fact]
    public void 简单优化应等于全部安全环保项()
    {
        var catalog = BuiltInCatalog.Create();
        var allSafeIds = catalog.All
            .Where(t => t.Risk == RiskLevel.Safe)
            .Select(t => t.Id)
            .ToHashSet(StringComparer.Ordinal);

        var simple = OptimizeStyles.Get(OptimizeStyle.Simple);

        Assert.Equal(allSafeIds, simple.TweakIds.ToHashSet(StringComparer.Ordinal));
        Assert.Equal(13, simple.TweakIds.Count);
    }

    [Fact]
    public void 性能优化应覆盖性能与电源分类的三项()
    {
        var catalog = BuiltInCatalog.Create();
        var expected = catalog.ByCategory(TweakCategories.Performance)
            .Select(t => t.Id)
            .ToHashSet(StringComparer.Ordinal);

        Assert.Equal(expected, OptimizeStyles.Get(OptimizeStyle.Performance).TweakIds
            .ToHashSet(StringComparer.Ordinal));
    }

    [Fact]
    public void 功耗与静音优化应聚焦降耗与减少打扰()
    {
        var power = OptimizeStyles.Get(OptimizeStyle.Power).TweakIds;
        Assert.Contains("Performance.DisableTaskbarAnimations", power);
        Assert.Contains("Privacy.DisableSuggestedContent", power);
        Assert.Contains("Privacy.DisableSoftLanding", power);
        Assert.Contains("Privacy.DisableSyncProviderNotification", power);
        Assert.DoesNotContain("Performance.EnableThumbnails", power);

        var quiet = OptimizeStyles.Get(OptimizeStyle.Quiet).TweakIds;
        Assert.Equal(
            ["Privacy.DisableSuggestedContent", "Privacy.DisableSoftLanding", "Privacy.DisableSyncProviderNotification"],
            quiet.ToArray());
    }

    [Fact]
    public void 未定义的风格取定义应抛出参数越界()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => OptimizeStyles.Get((OptimizeStyle)99));
    }
}
