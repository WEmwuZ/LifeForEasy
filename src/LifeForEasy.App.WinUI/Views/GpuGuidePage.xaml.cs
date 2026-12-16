using LifeForEasy.App.WinUI.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LifeForEasy.App.WinUI.Views;

/// <summary>显卡引导页面。按硬件自动匹配厂商内容。</summary>
public sealed partial class GpuGuidePage : Page
{
    public GpuGuidePage()
    {
        ViewModel = new GpuGuideViewModel();
        InitializeComponent();
        Loaded += OnLoaded;
    }

    /// <summary>页面展示模型。</summary>
    public GpuGuideViewModel ViewModel { get; }

    private async void OnLoaded(object sender, RoutedEventArgs e) => await ViewModel.DetectAsync();

    private void OnOpenOfficialClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: GuideEntryViewModel entry })
        {
            entry.OpenOfficial();
        }
    }

    private void OnOpenSecondaryClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: GuideEntryViewModel entry })
        {
            entry.OpenSecondary();
        }
    }
}