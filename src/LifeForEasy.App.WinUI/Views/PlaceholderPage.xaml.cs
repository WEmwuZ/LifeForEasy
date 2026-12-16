using Microsoft.UI.Xaml.Controls;

namespace LifeForEasy.App.WinUI.Views;

/// <summary>尚未交付模块的占位页面。</summary>
public sealed partial class PlaceholderPage : Page
{
    public PlaceholderPage()
    {
        InitializeComponent();
    }

    /// <summary>设置页面标题。</summary>
    public void SetTitle(string title)
    {
        TitleText.Text = title;
    }
}