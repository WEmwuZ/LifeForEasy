namespace LifeForEasy.Core.Elevation;

/// <summary>把 <see cref="ElevatedLauncher"/> 适配成 <see cref="IElevatedExecutor"/>。</summary>
public sealed class LauncherElevatedExecutor : IElevatedExecutor
{
    private readonly ElevatedLauncher _launcher;

    public LauncherElevatedExecutor(ElevatedLauncher launcher)
    {
        ArgumentNullException.ThrowIfNull(launcher);
        _launcher = launcher;
    }

    /// <summary>助手存在且白名单非空时才认为可用。</summary>
    public bool IsAvailable
        => _launcher.HelperAvailable && ElevatedWhitelist.Count > 0;

    /// <summary>执行提权请求。</summary>
    public ElevatedResponse Execute(ElevatedRequest request) => _launcher.Execute(request);
}