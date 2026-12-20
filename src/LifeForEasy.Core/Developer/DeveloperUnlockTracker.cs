namespace LifeForEasy.Core.Developer;

/// <summary>一次隐藏入口点击后的状态快照。</summary>
/// <param name="ClickCount">当前连续点击计数；刚刚解锁时为 <see cref="DeveloperUnlockTracker.RequiredClicks"/>。</param>
/// <param name="IsUnlocked">是否已解锁（解锁后一直保持，直到 <see cref="DeveloperUnlockTracker.Reset"/>）。</param>
/// <param name="JustUnlocked">本次点击是否恰好完成解锁（只会在达标的那一次为 true）。</param>
public readonly record struct DeveloperUnlockResult(int ClickCount, bool IsUnlocked, bool JustUnlocked);

/// <summary>
/// 隐藏入口的“连续点击十次”规则，纯逻辑、不依赖 WinUI。
/// 规则：
///   1. 每次点击计数 +1；相邻两次点击间隔超过 <see cref="ClickInterval"/> 时，从本次点击重新计为 1；
///   2. 时间倒退（两次点击时间差为负）同样视为不连续，重新计为 1；
///   3. 达到 <see cref="RequiredClicks"/> 次即解锁，解锁后继续点击不会重复触发；
///   4. <see cref="Reset"/> 清空计数与解锁态，用于退出开发者模式后重新累计。
/// </summary>
public sealed class DeveloperUnlockTracker
{
    /// <summary>解锁所需的连续点击次数。</summary>
    public const int RequiredClicks = 10;

    /// <summary>相邻两次点击的最大有效间隔；严格大于该间隔会重置计数。</summary>
    public static readonly TimeSpan ClickInterval = TimeSpan.FromSeconds(2);

    private int _clickCount;
    private DateTimeOffset? _lastClickAt;

    /// <summary>当前连续点击计数（解锁后为 0）。</summary>
    public int ClickCount => _clickCount;

    /// <summary>是否已经解锁；解锁后保持 true，直到调用 <see cref="Reset"/>。</summary>
    public bool IsUnlocked { get; private set; }

    /// <summary>最近一次有效点击的时间；解锁或重置后为 null。</summary>
    public DateTimeOffset? LastClickAt => _lastClickAt;

    /// <summary>记录一次点击并返回最新状态。</summary>
    /// <param name="now">本次点击的时间，由调用方注入（UI 传当前时间，测试传固定时间）。</param>
    public DeveloperUnlockResult RecordClick(DateTimeOffset now)
    {
        if (IsUnlocked)
        {
            return new DeveloperUnlockResult(0, true, false);
        }

        if (_lastClickAt is { } last)
        {
            var gap = now - last;
            if (gap > ClickInterval || gap < TimeSpan.Zero)
            {
                _clickCount = 0;
            }
        }

        _clickCount++;
        _lastClickAt = now;

        if (_clickCount >= RequiredClicks)
        {
            IsUnlocked = true;
            _clickCount = 0;
            _lastClickAt = null;
            return new DeveloperUnlockResult(RequiredClicks, true, true);
        }

        return new DeveloperUnlockResult(_clickCount, false, false);
    }

    /// <summary>清空点击计数与解锁态，重新等待下一次连击。</summary>
    public void Reset()
    {
        _clickCount = 0;
        _lastClickAt = null;
        IsUnlocked = false;
    }

    /// <summary>将追踪器置为已解锁且不触发 <see cref="DeveloperUnlockResult.JustUnlocked"/>（用于从持久化恢复）。</summary>
    public void RestoreUnlocked()
    {
        _clickCount = 0;
        _lastClickAt = null;
        IsUnlocked = true;
    }
}
