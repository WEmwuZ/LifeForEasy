namespace LifeForEasy.Core.Elevation;

/// <summary>
/// 提权执行抽象。Core 通过它把深度项交给提权助手，
/// 而测试可以注入假实现，不需要真的触发 UAC。
/// </summary>
public interface IElevatedExecutor
{
    /// <summary>提权通道是否可用（助手存在且白名单非空）。</summary>
    bool IsAvailable { get; }

    /// <summary>执行一次提权请求。</summary>
    ElevatedResponse Execute(ElevatedRequest request);
}