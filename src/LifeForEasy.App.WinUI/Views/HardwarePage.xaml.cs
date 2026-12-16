using LifeForEasy.App.WinUI.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LifeForEasy.App.WinUI.Views;

/// <summary>硬件信息页面。</summary>
public sealed partial class HardwarePage : Page
{
    public HardwarePage()
    {
        ViewModel = new HardwareViewModel();
        InitializeComponent();
        Loaded += OnLoaded;
    }

    /// <summary>页面展示模型。</summary>
    public HardwareViewModel ViewModel { get; }

    private async void OnLoaded(object sender, RoutedEventArgs e) => await ViewModel.DetectAsync();

    private async void OnRefreshClick(object sender, RoutedEventArgs e) => await ViewModel.DetectAsync();
}