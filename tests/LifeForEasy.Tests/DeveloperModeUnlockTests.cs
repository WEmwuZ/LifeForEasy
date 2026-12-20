using LifeForEasy.Core.Developer;
using Xunit;

namespace LifeForEasy.Tests;

/// <summary>
/// 新增-2：开发者模式隐藏入口“连续点击十次”规则与状态持久化测试。
/// 全部使用固定时间与内存存储，不启动应用、不接触真实 ApplicationData。
/// </summary>
public sealed class DeveloperModeUnlockTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 17, 12, 0, 0, TimeSpan.FromHours(8));

    /// <summary>内存键值后端：模拟 LocalSettings，记录每次写入的键与值。</summary>
    private sealed class InMemoryBoolBackend : IBooleanSettingsBackend
    {
        private readonly Dictionary<string, bool> _values;

        public InMemoryBoolBackend(Dictionary<string, bool>? shared = null)
            => _values = shared ?? new Dictionary<string, bool>(StringComparer.Ordinal);

        public List<(string Key, bool Value)> Writes { get; } = [];

        public bool TryGetBool(string key, out bool value) => _values.TryGetValue(key, out value);

        public void SetBool(string key, bool value)
        {
            _values[key] = value;
            Writes.Add((key, value));
        }

        public Dictionary<string, bool> Snapshot() => new(_values, StringComparer.Ordinal);
    }

    private static DeveloperUnlockResult ClickTimes(DeveloperUnlockTracker tracker, int count, int startIndex = 0, int stepMs = 200)
    {
        DeveloperUnlockResult last = default;
        for (var i = 0; i < count; i++)
        {
            last = tracker.RecordClick(Start.AddMilliseconds((startIndex + i) * stepMs));
        }

        return last;
    }

    [Fact]
    public void 连续点击十次应解锁且仅达标那一次标记刚解锁()
    {
        var tracker = new DeveloperUnlockTracker();

        for (var i = 0; i < 9; i++)
        {
            var middle = tracker.RecordClick(Start.AddMilliseconds(i * 200));
            Assert.Equal(i + 1, middle.ClickCount);
            Assert.False(middle.IsUnlocked);
            Assert.False(middle.JustUnlocked);
            Assert.False(tracker.IsUnlocked);
        }

        var final = tracker.RecordClick(Start.AddMilliseconds(9 * 200));

        Assert.Equal(DeveloperUnlockTracker.RequiredClicks, final.ClickCount);
        Assert.True(final.IsUnlocked);
        Assert.True(final.JustUnlocked);
        Assert.True(tracker.IsUnlocked);
        Assert.Equal(0, tracker.ClickCount);
    }

    [Fact]
    public void 不足十次不应解锁()
    {
        var tracker = new DeveloperUnlockTracker();

        var result = ClickTimes(tracker, 9);

        Assert.False(tracker.IsUnlocked);
        Assert.False(result.IsUnlocked);
        Assert.False(result.JustUnlocked);
        Assert.Equal(9, result.ClickCount);
        Assert.Equal(9, tracker.ClickCount);
    }

    [Fact]
    public void 间隔超过阈值时计数应从本次点击重新计为一()
    {
        var tracker = new DeveloperUnlockTracker();

        ClickTimes(tracker, 5);
        Assert.Equal(5, tracker.ClickCount);

        // 距上次点击 2.001 秒：超过 2 秒阈值，本次重新计为 1。
        var afterGap = tracker.RecordClick(Start.AddMilliseconds(4 * 200 + 2001));
        Assert.Equal(1, afterGap.ClickCount);
        Assert.False(afterGap.IsUnlocked);
        Assert.False(tracker.IsUnlocked);

        // 重置后再点 8 次只有 9 次，仍不解锁（起点紧接上一次点击，间隔 199ms）。
        ClickTimes(tracker, 8, startIndex: 15);
        Assert.False(tracker.IsUnlocked);
        Assert.Equal(9, tracker.ClickCount);
    }

    [Fact]
    public void 间隔恰好等于阈值应保持连续()
    {
        var tracker = new DeveloperUnlockTracker();

        for (var i = 0; i < 10; i++)
        {
            // 每次间隔恰好 2000 毫秒，不应重置。
            tracker.RecordClick(Start.AddSeconds(i * 2));
        }

        Assert.True(tracker.IsUnlocked);
    }

    [Fact]
    public void 慢速点击累计不会解锁()
    {
        var tracker = new DeveloperUnlockTracker();

        // 每次间隔 2.5 秒，连续点 15 次也永远停在 1。
        for (var i = 0; i < 15; i++)
        {
            var result = tracker.RecordClick(Start.AddMilliseconds(i * 2500));
            Assert.Equal(1, result.ClickCount);
            Assert.False(result.IsUnlocked);
        }
    }

    [Fact]
    public void 点击时间倒退应视为不连续并重置()
    {
        var tracker = new DeveloperUnlockTracker();

        ClickTimes(tracker, 4);
        var back = tracker.RecordClick(Start.AddMilliseconds(100));
        Assert.Equal(1, back.ClickCount);
        Assert.False(back.IsUnlocked);
    }

    [Fact]
    public void 解锁后继续点击不应重复触发解锁()
    {
        var tracker = new DeveloperUnlockTracker();
        ClickTimes(tracker, 10);
        Assert.True(tracker.IsUnlocked);

        for (var i = 0; i < 15; i++)
        {
            var result = tracker.RecordClick(Start.AddHours(1).AddMilliseconds(i * 100));

            Assert.True(result.IsUnlocked);
            Assert.False(result.JustUnlocked);
            Assert.Equal(0, result.ClickCount);
        }

        Assert.True(tracker.IsUnlocked);
    }

    [Fact]
    public void Reset应清空计数与解锁态()
    {
        var tracker = new DeveloperUnlockTracker();
        ClickTimes(tracker, 6);
        Assert.Equal(6, tracker.ClickCount);

        tracker.Reset();
        Assert.Equal(0, tracker.ClickCount);
        Assert.False(tracker.IsUnlocked);
        Assert.Null(tracker.LastClickAt);

        var next = tracker.RecordClick(Start.AddDays(1));
        Assert.Equal(1, next.ClickCount);
        Assert.False(next.IsUnlocked);
    }

    [Fact]
    public void RestoreUnlocked应恢复解锁态且不重复触发()
    {
        var tracker = new DeveloperUnlockTracker();
        ClickTimes(tracker, 10);

        tracker.RestoreUnlocked();
        var result = tracker.RecordClick(Start.AddDays(1));

        Assert.True(tracker.IsUnlocked);
        Assert.True(result.IsUnlocked);
        Assert.False(result.JustUnlocked);
    }

    [Fact]
    public void 解锁应持久化到开发者模式键且新实例读取保持()
    {
        var shared = new Dictionary<string, bool>(StringComparer.Ordinal);
        var backend = new InMemoryBoolBackend(shared);
        var settings = new CommunityTutorialSettings(new CommunityTutorialStore(backend));

        Assert.False(settings.DeveloperModeEnabled);

        // 模拟 UI 层连续点击十次后写入持久化。
        var tracker = new DeveloperUnlockTracker();
        DeveloperUnlockResult last = default;
        for (var i = 0; i < 10; i++)
        {
            last = tracker.RecordClick(Start.AddMilliseconds(i * 150));
        }

        Assert.True(last.JustUnlocked);
        settings.EnterDeveloperMode();

        Assert.Equal([(CommunityTutorialKeys.DeveloperMode, true)], backend.Writes);
        Assert.True(shared[CommunityTutorialKeys.DeveloperMode]);

        // 模拟重启：新的存储对象共享同一份落盘数据，状态应保持。
        var restarted = new CommunityTutorialSettings(new CommunityTutorialStore(new InMemoryBoolBackend(shared)));
        Assert.True(restarted.DeveloperModeEnabled);
        Assert.True(restarted.IsModuleAvailable);
    }

    [Fact]
    public void 重复写入相同状态不应产生多余持久化写操作()
    {
        var backend = new InMemoryBoolBackend();
        var settings = new CommunityTutorialSettings(new CommunityTutorialStore(backend));
        var changes = 0;
        settings.Changed += (_, _) => changes++;

        settings.EnterDeveloperMode();
        settings.EnterDeveloperMode();
        settings.ExitDeveloperMode();
        settings.ExitDeveloperMode();

        Assert.Equal([(CommunityTutorialKeys.DeveloperMode, true), (CommunityTutorialKeys.DeveloperMode, false)], backend.Writes);
        Assert.Equal(2, changes);
    }
}
