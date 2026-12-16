using LifeForEasy.Core.Tweaks;
using LifeForEasy.Core.Tweaks.BuiltIn;
using Xunit;

namespace LifeForEasy.Tests;

/// <summary>配置项目录的依赖、冲突与排序校验。</summary>
public sealed class TweakCatalogTests
{
    private static TweakDefinition Make(string id, string[]? dependsOn = null, string[]? conflictsWith = null) => new()
    {
        Id = id,
        DisplayNameKey = id,
        CategoryId = TweakCategories.Appearance,
        Risk = RiskLevel.Safe,
        Scope = TweakScope.CurrentUser,
        DependsOn = dependsOn ?? [],
        ConflictsWith = conflictsWith ?? [],
    };

    [Fact]
    public void 缺失依赖应被预检拦截()
    {
        var catalog = new TweakCatalog()
            .Register(Make("A"))
            .Register(Make("B", dependsOn: ["A"]));

        var report = catalog.Preflight(["B"]);

        Assert.False(report.IsValid);
        Assert.Contains(report.Errors, e => e.Contains("依赖"));
    }

    [Fact]
    public void 冲突项应被预检拦截()
    {
        var catalog = new TweakCatalog()
            .Register(Make("A", conflictsWith: ["B"]))
            .Register(Make("B"));

        var report = catalog.Preflight(["A", "B"]);

        Assert.False(report.IsValid);
        Assert.Contains(report.Errors, e => e.Contains("冲突"));
    }

    [Fact]
    public void 循环依赖应被检出()
    {
        var catalog = new TweakCatalog()
            .Register(Make("A", dependsOn: ["B"]))
            .Register(Make("B", dependsOn: ["A"]));

        var report = catalog.Preflight(["A", "B"]);

        Assert.False(report.IsValid);
        Assert.Contains(report.Errors, e => e.Contains("循环依赖"));
    }

    [Fact]
    public void 执行顺序应保证依赖项先执行()
    {
        var catalog = new TweakCatalog()
            .Register(Make("Base"))
            .Register(Make("Child", dependsOn: ["Base"]));

        var order = catalog.ResolveExecutionOrder(["Child", "Base"]);

        Assert.Equal(["Base", "Child"], order.Select(t => t.Id));
    }

    [Fact]
    public void 重复Id应抛异常()
    {
        var catalog = new TweakCatalog().Register(Make("A"));
        Assert.Throws<InvalidOperationException>(() => catalog.Register(Make("A")));
    }

    [Fact]
    public void 内置配置项应全部带有分类()
    {
        var catalog = BuiltInCatalog.Create();
        Assert.NotEmpty(catalog.All);
        Assert.All(catalog.All, t => Assert.False(string.IsNullOrWhiteSpace(t.CategoryId)));
    }
}