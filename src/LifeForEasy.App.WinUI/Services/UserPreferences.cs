using LifeForEasy.Core.Modules;

namespace LifeForEasy.App.WinUI.Services;

/// <summary>
/// 用户偏好。非打包运行时不具备包标识，ApplicationData 不可用，
/// 因此退化为进程内存储，保证两种模式都能跑通。
/// </summary>
public sealed class UserPreferences
{
    private readonly Dictionary<string, object> _fallback = new(StringComparer.Ordinal);
    private readonly ModuleRegistry _modules = BuiltInModules.CreateRegistry();

    private const string KeySetupCompleted = "Setup.WizardCompleted";
    private const string KeySetupSkipped = "Setup.Skipped";
    private const string KeyOptimizeAdvanced = "Optimize.AdvancedEnabled";
    private const string KeyHardwareInfoAllowed = "Privacy.HardwareInfoAllowed";
    private const string KeyInterestedCategories = "Setup.InterestedCategories";
    private const string KeyIncludeUnselectedCategories = "Optimize.IncludeUnselectedCategories";
    private const string KeyExcludedCategories = "Optimize.ExcludedCategories";
    private const string ModulePrefix = "Module.";

    /// <summary>是否已完成（或跳过）首次向导。</summary>
    public bool IsSetupHandled
    {
        get => GetBool(KeySetupCompleted, false) || GetBool(KeySetupSkipped, false);
        set => SetBool(KeySetupCompleted, value);
    }

    /// <summary>是否是用户主动跳过的。</summary>
    public bool WasSkipped
    {
        get => GetBool(KeySetupSkipped, false);
        set => SetBool(KeySetupSkipped, value);
    }

    /// <summary>
    /// 是否允许软件读取硬件信息（CPU、内存、显卡等）。
    ///
    /// 默认值取「是否已经处理过初始化」：升级前就完成过初始化的老用户维持原有能力；
    /// 尚未经过 HWINFO 同意弹窗的新用户默认不读取，直到明确点「允许」。
    /// 用户在 HWINFO 弹窗点「不允许」或首次启动点 Skip 时都会显式写入 false。
    /// 该限制与管理员权限、深度功能开关无关。
    /// </summary>
    public bool IsHardwareInfoAllowed
    {
        get => GetBool(KeyHardwareInfoAllowed, IsSetupHandled);
        set => SetBool(KeyHardwareInfoAllowed, value);
    }

    /// <summary>首次启动时在「感兴趣的内容」里勾选的分类 Id。</summary>
    public IReadOnlyList<string> InterestedCategories
    {
        get
        {
            var raw = GetString(KeyInterestedCategories, string.Empty);
            return raw.Length == 0
                ? []
                : raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        }
        set => SetString(KeyInterestedCategories, string.Join(',', value));
    }

    /// <summary>
    /// 是否在优化功能中展示兴趣弹窗里未勾选的全部分类。
    /// 首次启动点 Skip 时置为 true，使优化功能默认全部展示；
    /// 之后可在设置页的复选框中开关。
    /// </summary>
    public bool IncludeUnselectedCategories
    {
        get => GetBool(KeyIncludeUnselectedCategories, false);
        set => SetBool(KeyIncludeUnselectedCategories, value);
    }

    /// <summary>优化功能页里被用户取消勾选的分类 Id。默认空 = 所有分类标签默认全选。</summary>
    public IReadOnlyList<string> ExcludedCategories
    {
        get
        {
            var raw = GetString(KeyExcludedCategories, string.Empty);
            return raw.Length == 0
                ? []
                : raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        }
        set => SetString(KeyExcludedCategories, string.Join(',', value));
    }

    /// <summary>
    /// 判断模块是否启用。用户覆盖优先，否则取模块的默认状态。
    /// 显卡引导、科技资讯、软件导航默认关闭，因此这里会返回 false。
    /// </summary>
    public bool IsModuleEnabled(string moduleId)
    {
        var module = _modules.All.FirstOrDefault(m => m.Id == moduleId);
        if (module is null)
        {
            return false;
        }

        return GetBool(ModulePrefix + moduleId, module.EnabledByDefault);
    }

    /// <summary>设置模块启用状态（用户覆盖）。</summary>
    public void SetModuleEnabled(string moduleId, bool enabled)
        => SetBool(ModulePrefix + moduleId, enabled);

    /// <summary>
    /// 优化功能的深度进阶开关。默认关闭：关闭时优化功能只呈现安全项，
    /// 深度系统项在界面上不存在，无法被勾选或执行。
    /// </summary>
    public bool IsOptimizeAdvancedEnabled
    {
        get => GetBool(KeyOptimizeAdvanced, false);
        set => SetBool(KeyOptimizeAdvanced, value);
    }

    /// <summary>读取主题模式。</summary>
    public AppThemeMode GetThemeMode()
    {
        var raw = GetInt("Appearance.ThemeMode", (int)AppThemeMode.System);
        return Enum.IsDefined(typeof(AppThemeMode), raw) ? (AppThemeMode)raw : AppThemeMode.System;
    }

    /// <summary>保存主题模式。</summary>
    public void SetThemeMode(AppThemeMode mode) => SetInt("Appearance.ThemeMode", (int)mode);

    private int GetInt(string key, int fallback)
    {
        try
        {
            var values = Windows.Storage.ApplicationData.Current.LocalSettings.Values;
            return values.TryGetValue(key, out var raw) && raw is int i ? i : fallback;
        }
        catch (Exception)
        {
            return _fallback.TryGetValue(key, out var raw) && raw is int i ? i : fallback;
        }
    }

    private void SetInt(string key, int value)
    {
        try
        {
            Windows.Storage.ApplicationData.Current.LocalSettings.Values[key] = value;
        }
        catch (Exception)
        {
            _fallback[key] = value;
        }
    }

    private bool GetBool(string key, bool fallback)
    {
        try
        {
            var values = Windows.Storage.ApplicationData.Current.LocalSettings.Values;
            return values.TryGetValue(key, out var raw) && raw is bool b ? b : fallback;
        }
        catch (Exception)
        {
            // 非打包模式下 ApplicationData 不可用，走内存兜底。
            return _fallback.TryGetValue(key, out var raw) && raw is bool b ? b : fallback;
        }
    }

    private void SetBool(string key, bool value)
    {
        try
        {
            Windows.Storage.ApplicationData.Current.LocalSettings.Values[key] = value;
        }
        catch (Exception)
        {
            _fallback[key] = value;
        }
    }

    private string GetString(string key, string fallback)
    {
        try
        {
            var values = Windows.Storage.ApplicationData.Current.LocalSettings.Values;
            return values.TryGetValue(key, out var raw) && raw is string text ? text : fallback;
        }
        catch (Exception)
        {
            return _fallback.TryGetValue(key, out var raw) && raw is string text ? text : fallback;
        }
    }

    private void SetString(string key, string value)
    {
        try
        {
            Windows.Storage.ApplicationData.Current.LocalSettings.Values[key] = value;
        }
        catch (Exception)
        {
            _fallback[key] = value;
        }
    }
}
