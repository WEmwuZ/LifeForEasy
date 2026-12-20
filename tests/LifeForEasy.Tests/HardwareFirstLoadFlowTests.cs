using LifeForEasy.Core.Hardware;
using Xunit;

namespace LifeForEasy.Tests;

/// <summary>
/// A0.016 新增功能：硬件信息页首次管理员许可流程状态机（HardwareFirstLoadFlow）与提示文案键测试。
/// 纯逻辑，不依赖 UI 与偏好实现，不读写真实注册表。
/// </summary>
public sealed class HardwareFirstLoadFlowTests
{
    [Fact]
    public void 已允许读取且未处理时初始状态应为等待弹窗()
    {
        var flow = new HardwareFirstLoadFlow(isHardwareInfoAllowed: true, isAdminPromptHandled: false);

        Assert.Equal(HardwareFirstLoadPhase.NeedsPrompt, flow.Phase);
        Assert.True(flow.IsPromptPending);
        Assert.False(flow.IsLimited);
        Assert.False(flow.PromptHandled);
        Assert.Null(flow.LastStatusKey);
    }

    [Fact]
    public void 已处理过时初始状态应为常规模式()
    {
        var flow = new HardwareFirstLoadFlow(isHardwareInfoAllowed: true, isAdminPromptHandled: true);

        Assert.Equal(HardwareFirstLoadPhase.Normal, flow.Phase);
        Assert.False(flow.IsPromptPending);
        Assert.False(flow.IsLimited);
        Assert.True(flow.PromptHandled);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void 未允许读取硬件信息时不弹管理员许可(bool handled)
    {
        var flow = new HardwareFirstLoadFlow(isHardwareInfoAllowed: false, isAdminPromptHandled: handled);

        Assert.Equal(HardwareFirstLoadPhase.Normal, flow.Phase);
        Assert.False(flow.IsPromptPending);
        Assert.False(flow.IsLimited);
        Assert.Equal(handled, flow.PromptHandled);
    }

    [Fact]
    public void 初始状态解析应与构造一致()
    {
        Assert.Equal(HardwareFirstLoadPhase.NeedsPrompt, HardwareFirstLoadFlow.ResolveInitial(true, false));
        Assert.Equal(HardwareFirstLoadPhase.Normal, HardwareFirstLoadFlow.ResolveInitial(true, true));
        Assert.Equal(HardwareFirstLoadPhase.Normal, HardwareFirstLoadFlow.ResolveInitial(false, false));
        Assert.Equal(HardwareFirstLoadPhase.Normal, HardwareFirstLoadFlow.ResolveInitial(false, true));
    }

    [Fact]
    public void 允许应从等待弹窗进入管理员申请并标记已处理()
    {
        var flow = new HardwareFirstLoadFlow(true, false);

        var moved = flow.Allow();

        Assert.True(moved);
        Assert.Equal(HardwareFirstLoadPhase.RequestAdmin, flow.Phase);
        Assert.True(flow.PromptHandled);
        Assert.False(flow.IsPromptPending);
        Assert.False(flow.IsLimited);
        Assert.Equal(HardwareFirstLoadTextKeys.AdminRequesting, flow.LastStatusKey);
    }

    [Fact]
    public void 不允许应从等待弹窗进入有限模式并标记已处理()
    {
        var flow = new HardwareFirstLoadFlow(true, false);

        var moved = flow.Deny();

        Assert.True(moved);
        Assert.Equal(HardwareFirstLoadPhase.Limited, flow.Phase);
        Assert.True(flow.PromptHandled);
        Assert.True(flow.IsLimited);
        Assert.False(flow.IsPromptPending);
        Assert.Equal(HardwareFirstLoadTextKeys.LimitedMode, flow.LastStatusKey);
    }

    [Fact]
    public void 管理员采集成功应从申请进入完成()
    {
        var flow = new HardwareFirstLoadFlow(true, false);
        Assert.True(flow.Allow());

        var moved = flow.AdminSucceeded();

        Assert.True(moved);
        Assert.Equal(HardwareFirstLoadPhase.AdminCompleted, flow.Phase);
        Assert.False(flow.IsLimited);
        Assert.Equal(HardwareFirstLoadTextKeys.AdminSucceeded, flow.LastStatusKey);
    }

    [Fact]
    public void UAC取消或提权失败应从申请退回有限模式()
    {
        var flow = new HardwareFirstLoadFlow(true, false);
        Assert.True(flow.Allow());

        var moved = flow.AdminFailedOrCancelled();

        Assert.True(moved);
        Assert.Equal(HardwareFirstLoadPhase.Limited, flow.Phase);
        Assert.True(flow.IsLimited);
        Assert.Equal(HardwareFirstLoadTextKeys.AdminFailedLimited, flow.LastStatusKey);
    }

    [Theory]
    [InlineData(HardwareFirstLoadPhase.Normal)]
    [InlineData(HardwareFirstLoadPhase.Limited)]
    [InlineData(HardwareFirstLoadPhase.AdminCompleted)]
    public void 已处理或已结束时允许与不允许转移应被忽略且保持原阶段(HardwareFirstLoadPhase phase)
    {
        var flow = ArriveAt(phase);

        Assert.False(flow.Allow());
        Assert.False(flow.Deny());
        Assert.Equal(phase, flow.Phase);

        if (phase != HardwareFirstLoadPhase.AdminCompleted)
        {
            var status = flow.LastStatusKey;
            Assert.False(flow.AdminSucceeded());
            Assert.False(flow.AdminFailedOrCancelled());
            Assert.Equal(phase, flow.Phase);
            Assert.Equal(status, flow.LastStatusKey);
        }
    }

    [Fact]
    public void 等待弹窗阶段不能跳过允许直接标记管理员完成或失败()
    {
        var flow = new HardwareFirstLoadFlow(true, false);

        Assert.False(flow.AdminSucceeded());
        Assert.False(flow.AdminFailedOrCancelled());
        Assert.Equal(HardwareFirstLoadPhase.NeedsPrompt, flow.Phase);
        Assert.False(flow.PromptHandled);
        Assert.Null(flow.LastStatusKey);
    }

    [Fact]
    public void 管理员完成阶段不能再标记管理员完成或失败()
    {
        var flow = new HardwareFirstLoadFlow(true, false);
        Assert.True(flow.Allow());
        Assert.True(flow.AdminSucceeded());

        Assert.False(flow.AdminSucceeded());
        Assert.False(flow.AdminFailedOrCancelled());
        Assert.Equal(HardwareFirstLoadPhase.AdminCompleted, flow.Phase);
    }

    [Fact]
    public void 重复允许或重复拒绝只生效一次()
    {
        var allowFlow = new HardwareFirstLoadFlow(true, false);
        Assert.True(allowFlow.Allow());
        Assert.False(allowFlow.Allow());
        Assert.False(allowFlow.Deny());
        Assert.Equal(HardwareFirstLoadPhase.RequestAdmin, allowFlow.Phase);

        var denyFlow = new HardwareFirstLoadFlow(true, false);
        Assert.True(denyFlow.Deny());
        Assert.False(denyFlow.Deny());
        Assert.False(denyFlow.Allow());
        Assert.Equal(HardwareFirstLoadPhase.Limited, denyFlow.Phase);
    }

    [Theory]
    [InlineData(HardwareFirstLoadPhase.Normal)]
    [InlineData(HardwareFirstLoadPhase.Limited)]
    [InlineData(HardwareFirstLoadPhase.RequestAdmin)]
    public void 后续申请权限成功应结束有限模式标记管理员已完成(HardwareFirstLoadPhase phase)
    {
        var flow = ArriveAt(phase);

        var moved = flow.MarkAdminGranted();

        Assert.True(moved);
        Assert.Equal(HardwareFirstLoadPhase.AdminCompleted, flow.Phase);
        Assert.False(flow.IsLimited);
        Assert.Equal(HardwareFirstLoadTextKeys.AdminSucceeded, flow.LastStatusKey);
    }

    [Fact]
    public void 等待弹窗阶段不能直接被标记管理员已完成()
    {
        var flow = new HardwareFirstLoadFlow(true, false);

        Assert.False(flow.MarkAdminGranted());
        Assert.Equal(HardwareFirstLoadPhase.NeedsPrompt, flow.Phase);
    }

    [Fact]
    public void 已处理过进入常规模式后拒绝与允许均不改变状态()
    {
        var flow = new HardwareFirstLoadFlow(true, true);

        Assert.False(flow.Allow());
        Assert.False(flow.Deny());
        Assert.False(flow.AdminSucceeded());
        Assert.False(flow.AdminFailedOrCancelled());
        Assert.Equal(HardwareFirstLoadPhase.Normal, flow.Phase);
        Assert.True(flow.PromptHandled);
        Assert.Null(flow.LastStatusKey);
    }

    [Fact]
    public void 文案键应各自对应非空且不同的提示文案()
    {
        var keys = new[]
        {
            HardwareFirstLoadTextKeys.AdminRequesting,
            HardwareFirstLoadTextKeys.AdminSucceeded,
            HardwareFirstLoadTextKeys.LimitedMode,
            HardwareFirstLoadTextKeys.AdminFailedLimited,
        };
        var messages = keys.Select(HardwareFirstLoadMessages.ForKey).ToList();

        Assert.All(messages, m => Assert.False(string.IsNullOrWhiteSpace(m)));
        Assert.Equal(messages.Count, messages.Distinct().Count());
        Assert.Null(HardwareFirstLoadMessages.ForKey("Hardware.UnknownKey"));
        Assert.Null(HardwareFirstLoadMessages.ForKey(null));
    }

    [Fact]
    public void 有限模式提示应包含完整说明与申请权限入口()
    {
        Assert.Equal("当前为有限模式", HardwareFirstLoadMessages.LimitedModeTitle);
        Assert.Equal(HardwareFirstLoadMessages.LimitedModeHint, HardwareFirstLoadMessages.ForKey(HardwareFirstLoadTextKeys.LimitedMode));

        var hint = HardwareFirstLoadMessages.LimitedModeHint;
        Assert.Contains("当前为有限模式", hint);
        Assert.Contains("仅展示普通权限可读取的硬件信息", hint);
        Assert.Contains("TPM、BitLocker、VBS", hint);
        Assert.Contains("需要管理员权限", hint);
        Assert.Contains("申请权限", hint);
    }

    [Fact]
    public void UAC失败提示应说明有限模式与进阶内容需要管理员权限()
    {
        var hint = HardwareFirstLoadMessages.AdminFailedLimited;

        Assert.Equal(hint, HardwareFirstLoadMessages.ForKey(HardwareFirstLoadTextKeys.AdminFailedLimited));
        Assert.Contains("有限模式", hint);
        Assert.Contains("TPM、BitLocker、VBS", hint);
        Assert.Contains("需要管理员权限", hint);
        Assert.Contains("申请权限", hint);
    }

    [Fact]
    public void 管理员申请中与成功文案应语义清晰()
    {
        Assert.Contains("管理员权限", HardwareFirstLoadMessages.AdminRequesting);
        Assert.Contains("系统弹窗", HardwareFirstLoadMessages.AdminRequesting);
        Assert.Contains("已获得管理员权限", HardwareFirstLoadMessages.AdminSucceeded);
    }

    [Fact]
    public void 状态枚举值应稳定()
    {
        Assert.Equal(0, (int)HardwareFirstLoadPhase.NeedsPrompt);
        Assert.Equal(1, (int)HardwareFirstLoadPhase.RequestAdmin);
        Assert.Equal(2, (int)HardwareFirstLoadPhase.AdminCompleted);
        Assert.Equal(3, (int)HardwareFirstLoadPhase.Limited);
        Assert.Equal(4, (int)HardwareFirstLoadPhase.Normal);
        Assert.Equal(5, Enum.GetValues<HardwareFirstLoadPhase>().Length);
    }

    /// <summary>通过合法转移到达指定阶段，供“已处理”后的转移测试复用。</summary>
    private static HardwareFirstLoadFlow ArriveAt(HardwareFirstLoadPhase phase)
    {
        var flow = new HardwareFirstLoadFlow(true, phase == HardwareFirstLoadPhase.Normal);
        switch (phase)
        {
            case HardwareFirstLoadPhase.Normal:
                break;
            case HardwareFirstLoadPhase.Limited:
                Assert.True(flow.Deny());
                break;
            case HardwareFirstLoadPhase.RequestAdmin:
                Assert.True(flow.Allow());
                break;
            case HardwareFirstLoadPhase.AdminCompleted:
                Assert.True(flow.Allow());
                Assert.True(flow.AdminSucceeded());
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(phase));
        }

        return flow;
    }
}
