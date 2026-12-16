using LifeForEasy.App.WinUI.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace LifeForEasy.App.WinUI.Views;

/// <summary>软件导航页面。只做跳转与命令复制，不下载不安装。</summary>
public sealed partial class CatalogPage : Page
{
    public CatalogPage()
    {
        ViewModel = new CatalogViewModel();
        InitializeComponent();
    }

    /// <summary>页面展示模型。</summary>
    public CatalogViewModel ViewModel { get; }

    private void OnOpenClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: CatalogItemViewModel item })
        {
            item.OpenPrimary();
        }
    }

    private void OnCopyCommandClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: CatalogItemViewModel item })
        {
            item.CopyWingetCommand(text =>
            {
                var package = new DataPackage();
                package.SetText(text);
                Clipboard.SetContent(package);
            });
        }
    }
}