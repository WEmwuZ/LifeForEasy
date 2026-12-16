namespace LifeForEasy.Core.Abstractions;

/// <summary>配置项执行上下文的具体实现。</summary>
public sealed class TweakContext(IUserValueStore userValues) : ITweakContext
{
    /// <summary>用户级配置存储。</summary>
    public IUserValueStore UserValues { get; } = userValues
        ?? throw new ArgumentNullException(nameof(userValues));
}