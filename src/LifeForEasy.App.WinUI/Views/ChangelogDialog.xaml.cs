using LifeForEasy.App.WinUI.Services;
using LifeForEasy.App.WinUI.ViewModels;
using Microsoft.UI.Xaml.Controls;

namespace LifeForEasy.App.WinUI.Views;

/// <summary>更新历史对话框。按版本倒序展示新增与修复条目。</summary>
public sealed partial class ChangelogDialog : ContentDialog
{
    public ChangelogDialog()
    {
        InitializeComponent();

        // 与隐私弹窗一致：放开 ContentDialog 的默认宽度上限。
        MaxWidth = 760;
        Versions = AppServices.Current.Content.Changelog.Versions
            .Select(v => new VersionEntryViewModel(v))
            .ToList();
    }

    /// <summary>全部版本。</summary>
    public IReadOnlyList<VersionEntryViewModel> Versions { get; }
}