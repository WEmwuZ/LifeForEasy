namespace LifeForEasy.Core.Abstractions;

/// <summary>
/// 配置项执行上下文。检测、应用、回滚三项操作都通过它访问系统。
/// </summary>
public interface ITweakContext
{
    /// <summary>用户级配置存储。</summary>
    IUserValueStore UserValues { get; }
}