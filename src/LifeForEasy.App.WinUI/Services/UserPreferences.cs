using LifeForEasy.Core.Modules;
using LifeForEasy.Core.Setup;
using LifeForEasy.Core.Tweaks;
using LifeForEasy.Core.Catalog;
using LifeForEasy.Core.Guides;

namespace LifeForEasy.App.WinUI.Services;

/// <summary>
/// 用户偏好。非打包运行时不具备包标识，ApplicationData 不可用，
/// 因此退化为进程内存储，保证两种模式都能跑通。
/// </summary>
public sealed class UserPreferences : IOptionalFeaturesStore, ITilePreferences, ICatalogTilePreferences
{
    private readonly Dictionary<string, object> _fallback = new(StringComparer.Ordinal);
    private readonly ModuleRegistry _modules = BuiltInModules.CreateRegistry();

    private const string KeySetupCompleted = "Setup.WizardCompleted";
    private const string KeySetupSkipped = "Setup.Skipped";
    private const string KeyOptimizeAdvanced = "Optimize.AdvancedEnabled";
    private const string KeyHardwareInfoAllowed = "Privacy.HardwareInfoAllowed";
    private const string KeyHardwareAdminPromptHandled = "Privacy.HardwareAdminPromptHandled";
    private const string KeyHardwareDashboardLayoutEnabled = "Appearance.HardwareDashboardLayoutEnabled";
    private const string KeySimulatedGpuVendor = "Developer.GpuVendorSimulation";
    private const string KeyDeveloperShowFullChangelog = "Developer.ShowFullChangelog";
    private const string KeyDeveloperShowDebugStatus = "Developer.ShowDebugStatus";
    private const string KeyDeveloperShowOptimizeStyle = "Developer.ShowOptimizeStyle";
    private const string KeyInterestedCategories = "Setup.InterestedCategories";
    private const string KeyIncludeUnselectedCategories = "Optimize.IncludeUnselectedCategories";
    private const string KeyExcludedCategories = "Optimize.ExcludedCategories";
    private const string KeyFavoriteTweaks = "Optimize.FavoriteTweaks";
    private const string KeyHiddenTweaks = "Optimize.HiddenTweaks";
    private const string KeyOptionalFeaturesChosen = "Setup.OptionalFeaturesChosen";
    private const string KeyCatalogTileStyle = "Catalog.TileStyleEnabled";
    private const string KeyCatalogFavoriteItems = "Catalog.FavoriteItems";
    private const string KeyCatalogHiddenItems = "Catalog.HiddenItems";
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
    /// 用户在 HWINFO 弹窗点「不允许」时显式写入 false；跳过初始化时默认写入 true 并启用全部功能。
    /// 该限制与管理员权限、深度功能开关无关。
    /// </summary>
    public bool IsHardwareInfoAllowed
    {
        get => GetBool(KeyHardwareInfoAllowed, IsSetupHandled);
        set => SetBool(KeyHardwareInfoAllowed, value);
    }

    /// <summary>
    /// 硬件信息页首次打开时的管理员许可弹窗是否已处理（允许/不允许/关闭均算已处理）。
    /// 默认 false：首次进入硬件信息页先弹出许可说明，不立即启动普通权限探测。
    /// 非打包/打包模式统一走 GetBool/SetBool 兜底。
    /// </summary>
    public bool HardwareAdminPromptHandled
    {
        get => GetBool(KeyHardwareAdminPromptHandled, false);
        set => SetBool(KeyHardwareAdminPromptHandled, value);
    }

    /// <summary>
    /// 硬件信息页是否启用「仪表盘布局」。默认 true（默认启用仪表盘）；
    /// 关闭后显示原经典分组卡片视图。仅影响展示，不触发也不影响硬件采集。
    /// </summary>
    public bool HardwareDashboardLayoutEnabled
    {
        get => GetBool(KeyHardwareDashboardLayoutEnabled, true);
        set => SetBool(KeyHardwareDashboardLayoutEnabled, value);
    }

    /// <summary>
    /// 开发者模式「显卡模拟读取」选项（A0.020-fix2）：本机 / NVIDIA / Intel / AMD。
    /// 仅影响显卡引导模块的识别与建议展示，不读取真实硬件、不改任何系统设置；
    /// 实际生效还要求开发者模式处于开启状态（由 GpuGuideViewModel 判定）。
    /// </summary>
    public GpuVendorSimulation SimulatedGpuVendor
    {
        get
        {
            var raw = GetInt(KeySimulatedGpuVendor, (int)GpuVendorSimulation.Local);
            return Enum.IsDefined(typeof(GpuVendorSimulation), raw)
                ? (GpuVendorSimulation)raw
                : GpuVendorSimulation.Local;
        }
        set => SetInt(KeySimulatedGpuVendor, (int)GpuGuideSimulation.Normalize(value));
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
    /// 是否已在首次启动的「可选功能」弹窗中明确确认过选择。
    /// 确认时置为 true；取消/关闭不写入，保持原值。
    /// </summary>
    public bool OptionalFeaturesChosen
    {
        get => GetBool(KeyOptionalFeaturesChosen, false);
        set => SetBool(KeyOptionalFeaturesChosen, value);
    }

    /// <summary>
    /// 按可选功能弹窗结果写入偏好：仅当 <paramref name="confirmed"/> 为 true 时
    /// 显式写入软件导航、科技资讯、显卡引导三项模块开关（未勾选也写入 false），
    /// 并记录 Setup.OptionalFeaturesChosen；取消/关闭不覆盖任何已有模块设置。
    /// </summary>
    public bool ApplyOptionalFeatures(bool confirmed, OptionalFeaturesSelection selection)
        => OptionalFeaturesSetup.ApplyIfConfirmed(this, confirmed, selection);

    /// <summary>优化功能页里被用户收藏的磁贴 Id。收藏项排在最前。</summary>
    public IReadOnlyList<string> FavoriteTweaks
    {
        get
        {
            var raw = GetString(KeyFavoriteTweaks, string.Empty);
            return raw.Length == 0
                ? []
                : raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        }
        set => SetString(KeyFavoriteTweaks, string.Join(',', value));
    }

    /// <summary>优化功能页里被用户隐藏的磁贴 Id。隐藏项不出现在页面，可在设置中重新开启。</summary>
    public IReadOnlyList<string> HiddenTweaks
    {
        get
        {
            var raw = GetString(KeyHiddenTweaks, string.Empty);
            return raw.Length == 0
                ? []
                : raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        }
        set => SetString(KeyHiddenTweaks, string.Join(',', value));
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

    /// <summary>
    /// 软件导航「磁贴样式」开关。默认开启：采用与优化功能相同的磁贴布局，支持收藏、隐藏与右键菜单；
    /// 关闭后恢复旧列表布局（该旧模式默认只在开发者模式调试选项中提供入口）。
    /// </summary>
    public bool CatalogTileStyleEnabled
    {
        get => GetBool(KeyCatalogTileStyle, true);
        set => SetBool(KeyCatalogTileStyle, value);
    }

    /// <summary>更新公告是否显示全部版本（开发者调试选项，默认 false：只显示最近 5 个版本）。</summary>
    public bool DeveloperShowFullChangelog
    {
        get => GetBool(KeyDeveloperShowFullChangelog, false);
        set => SetBool(KeyDeveloperShowFullChangelog, value);
    }

    /// <summary>是否显示各主界面底部的操作调试信息（开发者调试选项，默认 false 隐藏）。</summary>
    public bool DeveloperShowDebugStatus
    {
        get => GetBool(KeyDeveloperShowDebugStatus, false);
        set => SetBool(KeyDeveloperShowDebugStatus, value);
    }

    /// <summary>是否显示优化功能的优化风格相关按钮（开发者调试选项，默认 false 隐藏）。</summary>
    public bool DeveloperShowOptimizeStyle
    {
        get => GetBool(KeyDeveloperShowOptimizeStyle, false);
        set => SetBool(KeyDeveloperShowOptimizeStyle, value);
    }

    /// <summary>软件导航磁贴样式中收藏的条目 Id。与优化磁贴喜好互不影响。</summary>
    public IReadOnlyList<string> CatalogFavoriteItems
    {
        get
        {
            var raw = GetString(KeyCatalogFavoriteItems, string.Empty);
            return raw.Length == 0
                ? []
                : raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        }
        set => SetString(KeyCatalogFavoriteItems, string.Join(',', value));
    }

    /// <summary>软件导航磁贴样式中隐藏的条目 Id。隐藏项不出现，可在设置中恢复。</summary>
    public IReadOnlyList<string> CatalogHiddenItems
    {
        get
        {
            var raw = GetString(KeyCatalogHiddenItems, string.Empty);
            return raw.Length == 0
                ? []
                : raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        }
        set => SetString(KeyCatalogHiddenItems, string.Join(',', value));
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
