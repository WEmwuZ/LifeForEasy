using LifeForEasy.Core.Catalog;
using LifeForEasy.Core.Modules;
using Xunit;

namespace LifeForEasy.Tests;

/// <summary>模块开关与软件导航条目测试。</summary>
public sealed class ModuleAndCatalogTests
{
    [Fact]
    public void 可选功能应默认关闭()
    {
        var registry = BuiltInModules.CreateRegistry();
        var overrides = new Dictionary<string, bool>();

        Assert.False(registry.IsEnabled(BuiltInModules.Catalog, overrides));
        Assert.False(registry.IsEnabled(BuiltInModules.News, overrides));
        Assert.False(registry.IsEnabled(BuiltInModules.GpuGuides, overrides));

        // 硬件信息与优化功能是常驻能力，默认开启。
        Assert.True(registry.IsEnabled(BuiltInModules.Hardware, overrides));
        Assert.True(registry.IsEnabled(BuiltInModules.Optimize, overrides));
    }

    [Fact]
    public void 初始化不应再作为模块存在()
    {
        var registry = BuiltInModules.CreateRegistry();

        // 初始化已改为首次启动弹窗，注册表里不应再有该模块。
        Assert.DoesNotContain(registry.All, m => m.Id == "setup");
    }

    [Fact]
    public void 用户可覆盖模块开关()
    {
        var registry = BuiltInModules.CreateRegistry();
        var overrides = new Dictionary<string, bool> { [BuiltInModules.Catalog] = true };

        Assert.True(registry.IsEnabled(BuiltInModules.Catalog, overrides));
        Assert.DoesNotContain(registry.VisibleModules(new Dictionary<string, bool>()),
            m => m.Id == BuiltInModules.Catalog);
        Assert.Contains(registry.VisibleModules(overrides), m => m.Id == BuiltInModules.Catalog);
    }

    [Fact]
    public void 可选功能在未启用时不应出现在导航中()
    {
        var registry = BuiltInModules.CreateRegistry();
        var visible = registry.VisibleModules(new Dictionary<string, bool>());

        Assert.DoesNotContain(visible, m => m.Id == BuiltInModules.GpuGuides);
        Assert.DoesNotContain(visible, m => m.Id == BuiltInModules.News);
        Assert.DoesNotContain(visible, m => m.Id == BuiltInModules.Catalog);

        // 常驻模块与设置始终可见。
        Assert.Contains(visible, m => m.Id == BuiltInModules.Optimize);
        Assert.Contains(visible, m => m.Id == BuiltInModules.Settings);
    }

    [Fact]
    public void 商店条目应生成PDP深链接与网页兜底()
    {
        var item = new CatalogItem(
            "vscode", "Visual Studio Code", "Dev", "Microsoft",
            CatalogSourceKind.MicrosoftStore, StoreProductId: "XP9KHM4BK9FZ7Q");

        Assert.Equal("ms-windows-store://pdp/?ProductId=XP9KHM4BK9FZ7Q", item.BuildStoreUri());
        Assert.Equal("https://apps.microsoft.com/detail/XP9KHM4BK9FZ7Q", item.BuildStoreWebUri());
        Assert.Null(item.BuildWingetCommandText());
    }

    [Fact]
    public void Winget条目只生成命令文本不执行()
    {
        var item = new CatalogItem(
            "7zip", "7-Zip", "Utility", "Igor Pavlov",
            CatalogSourceKind.WingetCommand, WingetId: "7zip.7zip");

        Assert.Equal("winget install --id 7zip.7zip -e", item.BuildWingetCommandText());
    }

    [Fact]
    public void 缺少ProductId时不应生成商店链接()
    {
        var item = new CatalogItem(
            "x", "X", "Cat", "Pub",
            CatalogSourceKind.OfficialWebsite, OfficialUrl: "https://example.com");

        Assert.Null(item.BuildStoreUri());
        Assert.Null(item.BuildStoreWebUri());
    }
}
