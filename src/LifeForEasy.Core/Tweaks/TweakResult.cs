namespace LifeForEasy.Core.Tweaks;

/// <summary>应用或回滚操作的结果。</summary>
public sealed record TweakResult(bool Success, string? Message = null)
{
    public static TweakResult Ok(string? message = null) => new(true, message);

    public static TweakResult Fail(string message) => new(false, message);

    public static TweakResult Skipped(string reason) => new(true, reason);
}