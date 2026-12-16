using LifeForEasy.Core.Abstractions;
using LifeForEasy.Core.Elevation;
using LifeForEasy.Core.Hardware;
using LifeForEasy.Core.Snapshots;
using LifeForEasy.Core.Tweaks;
using LifeForEasy.Core.Tweaks.BuiltIn;

namespace LifeForEasy.App.WinUI.Services;

/// <summary>
/// 应用级服务容器。手工装配，保持依赖关系一眼可见。
/// </summary>
public sealed class AppServices : IDisposable
{
    private static readonly Lazy<AppServices> LazyInstance = new(() => new AppServices());

    private bool _disposed;

    /// <summary>全局单例。</summary>
    public static AppServices Current => LazyInstance.Value;

    private AppServices()
    {
        UserValues = new RegistryUserValueStore();
        Context = new TweakContext(UserValues);
        Catalog = BuiltInCatalog.Create();

        // 快照必须持久化：用户"应用 → 关程序 → 再打开 → 还原"是基本路径。
        SnapshotStore = CreateSnapshotStore();

        ElevatedLauncher = new ElevatedLauncher(ResolveHelperPath());
        ElevatedExecutor = new LauncherElevatedExecutor(ElevatedLauncher);

        Engine = new TweakEngine(Catalog, Context, SnapshotStore, ElevatedExecutor);
        Preferences = new UserPreferences();

        // 所有硬件读取都必须经过许可门：用户不允许时直接返回空快照，
        // 不会调用真实的 WMI / DXGI 探测。该门控与管理员权限无关。
        HardwareDetector = new ConsentGatedHardwareDetector(
            new WindowsHardwareDetector(),
            () => Preferences.IsHardwareInfoAllowed);

        Content = new ContentProvider();
        News = new NewsService();
        Theme = new ThemeService();
    }

    /// <summary>用户级配置存储。</summary>
    public IUserValueStore UserValues { get; }

    /// <summary>配置项执行上下文。</summary>
    public ITweakContext Context { get; }

    /// <summary>配置项目录。</summary>
    public TweakCatalog Catalog { get; }

    /// <summary>快照存储。</summary>
    public ISnapshotStore SnapshotStore { get; }

    /// <summary>提权启动器。</summary>
    public ElevatedLauncher ElevatedLauncher { get; }

    /// <summary>提权执行器。</summary>
    public IElevatedExecutor ElevatedExecutor { get; }

    /// <summary>配置项执行引擎。</summary>
    public TweakEngine Engine { get; }

    /// <summary>硬件探测器。</summary>
    public IHardwareDetector HardwareDetector { get; }

    /// <summary>用户偏好。</summary>
    public UserPreferences Preferences { get; }

    /// <summary>内容包提供者（软件目录与显卡引导）。</summary>
    public ContentProvider Content { get; }

    /// <summary>新闻服务。内嵌页与悬浮窗共享。</summary>
    public NewsService News { get; }

    /// <summary>主题服务。</summary>
    public ThemeService Theme { get; }

    private ViewModels.NewsViewModel? _sharedNews;

    /// <summary>
    /// 共享的新闻展示模型。内嵌页与悬浮窗必须共用同一个实例，
    /// 否则固定状态、选中条目会在两个窗口间不同步。
    ///
    /// 必须延迟创建：属性初始化器会在 AppServices 构造期间执行，
    /// 而 NewsViewModel 的构造函数要读 AppServices.Current，
    /// 此时 Lazy 还没完成，直接初始化会造成无限递归。
    /// </summary>
    public ViewModels.NewsViewModel SharedNews
        => _sharedNews ??= new ViewModels.NewsViewModel();

    /// <summary>提权通道是否可用。</summary>
    public bool IsElevationAvailable => Engine.IsElevationAvailable;

    /// <summary>
    /// 定位提权助手。开发期助手与主程序输出在同一目录；
    /// 打包后位于包安装目录下。
    /// </summary>
    private static string ResolveHelperPath()
    {
        var baseDirectory = AppContext.BaseDirectory;
        return Path.Combine(baseDirectory, "LifeForEasy.Elevated.exe");
    }

    private static ISnapshotStore CreateSnapshotStore()
    {
        // 快照库必须落在当前运行账户可写的用户目录：
        // Program Files / ProgramData 等受保护目录会让 SQLite 以只读方式打开，
        // 执行优化项时弹「执行失败：attempt to write a readonly database」。
        // 按优先级尝试 %LOCALAPPDATA% → %APPDATA% → 打包模式的 LocalFolder，
        // 由 WritableDatabasePath 逐项验证目录写权限、只读属性与 WAL 侧文件能力。
        var candidates = new List<string>();
        AddCandidate(candidates, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
        AddCandidate(candidates, Environment.GetEnvironmentVariable("LOCALAPPDATA"));
        AddCandidate(candidates, Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));
        AddCandidate(candidates, Environment.GetEnvironmentVariable("APPDATA"));

        try
        {
            // 打包模式下的应用私有目录，非打包运行会抛异常，忽略即可。
            AddCandidate(candidates, Windows.Storage.ApplicationData.Current.LocalFolder.Path);
        }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException)
        {
            // 非打包运行没有包标识，ApplicationData 不可用。
        }

        var directories = candidates
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(p => Path.Combine(p, "LifeForEasy"))
            .ToList();

        var path = WritableDatabasePath.Resolve(directories);
        if (path is not null)
        {
            try
            {
                return new SqliteSnapshotStore(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
            {
                // 打开仍失败时继续退化，不让启动崩掉。
            }
        }

        // 无法落盘时退化为内存存储，保证功能可用而不是直接崩。
        return new InMemorySnapshotStore();
    }

    private static void AddCandidate(List<string> candidates, string? directory)
    {
        if (!string.IsNullOrWhiteSpace(directory))
        {
            candidates.Add(directory.Trim());
        }
    }

    /// <summary>释放底层资源。</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        (SnapshotStore as IDisposable)?.Dispose();
        News.Dispose();
    }
}
