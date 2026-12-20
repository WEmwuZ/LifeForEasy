using LifeForEasy.Core.Developer;
using Xunit;

namespace LifeForEasy.Tests;

/// <summary>
/// A0.020：开发者模式入口流程测试（连续点击十次 → 管理员权限申请 → 成功才持久化）。
/// 全部使用内存存储与注入的委托，不启动应用、不弹真实 UAC、不接触真实 ApplicationData。
/// </summary>
public sealed class DeveloperModeEntryTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 18, 12, 0, 0, TimeSpan.FromHours(8));

    /// <summary>内存键值后端：记录每次写入的键与值。</summary>
    private sealed class InMemoryBoolBackend : IBooleanSettingsBackend
    {
        private readonly Dictionary<string, bool> _values = new(StringComparer.Ordinal);

        public List<(string Key, bool Value)> Writes { get; } = [];

        public bool TryGetBool(string key, out bool value) => _values.TryGetValue(key, out value);

        public void SetBool(string key, bool value)
        {
            _values[key] = value;
            Writes.Add((key, value));
        }

        public bool Contains(string key) => _values.ContainsKey(key);
    }

    /// <summary>每组测试的独立夹具：内存持久化 + 可注入的是否提升/授权请求委托。</summary>
    private sealed class Fixture
    {
        public Fixture(Func<bool>? isElevated = null, Func<Task<bool>>? requestElevation = null)
        {
            Backend = new InMemoryBoolBackend();
            Settings = new CommunityTutorialSettings(new CommunityTutorialStore(Backend));
            RequestElevation = requestElevation ?? (() => Task.FromResult(true));
            Flow = new DeveloperModeEntryFlow(
                Settings,
                isElevated ?? (() => false),
                () =>
                {
                    RequestCount++;
                    return RequestElevation();
                });
        }

        public InMemoryBoolBackend Backend { get; }

        public CommunityTutorialSettings Settings { get; }

        public DeveloperModeEntryFlow Flow { get; }

        public Func<Task<bool>> RequestElevation { get; }

        public int RequestCount { get; private set; }
    }

    /// <summary>在干净计数下连续点击 10 次（每次间隔 150ms），返回第 10 次是否触发进入流程。</summary>
    private static bool ClickTenTimes(DeveloperModeEntryFlow flow, DateTimeOffset start)
    {
        var triggered = false;
        for (var i = 0; i < DeveloperUnlockTracker.RequiredClicks; i++)
        {
            triggered = flow.RecordClick(start.AddMilliseconds(i * 150));
        }

        return triggered;
    }

    [Fact]
    public void 不足十次不应触发进入流程()
    {
        var fixture = new Fixture();

        for (var i = 0; i < 9; i++)
        {
            Assert.False(fixture.Flow.RecordClick(Start.AddMilliseconds(i * 150)));
        }

        Assert.Equal(9, fixture.Flow.ClickCount);
        Assert.Equal(0, fixture.RequestCount);
        Assert.False(fixture.Settings.DeveloperModeEnabled);
    }

    [Fact]
    public void 入口点击间隔超过两秒应从本次重新计数且不触发()
    {
        var fixture = new Fixture();

        for (var i = 0; i < 12; i++)
        {
            Assert.False(fixture.Flow.RecordClick(Start.AddMilliseconds(i * 2500)));
        }

        Assert.Equal(1, fixture.Flow.ClickCount);
        Assert.Equal(0, fixture.RequestCount);
    }

    [Fact]
    public async Task 已提升时点满十次应直接进入开发者模式并持久化()
    {
        var fixture = new Fixture(isElevated: () => true);

        Assert.True(ClickTenTimes(fixture.Flow, Start));
        var result = await fixture.Flow.TryEnterAsync();

        Assert.True(result.Entered);
        Assert.Equal(DeveloperModeEntryOutcome.EnteredWithExistingElevation, result.Outcome);
        Assert.Equal(0, fixture.RequestCount);
        Assert.True(fixture.Settings.DeveloperModeEnabled);
        Assert.Equal([(CommunityTutorialKeys.DeveloperMode, true)], fixture.Backend.Writes);
        Assert.False(fixture.Flow.IsInProgress);
    }

    [Fact]
    public async Task 未提升时授权成功应进入开发者模式并持久化()
    {
        var fixture = new Fixture(isElevated: () => false, requestElevation: () => Task.FromResult(true));

        Assert.True(ClickTenTimes(fixture.Flow, Start));
        var result = await fixture.Flow.TryEnterAsync();

        Assert.True(result.Entered);
        Assert.Equal(DeveloperModeEntryOutcome.EnteredAfterAuthorization, result.Outcome);
        Assert.Equal(1, fixture.RequestCount);
        Assert.True(fixture.Settings.DeveloperModeEnabled);
        Assert.Equal([(CommunityTutorialKeys.DeveloperMode, true)], fixture.Backend.Writes);
        Assert.Equal(0, fixture.Flow.ClickCount);
    }

    [Fact]
    public async Task 未提升时取消或失败不应进入开发者模式且不写持久化()
    {
        var fixture = new Fixture(isElevated: () => false, requestElevation: () => Task.FromResult(false));

        Assert.True(ClickTenTimes(fixture.Flow, Start));
        var result = await fixture.Flow.TryEnterAsync();

        Assert.False(result.Entered);
        Assert.Equal(DeveloperModeEntryOutcome.AuthorizationDenied, result.Outcome);
        Assert.Equal(1, fixture.RequestCount);
        Assert.False(fixture.Settings.DeveloperModeEnabled);
        Assert.Empty(fixture.Backend.Writes);
        Assert.False(fixture.Backend.Contains(CommunityTutorialKeys.DeveloperMode));
        Assert.False(fixture.Flow.IsInProgress);
        Assert.Equal(0, fixture.Flow.ClickCount);
    }

    [Fact]
    public async Task 申请管理员权限抛出异常应按失败处理且不进入()
    {
        var fixture = new Fixture(
            isElevated: () => false,
            requestElevation: () => throw new InvalidOperationException("模拟提权失败"));

        Assert.True(ClickTenTimes(fixture.Flow, Start));
        var result = await fixture.Flow.TryEnterAsync();

        Assert.False(result.Entered);
        Assert.Equal(DeveloperModeEntryOutcome.AuthorizationDenied, result.Outcome);
        Assert.Equal(1, fixture.RequestCount);
        Assert.False(fixture.Settings.DeveloperModeEnabled);
        Assert.Empty(fixture.Backend.Writes);
        Assert.False(fixture.Flow.IsInProgress);
    }

    [Fact]
    public async Task 申请管理员权限异步失败应按失败处理且不进入()
    {
        var fixture = new Fixture(
            isElevated: () => false,
            requestElevation: () => Task.FromException<bool>(new InvalidOperationException("模拟提权超时")));

        Assert.True(ClickTenTimes(fixture.Flow, Start));
        var result = await fixture.Flow.TryEnterAsync();

        Assert.False(result.Entered);
        Assert.Equal(DeveloperModeEntryOutcome.AuthorizationDenied, result.Outcome);
        Assert.False(fixture.Settings.DeveloperModeEnabled);
        Assert.Empty(fixture.Backend.Writes);
    }

    [Fact]
    public async Task 授权进行中重复触发不应重复请求管理员权限()
    {
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var fixture = new Fixture(isElevated: () => false, requestElevation: () => gate.Task);

        Assert.True(ClickTenTimes(fixture.Flow, Start));
        var first = fixture.Flow.TryEnterAsync();

        Assert.True(fixture.Flow.IsInProgress);
        Assert.False(first.IsCompleted);

        // 进行中点击不再计数/触发；再次 TryEnterAsync 直接返回 Busy，不发起第二次授权请求。
        Assert.False(fixture.Flow.RecordClick(Start.AddSeconds(10)));
        var second = await fixture.Flow.TryEnterAsync();

        Assert.Equal(DeveloperModeEntryOutcome.Busy, second.Outcome);
        Assert.False(second.Entered);
        Assert.Equal(1, fixture.RequestCount);
        Assert.False(fixture.Settings.DeveloperModeEnabled);
        Assert.Empty(fixture.Backend.Writes);

        gate.SetResult(true);
        var firstResult = await first;

        Assert.True(firstResult.Entered);
        Assert.Equal(DeveloperModeEntryOutcome.EnteredAfterAuthorization, firstResult.Outcome);
        Assert.Equal(1, fixture.RequestCount);
        Assert.True(fixture.Settings.DeveloperModeEnabled);
        Assert.Equal([(CommunityTutorialKeys.DeveloperMode, true)], fixture.Backend.Writes);
        Assert.False(fixture.Flow.IsInProgress);
    }

    [Fact]
    public async Task 授权失败后应重新计数并可再次连点十次重试成功()
    {
        var authorized = false;
        var fixture = new Fixture(isElevated: () => false, requestElevation: () => Task.FromResult(authorized));

        Assert.True(ClickTenTimes(fixture.Flow, Start));
        var failed = await fixture.Flow.TryEnterAsync();

        Assert.False(failed.Entered);
        Assert.False(fixture.Settings.DeveloperModeEnabled);
        Assert.Empty(fixture.Backend.Writes);
        Assert.Equal(0, fixture.Flow.ClickCount);

        // 失败后重新累计：只点 9 次不触发。
        var retryStart = Start.AddSeconds(10);
        for (var i = 0; i < 9; i++)
        {
            Assert.False(fixture.Flow.RecordClick(retryStart.AddMilliseconds(i * 150)));
        }

        Assert.Equal(9, fixture.Flow.ClickCount);
        Assert.Equal(1, fixture.RequestCount);

        // 第十次触发第二次进入流程；这次授权成功。
        authorized = true;
        Assert.True(fixture.Flow.RecordClick(retryStart.AddMilliseconds(9 * 150)));
        var retried = await fixture.Flow.TryEnterAsync();

        Assert.True(retried.Entered);
        Assert.Equal(DeveloperModeEntryOutcome.EnteredAfterAuthorization, retried.Outcome);
        Assert.Equal(2, fixture.RequestCount);
        Assert.True(fixture.Settings.DeveloperModeEnabled);
        Assert.Equal([(CommunityTutorialKeys.DeveloperMode, true)], fixture.Backend.Writes);
    }

    [Fact]
    public async Task 已进入开发者模式后不应再次申请管理员权限()
    {
        var fixture = new Fixture();
        fixture.Settings.EnterDeveloperMode();
        fixture.Backend.Writes.Clear();

        Assert.False(fixture.Flow.RecordClick(Start));
        var result = await fixture.Flow.TryEnterAsync();

        Assert.True(result.Entered);
        Assert.Equal(DeveloperModeEntryOutcome.AlreadyDeveloperMode, result.Outcome);
        Assert.Equal(0, fixture.RequestCount);
        Assert.Empty(fixture.Backend.Writes);
    }
}
