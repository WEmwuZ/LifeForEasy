using LifeForEasy.Core.Modules;
using LifeForEasy.Core.Setup;
using Xunit;

namespace LifeForEasy.Tests;

/// <summary>新增-2：首次启动「可选功能」弹窗的默认勾选与确认/取消写入规则测试。</summary>
public sealed class OptionalFeaturesSetupTests
{
    private sealed class FakeOptionalFeaturesStore : IOptionalFeaturesStore
    {
        public Dictionary<string, bool> Modules { get; } = new(StringComparer.Ordinal);

        public List<(string ModuleId, bool Enabled)> WriteLog { get; } = [];

        public int WriteCount => WriteLog.Count;

        public bool OptionalFeaturesChosen { get; set; }

        public void SetModuleEnabled(string moduleId, bool enabled)
        {
            Modules[moduleId] = enabled;
            WriteLog.Add((moduleId, enabled));
        }
    }

    [Fact]
    public void 默认应选中软件导航与科技资讯且不选中显卡引导()
    {
        var defaults = OptionalFeaturesSetup.DefaultSelection;

        Assert.True(defaults.CatalogEnabled);
        Assert.True(defaults.NewsEnabled);
        Assert.False(defaults.GpuGuidesEnabled);
    }

    [Fact]
    public void 确认时应显式写入三项且未勾选的显卡引导写入false()
    {
        var store = new FakeOptionalFeaturesStore();
        var selection = new OptionalFeaturesSelection(
            CatalogEnabled: true,
            NewsEnabled: true,
            GpuGuidesEnabled: false);

        var wrote = OptionalFeaturesSetup.ApplyIfConfirmed(store, confirmed: true, selection);

        Assert.True(wrote);
        Assert.Equal(3, store.WriteCount);
        Assert.Equal(
            [
                (BuiltInModules.Catalog, true),
                (BuiltInModules.News, true),
                (BuiltInModules.GpuGuides, false),
            ],
            store.WriteLog);
        Assert.True(store.Modules[BuiltInModules.Catalog]);
        Assert.True(store.Modules[BuiltInModules.News]);
        Assert.False(store.Modules[BuiltInModules.GpuGuides]);
        Assert.True(store.OptionalFeaturesChosen);
    }

    [Fact]
    public void 确认时未勾选的项应明确写入false覆盖旧值()
    {
        var store = new FakeOptionalFeaturesStore();
        store.Modules[BuiltInModules.Catalog] = true;
        store.Modules[BuiltInModules.News] = true;
        store.Modules[BuiltInModules.GpuGuides] = false;

        var selection = new OptionalFeaturesSelection(
            CatalogEnabled: false,
            NewsEnabled: false,
            GpuGuidesEnabled: true);

        var wrote = OptionalFeaturesSetup.ApplyIfConfirmed(store, confirmed: true, selection);

        Assert.True(wrote);
        Assert.Equal(3, store.WriteCount);
        Assert.False(store.Modules[BuiltInModules.Catalog]);
        Assert.False(store.Modules[BuiltInModules.News]);
        Assert.True(store.Modules[BuiltInModules.GpuGuides]);
        Assert.True(store.OptionalFeaturesChosen);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void 取消或关闭时不覆盖已有模块设置且不修改已选择标志(bool initiallyChosen)
    {
        var store = new FakeOptionalFeaturesStore();
        store.Modules[BuiltInModules.Catalog] = false;
        store.Modules[BuiltInModules.News] = false;
        store.Modules[BuiltInModules.GpuGuides] = true;
        store.OptionalFeaturesChosen = initiallyChosen;

        // 即使弹窗当前勾选与已有设置不同，取消也不写入任何值。
        var selection = new OptionalFeaturesSelection(
            CatalogEnabled: true,
            NewsEnabled: true,
            GpuGuidesEnabled: false);

        var wrote = OptionalFeaturesSetup.ApplyIfConfirmed(store, confirmed: false, selection);

        Assert.False(wrote);
        Assert.Equal(0, store.WriteCount);
        Assert.False(store.Modules[BuiltInModules.Catalog]);
        Assert.False(store.Modules[BuiltInModules.News]);
        Assert.True(store.Modules[BuiltInModules.GpuGuides]);
        Assert.Equal(initiallyChosen, store.OptionalFeaturesChosen);
    }

    [Fact]
    public void 确认动作应拒绝空存储或空选择()
    {
        var store = new FakeOptionalFeaturesStore();

        Assert.Throws<ArgumentNullException>(() =>
            OptionalFeaturesSetup.ApplyIfConfirmed(null!, true, OptionalFeaturesSetup.DefaultSelection));
        Assert.Throws<ArgumentNullException>(() =>
            OptionalFeaturesSetup.ApplyIfConfirmed(store, true, null!));
        Assert.Equal(0, store.WriteCount);
    }
}
