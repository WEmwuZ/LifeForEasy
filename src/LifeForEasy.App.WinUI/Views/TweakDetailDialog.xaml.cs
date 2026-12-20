using LifeForEasy.App.WinUI.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace LifeForEasy.App.WinUI.Views;

/// <summary>磁贴确认弹窗的主操作。</summary>
public enum TweakDialogAction
{
    /// <summary>取消。</summary>
    None = 0,

    /// <summary>执行该项。</summary>
    Execute = 1,

    /// <summary>还原该项最近一次执行。</summary>
    Revert = 2,
}

/// <summary>
/// 优化项详细信息与确认弹窗。磁贴布局点击磁贴后进入，
/// 展示执行内容与效果，并用标签显示分类与风险等级。
/// 主按钮根据该磁贴当前状态显示「立即执行」或「还原」，
/// 确认后由调用方 <see cref="OptimizePage"/> 直接执行对应操作。
/// </summary>
public sealed partial class TweakDetailDialog : ContentDialog
{
    private readonly TweakDialogAction _primaryAction;

    public TweakDetailDialog(TweakOptionViewModel option, bool canRevert)
    {
        InitializeComponent();
        Win11DialogChrome.ApplyOnLoaded(this);

        TitleText.Text = option.Name;
        CategoryTag.Text = option.CategoryLabel;
        RiskTagText.Text = option.RiskLabel;

        // 非深度项用低强调背景，深度项保留警示底色。
        if (!option.IsDeep)
        {
            RiskTag.Background = (Brush)Application.Current.Resources["LfeSubtleBadgeBackgroundBrush"];
            RiskTagText.Foreground = (Brush)Application.Current.Resources["LfeTextTertiaryBrush"];
        }

        OperationText.Text = option.OperationText;
        EffectText.Text = option.EffectText;

        // 一次性委托项不申请管理员权限、不写注册表，不显示“此项需要管理员权限”；
        // 声明式项（A0.012-fix5 约定先申请管理员权限，含完整右键菜单磁贴）与深度项显示该提示。
        IsDeepHint.Visibility = option.IsInstantAction ? Visibility.Collapsed : Visibility.Visible;

        if (option.IsApplied && canRevert)
        {
            _primaryAction = TweakDialogAction.Revert;
            PrimaryButtonText = "还原";
            ActionHintText.Text = option.IsInstantAction
                ? "确认后直接还原该项最近一次执行，无需管理员权限。"
                : "确认后将先申请管理员权限，授权成功后还原该项最近一次执行。";
        }
        else if (option.IsInstantAction)
        {
            _primaryAction = TweakDialogAction.Execute;
            PrimaryButtonText = "立即执行";
            ActionHintText.Text = "确认后直接执行该项，无需管理员权限，也不会改动系统设置。";
        }
        else
        {
            _primaryAction = TweakDialogAction.Execute;
            PrimaryButtonText = "立即执行";
            ActionHintText.Text = "确认后将先申请管理员权限，授权成功后执行该项。执行前会保存当前值到快照，可在磁贴中还原。";
        }
    }

    /// <summary>用户确认的主操作；取消时返回 <see cref="TweakDialogAction.None"/>。</summary>
    public TweakDialogAction PrimaryAction => _primaryAction;

}
