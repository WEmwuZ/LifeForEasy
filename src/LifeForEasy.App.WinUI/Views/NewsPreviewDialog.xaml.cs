using LifeForEasy.App.WinUI.ViewModels;
using Microsoft.UI.Xaml.Controls;

namespace LifeForEasy.App.WinUI.Views;

/// <summary>
/// 新闻预览对话框。
/// 显示标题、来源、时间与摘要，并提供"前往原文"主按钮。
/// </summary>
public sealed partial class NewsPreviewDialog : ContentDialog
{
    public NewsPreviewDialog(NewsItemViewModel item)
    {
        InitializeComponent();

        Item = item;
        TitleText.Text = item.Title;
        SourceText.Text = item.SourceName;
        TimeText.Text = item.PublishedText;
        SummaryText.Text = string.IsNullOrWhiteSpace(item.Summary)
            ? "（该来源未提供摘要）"
            : item.Summary;

        PrimaryButtonText = "前往原文";
    }

    /// <summary>当前预览的新闻。</summary>
    public NewsItemViewModel Item { get; }
}