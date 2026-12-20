using LifeForEasy.Core.Setup;
using Microsoft.UI.Xaml.Controls;

namespace LifeForEasy.App.WinUI.Views;

/// <summary>
/// 首次启动的「可选功能」弹窗，位于欢迎弹窗之后、HWINFO 许可弹窗之前。
///
/// 语义：
///   - 三个复选框初始值取 <see cref="OptionalFeaturesSetup.DefaultSelection"/>：
///     软件导航、科技资讯默认选中，显卡引导默认不选中；
///   - 点「下一步」（ContentDialogResult.Primary）：由调用方把三项显式写入偏好，
///     未选中的项明确写入 false；
///   - 已移除「取消」按钮；若 Esc 或窗口关闭（None）：调用方不写入任何模块设置，
///     不覆盖用户已有配置。
/// </summary>
public sealed partial class OptionalFeaturesDialog : ContentDialog
{
    public OptionalFeaturesDialog()
    {
        InitializeComponent();
        Win11DialogChrome.ApplyOnLoaded(this);

        var defaults = OptionalFeaturesSetup.DefaultSelection;
        CatalogCheckBox.IsChecked = defaults.CatalogEnabled;
        NewsCheckBox.IsChecked = defaults.NewsEnabled;
        GpuGuidesCheckBox.IsChecked = defaults.GpuGuidesEnabled;
    }

    /// <summary>当前复选框选择结果。</summary>
    public OptionalFeaturesSelection Selection => new(
        CatalogCheckBox.IsChecked == true,
        NewsCheckBox.IsChecked == true,
        GpuGuidesCheckBox.IsChecked == true);
}
