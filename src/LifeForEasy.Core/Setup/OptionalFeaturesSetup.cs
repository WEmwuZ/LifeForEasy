using LifeForEasy.Core.Modules;

namespace LifeForEasy.Core.Setup;

/// <summary>
/// 首次启动「可选功能」弹窗写入偏好所需的最小存储契约。
/// 由 App.WinUI 的 UserPreferences 实现，测试用内存实现。
/// </summary>
public interface IOptionalFeaturesStore
{
    /// <summary>设置模块启用状态，对应偏好键 <c>Module.&lt;id&gt;</c>。</summary>
    void SetModuleEnabled(string moduleId, bool enabled);

    /// <summary>是否已由用户明确确认过可选功能选择（<c>Setup.OptionalFeaturesChosen</c>）。</summary>
    bool OptionalFeaturesChosen { get; set; }
}

/// <summary>可选功能弹窗中三项复选框的当前值。</summary>
public sealed record OptionalFeaturesSelection(
    bool CatalogEnabled,
    bool NewsEnabled,
    bool GpuGuidesEnabled);

/// <summary>
/// 首次启动可选功能弹窗的纯逻辑：默认勾选状态与确认/取消的写入规则。
///   确认：三项都显式写入（未勾选也写入 false，覆盖既有设置），并记录已选择标志；
///   取消/关闭：三项都不写入，也不修改已选择标志。
/// </summary>
public static class OptionalFeaturesSetup
{
    /// <summary>弹窗打开时的默认勾选：软件导航、科技资讯默认开启，显卡引导默认关闭。</summary>
    public static OptionalFeaturesSelection DefaultSelection { get; } =
        new(CatalogEnabled: true, NewsEnabled: true, GpuGuidesEnabled: false);

    /// <summary>
    /// 按用户操作结果写入偏好。返回是否真正写入。
    /// <paramref name="confirmed"/> 为 false（取消、Esc、关闭）时不触碰任何已有设置。
    /// </summary>
    public static bool ApplyIfConfirmed(
        IOptionalFeaturesStore store,
        bool confirmed,
        OptionalFeaturesSelection selection)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(selection);

        if (!confirmed)
        {
            return false;
        }

        store.SetModuleEnabled(BuiltInModules.Catalog, selection.CatalogEnabled);
        store.SetModuleEnabled(BuiltInModules.News, selection.NewsEnabled);
        store.SetModuleEnabled(BuiltInModules.GpuGuides, selection.GpuGuidesEnabled);
        store.OptionalFeaturesChosen = true;
        return true;
    }
}
