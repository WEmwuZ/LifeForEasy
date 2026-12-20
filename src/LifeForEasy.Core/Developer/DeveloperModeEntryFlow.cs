namespace LifeForEasy.Core.Developer;

/// <summary>进入开发者模式流程的结果类别。</summary>
public enum DeveloperModeEntryOutcome
{
    /// <summary>当前已经是开发者模式，无需再次进入，也不会再次申请管理员权限。</summary>
    AlreadyDeveloperMode,

    /// <summary>当前进程已以管理员身份运行，直接进入开发者模式并持久化。</summary>
    EnteredWithExistingElevation,

    /// <summary>管理员权限申请成功，进入开发者模式并持久化。</summary>
    EnteredAfterAuthorization,

    /// <summary>管理员权限申请未通过（取消、失败、超时或提权助手缺失），保持用户模式且不写入任何状态。</summary>
    AuthorizationDenied,

    /// <summary>上一次进入流程仍在进行中，本次触发被忽略，不会重复申请管理员权限。</summary>
    Busy,
}

/// <summary>一次进入开发者模式尝试的结果。</summary>
/// <param name="Outcome">结果类别，UI 可据此给出提示。</param>
public readonly record struct DeveloperModeEntryResult(DeveloperModeEntryOutcome Outcome)
{
    /// <summary>本次尝试结束后是否处于开发者模式；只有申请成功或此前已进入时为 true。</summary>
    public bool Entered => Outcome is DeveloperModeEntryOutcome.AlreadyDeveloperMode
        or DeveloperModeEntryOutcome.EnteredWithExistingElevation
        or DeveloperModeEntryOutcome.EnteredAfterAuthorization;
}

/// <summary>
/// 开发者模式隐藏入口的完整流程（纯逻辑、不依赖 WinUI）：
///   连续点击十次（间隔 ≤ 2 秒，超出重置） → 若当前进程已是管理员则直接进入；
///   否则申请管理员权限，只有授权成功才调用 <see cref="CommunityTutorialSettings.EnterDeveloperMode"/> 持久化；
///   取消、失败、超时或助手缺失都保持用户模式，不写 DeveloperModeEnabled=true。
/// 管理员权限通过与是否已提升的委托注入，测试时可替换为假实现，不会触发真实 UAC。
/// 注意：本类故意不使用 ConfigureAwait(false)，UI 调用方 await 后会回到 UI 线程执行 EnterDeveloperMode，
/// 使 CommunityTutorialSettings.Changed 及其 UI 刷新仍在 UI 线程上触发。
/// </summary>
public sealed class DeveloperModeEntryFlow
{
    private readonly CommunityTutorialSettings _settings;
    private readonly Func<bool> _isElevated;
    private readonly Func<Task<bool>> _requestElevation;
    private readonly DeveloperUnlockTracker _tracker = new();
    private int _inProgress;

    /// <summary>
    /// 创建入口流程。
    /// </summary>
    /// <param name="settings">开发者模式/模块状态（进入成功后经它持久化）。</param>
    /// <param name="isElevated">当前进程是否已以管理员身份运行。</param>
    /// <param name="requestElevation">申请管理员权限；返回是否授权成功。调用方负责不在 UI 线程阻塞等待 UAC。</param>
    public DeveloperModeEntryFlow(
        CommunityTutorialSettings settings,
        Func<bool> isElevated,
        Func<Task<bool>> requestElevation)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(isElevated);
        ArgumentNullException.ThrowIfNull(requestElevation);
        _settings = settings;
        _isElevated = isElevated;
        _requestElevation = requestElevation;
    }

    /// <summary>管理员权限申请是否正在进行中。</summary>
    public bool IsInProgress => Volatile.Read(ref _inProgress) == 1;

    /// <summary>当前连续点击计数（仅供诊断，不显示在界面）。</summary>
    public int ClickCount => _tracker.ClickCount;

    /// <summary>
    /// 记录一次隐藏入口点击。连续点击达到 <see cref="DeveloperUnlockTracker.RequiredClicks"/> 次时返回 true，
    /// 调用方应随后 await <see cref="TryEnterAsync"/>；已进入开发者模式或授权进行中时点击不计数。
    /// </summary>
    public bool RecordClick(DateTimeOffset now)
    {
        if (_settings.DeveloperModeEnabled || IsInProgress)
        {
            return false;
        }

        return _tracker.RecordClick(now).JustUnlocked;
    }

    /// <summary>清空连续点击计数（退出开发者模式或需要重新累计时调用）。</summary>
    public void ResetClicks() => _tracker.Reset();

    /// <summary>
    /// 请求进入开发者模式：已提升则直接进入；否则申请管理员权限，只有授权成功才持久化。
    /// 无论成功失败，结束后都会清空连续点击计数，失败后可重新连点十次重试。
    /// </summary>
    public async Task<DeveloperModeEntryResult> TryEnterAsync()
    {
        if (_settings.DeveloperModeEnabled)
        {
            _tracker.Reset();
            return new(DeveloperModeEntryOutcome.AlreadyDeveloperMode);
        }

        // 进行中再次触发：直接忽略，绝不重复弹出 UAC / 重复发起授权请求。
        if (Interlocked.CompareExchange(ref _inProgress, 1, 0) != 0)
        {
            return new(DeveloperModeEntryOutcome.Busy);
        }

        try
        {
            // 等待前再检查一次，防止其他途径已进入开发者模式。
            if (_settings.DeveloperModeEnabled)
            {
                return new(DeveloperModeEntryOutcome.AlreadyDeveloperMode);
            }

            bool alreadyElevated;
            try
            {
                alreadyElevated = _isElevated();
            }
            catch (Exception)
            {
                alreadyElevated = false;
            }

            if (alreadyElevated)
            {
                // 已有管理员权限：视为已授权，直接进入并持久化。
                _settings.EnterDeveloperMode();
                return new(DeveloperModeEntryOutcome.EnteredWithExistingElevation);
            }

            bool authorized;
            try
            {
                // requestElevation 内部把阻塞的 UAC 等待放到后台线程；这里只 await，不阻塞 UI 线程。
                authorized = await _requestElevation();
            }
            catch (Exception)
            {
                authorized = false;
            }

            if (!authorized)
            {
                // 取消 / 失败 / 超时 / 助手缺失：保持用户模式，不写 DeveloperModeEnabled=true。
                return new(DeveloperModeEntryOutcome.AuthorizationDenied);
            }

            _settings.EnterDeveloperMode();
            return new(DeveloperModeEntryOutcome.EnteredAfterAuthorization);
        }
        finally
        {
            // 成功后清空计数；失败后重新计数，允许用户再次连点十次重试。
            _tracker.Reset();
            Interlocked.Exchange(ref _inProgress, 0);
        }
    }
}
