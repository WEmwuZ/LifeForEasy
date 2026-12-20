using LifeForEasy.Core.Abstractions;
using LifeForEasy.Core.Elevation;
using LifeForEasy.Core.Guides;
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

        // 共享硬件缓存：最近一次成功探测的硬件快照（含显卡），
        // 供显卡引导等模块复用，避免重复读取显卡。仅驻留进程内存。
        HardwareCache = new SharedHardwareCache();

        // 所有硬件读取都必须经过许可门：用户不允许时直接返回空快照，
        // 不会调用真实的 WMI / DXGI 探测。该门控与管理员权限无关。
        HardwareDetector = new ConsentGatedHardwareDetector(
            new WindowsHardwareDetector(),
            () => Preferences.IsHardwareInfoAllowed);

        // 硬件信息页统一走分组报告接口：system / processor / board / memory /
        // display / firmware / security 同级返回，显卡并入 display。
        // 每次成功探测（结果含显卡）后把快照写入共享缓存。
        HardwareInfo = new SnapshotHardwareInfoProvider(
            HardwareDetector,
            snapshot => HardwareCache.SetSnapshot(snapshot, "普通权限探测"));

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

    /// <summary>硬件信息分组报告接口。</summary>
    public IHardwareInfoProvider HardwareInfo { get; }

    private IGpuGuideDiagnosisProvider? _gpuGuideDiagnosis;

    /// <summary>
    /// 显卡引导诊断服务：只读探测驱动与厂商软件状态，受硬件信息读取许可门控。
    /// 延迟创建（属性初始化器不能读 AppServices.Current）。
    /// </summary>
    public IGpuGuideDiagnosisProvider GpuGuideDiagnosis
        => _gpuGuideDiagnosis ??= GpuGuideDiagnosisFactory.Create(() => Preferences.IsHardwareInfoAllowed);

    /// <summary>
    /// 共享硬件缓存：最近一次成功探测的硬件快照（至少包含 Gpus 列表）。
    /// 显卡引导等模块可直接读取 <see cref="SharedHardwareCache.Snapshot"/> / HasGpuSnapshot
    /// 复用硬件信息页已读取到的显卡信息，不必再次启动 WMI/DXGI 探测。
    /// </summary>
    public SharedHardwareCache HardwareCache { get; }

    /// <summary>用户偏好。</summary>
    public UserPreferences Preferences { get; }

    /// <summary>开发者模式与社区教程模块状态（仅开发者模式且模块启用时可用）。</summary>
    public Core.Developer.CommunityTutorialSettings CommunityTutorialSettings
        => CommunityTutorialPreferences.SharedSettings;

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
    /// 申请管理员权限并在已提权的助手进程内执行一次只读硬件采集。
    /// 阻塞调用（会等待 UAC 与助手退出），调用方应放到后台线程。不写注册表、不写快照。
    /// </summary>
    public ElevatedResponse ProbeHardwareElevated()
    {
        // 与普通采集相同的许可门：用户未允许读取硬件信息时，不发起管理员采集。
        if (!Preferences.IsHardwareInfoAllowed)
        {
            return ElevatedResponse.Fail("未允许读取硬件信息");
        }

        var request = new ElevatedRequest(
            HandshakeValidator.CreateNonce(),
            [],
            ElevatedRequest.HardwareProbeOperation);
        return ElevatedLauncher.Execute(request);
    }

    /// <summary>
    /// 管理员只读采集成功后，把管理员报告中的 display 分组还原成 <see cref="HardwareSnapshot"/>
    /// （重点是显卡列表与厂商）并写入共享硬件缓存，供显卡引导等模块复用。
    /// 提权失败、载荷为空或报告中未识别到可用显卡时返回 null，且不覆盖缓存中的有效数据。
    /// </summary>
    /// <param name="response">ProbeHardwareElevated 的返回结果。</param>
    public HardwareSnapshot? CaptureAdminHardwareSnapshot(ElevatedResponse? response)
    {
        if (response is null || !response.Success || response.Hardware is null)
        {
            return null;
        }

        return CaptureAdminHardwareSnapshot(response.Hardware.ToReport());
    }

    /// <summary>
    /// 管理员报告（已还原为 HardwareReport）中的 display 分组还原成快照并写入共享硬件缓存。
    /// 报告中未识别到可用显卡时返回 null，且不覆盖缓存中的有效数据。
    /// </summary>
    /// <param name="elevatedReport">管理员权限采集得到的分组报告。</param>
    public HardwareSnapshot? CaptureAdminHardwareSnapshot(HardwareReport? elevatedReport)
    {
        var snapshot = HardwareReportSnapshot.FromReport(elevatedReport, DateTimeOffset.Now);
        if (snapshot is null)
        {
            return null;
        }

        HardwareCache.SetSnapshot(snapshot, "管理员权限探测");
        return snapshot;
    }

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
