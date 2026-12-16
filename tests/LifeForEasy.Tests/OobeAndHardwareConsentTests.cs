using LifeForEasy.Core.Hardware;
using LifeForEasy.Core.Setup;
using LifeForEasy.Core.Tweaks;
using LifeForEasy.Core.Tweaks.BuiltIn;
using Xunit;

namespace LifeForEasy.Tests;

/// <summary>
/// OOBE 兴趣分类筛选与硬件信息许可门控测试。
/// </summary>
public sealed class OobeAndHardwareConsentTests
{
    private sealed class FakeDetector : IHardwareDetector
    {
        public int Calls { get; private set; }

        public HardwareSnapshot Detect()
        {
            Calls++;
            return new HardwareSnapshot(
                "Windows 11",
                "26100",
                "Test CPU",
                8,
                16L * 1024 * 1024 * 1024,
                [],
                DateTimeOffset.UtcNow);
        }
    }

    [Fact]
    public void 未允许时门控探测器不调用底层且返回空快照()
    {
        var fake = new FakeDetector();
        var allowed = false;
        var detector = new ConsentGatedHardwareDetector(fake, () => allowed);

        var snapshot = detector.Detect();

        Assert.Equal(0, fake.Calls);
        Assert.Empty(snapshot.Gpus);
        Assert.Equal(string.Empty, snapshot.CpuName);
        Assert.Equal(0, snapshot.TotalPhysicalMemoryBytes);
        Assert.False(detector.IsAllowed);
    }

    [Fact]
    public void 允许后门控探测器才调用底层()
    {
        var fake = new FakeDetector();
        var allowed = true;
        var detector = new ConsentGatedHardwareDetector(fake, () => allowed);

        var snapshot = detector.Detect();

        Assert.Equal(1, fake.Calls);
        Assert.Equal("Test CPU", snapshot.CpuName);

        // 许可动态撤销后立即恢复为空快照。
        allowed = false;
        var blocked = detector.Detect();
        Assert.Equal(1, fake.Calls);
        Assert.Equal(string.Empty, blocked.CpuName);
    }

    [Fact]
    public void 兴趣为空且未勾选全部展示时没有可展示分类()
    {
        var categories = SetupSteps.ResolveVisibleCategories([], includeUnselected: false);
        Assert.Empty(categories);
    }

    [Fact]
    public void 只展示兴趣标签选中的安全分类()
    {
        var categories = SetupSteps.ResolveVisibleCategories(["Privacy"], includeUnselected: false);

        Assert.Single(categories);
        Assert.Equal("Privacy", categories[0]);
    }

    [Fact]
    public void 勾选全部展示时忽略兴趣标签()
    {
        var categories = SetupSteps.ResolveVisibleCategories(["Privacy"], includeUnselected: true);

        Assert.Contains("Appearance", categories);
        Assert.Contains("Performance", categories);
        Assert.Contains("Privacy", categories);
        Assert.Contains("Storage", categories);
        Assert.DoesNotContain("DeepSystem", categories);
    }

    [Fact]
    public void 兴趣筛选只影响安全分类不影响深度步骤()
    {
        var catalog = BuiltInCatalog.Create();
        var states = catalog.All.ToDictionary(
            t => t.Id,
            _ => TweakState.NotApplied("关", "开"));

        var plan = SetupPlanBuilder.Build(
            catalog,
            states,
            includeAdvanced: true,
            includedCategories: ["Privacy"]);

        var categoryIds = plan.Groups.Select(g => g.Step.CategoryId).ToList();

        Assert.Contains("Privacy", categoryIds);
        Assert.Contains("DeepSystem", categoryIds);
        Assert.DoesNotContain("Appearance", categoryIds);
        Assert.DoesNotContain("Performance", categoryIds);
        Assert.DoesNotContain("Storage", categoryIds);
    }

    [Fact]
    public void 兴趣筛选与进阶关闭时深度步骤仍不进入计划()
    {
        var catalog = BuiltInCatalog.Create();
        var states = catalog.All.ToDictionary(
            t => t.Id,
            _ => TweakState.NotApplied("关", "开"));

        var plan = SetupPlanBuilder.Build(
            catalog,
            states,
            includeAdvanced: false,
            includedCategories: ["Privacy"]);

        Assert.DoesNotContain(plan.Groups, g => g.Step.IsAdvanced);
    }
}
