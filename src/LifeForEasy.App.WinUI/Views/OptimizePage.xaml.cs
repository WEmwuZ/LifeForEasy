using LifeForEasy.App.WinUI.Services;
using LifeForEasy.App.WinUI.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;

namespace LifeForEasy.App.WinUI.Views;

/// <summary>
/// 优化功能页面。承载原初始化向导里的安全项与深度项。
///
/// 与初始化向导的差别：
///   1. 常驻导航，不是一次性流程；
///   2. 默认且唯一风格为磁贴风格，分类标签过滤磁贴；OOBE 流程中分类可禁用；
///   3. 深度进阶项仍然只有在设置里打开进阶开关后才进入计划；
///   4. 每次进入页面都重新构建计划，保证开关变化后立刻反映。
/// </summary>
public sealed partial class OptimizePage : Page
{
    private const double PreviewCardWidth = 380;
    private const double PreviewViewportMargin = 12;
    private Storyboard? _previewShowStory;
    private Storyboard? _previewHideStory;
    private TweakOptionViewModel? _currentPreviewOption;

    public OptimizePage()
    {
        ViewModel = new OptimizeViewModel();
        InitializeComponent();
        Unloaded += OnUnloaded;
    }

    /// <summary>页面展示模型。</summary>
    public OptimizeViewModel ViewModel { get; }

    /// <summary>
    /// 每次导航到本页都重新载入：用户可能刚在设置里改过进阶开关，
    /// 页面缓存（NavigationCacheMode=Required）不会自动重建。
    /// </summary>
    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        ViewModel.SetOobeMode(e.Parameter is true);
        ViewModel.Reload();
    }

    private async void OnApplyClick(object sender, RoutedEventArgs e) => await ViewModel.ApplyAsync();

    private async void OnRollbackClick(object sender, RoutedEventArgs e) => await ViewModel.RollbackAsync();

    /// <summary>点击顶部分类标签：切换选中并重建计划。</summary>
    private void OnCategoryTagClick(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton { Tag: CategoryTagViewModel tag } button)
        {
            tag.IsSelected = button.IsChecked == true;
            ViewModel.SetTagSelected(tag);
        }
    }

    /// <summary>鼠标进入磁贴：从磁贴位置平滑放大出预览卡片。</summary>
    private void OnTilePointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: TweakOptionViewModel option } tile)
        {
            ShowTilePreview(tile, option);
        }
    }

    /// <summary>鼠标离开磁贴：平滑收起预览卡片。</summary>
    private void OnTilePointerExited(object sender, PointerRoutedEventArgs e)
    {
        HideTilePreview();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _previewShowStory?.Stop();
        _previewHideStory?.Stop();
        _previewShowStory = null;
        _previewHideStory = null;
        _currentPreviewOption = null;
        TilePreviewCard.Visibility = Visibility.Collapsed;
    }

    private void ShowTilePreview(FrameworkElement tile, TweakOptionViewModel option)
    {
        if (TilePreviewOverlay.ActualWidth <= 0 || tile.ActualWidth <= 0)
        {
            return;
        }

        _previewShowStory?.Stop();
        _previewHideStory?.Stop();
        _currentPreviewOption = option;

        // 填充预览内容：标题、实际执行操作、预览图、标签。
        PreviewTitleText.Text = option.Name;
        PreviewOperationText.Text = option.OperationText;
        // 预览图用 512×512 原图，Image Stretch=Uniform 居中、等比、不变形。
        PreviewImage.Source = new BitmapImage(new Uri(option.PreviewImageUri));
        PreviewCategoryText.Text = option.CategoryLabel;
        PreviewRiskText.Text = option.RiskLabel;

        if (option.IsDeep)
        {
            PreviewRiskTag.Background = (Brush)Application.Current.Resources["LfeDangerBadgeBackgroundBrush"];
            PreviewRiskText.Foreground = (Brush)Application.Current.Resources["LfeDangerBadgeForegroundBrush"];
        }
        else
        {
            PreviewRiskTag.Background = (Brush)Application.Current.Resources["LfeSubtleBadgeBackgroundBrush"];
            PreviewRiskText.Foreground = (Brush)Application.Current.Resources["LfeTextTertiaryBrush"];
        }

        TilePreviewCard.Visibility = Visibility.Visible;
        TilePreviewCard.Measure(new Size(PreviewCardWidth, double.PositiveInfinity));
        var cardHeight = Math.Max(160, TilePreviewCard.DesiredSize.Height);

        // 预览窗以对应磁贴的中心为定位基准：卡片中心与磁贴中心重合。
        // 再做视口内 clamp：最左侧磁贴展开时，卡片不会伸到 NavigationView
        // 左侧菜单栏下方被遮挡；同时保证卡片完整落在页面可见区域内。
        var tileRect = tile.TransformToVisual(TilePreviewOverlay).TransformBounds(
            new Rect(0, 0, tile.ActualWidth, tile.ActualHeight));
        var tileCenterX = tileRect.X + tileRect.Width / 2;
        var tileCenterY = tileRect.Y + tileRect.Height / 2;
        var viewportWidth = TilePreviewOverlay.ActualWidth;
        var viewportHeight = TilePreviewOverlay.ActualHeight;
        var maxLeft = Math.Max(PreviewViewportMargin, viewportWidth - PreviewCardWidth - PreviewViewportMargin);
        var maxTop = Math.Max(PreviewViewportMargin, viewportHeight - cardHeight - PreviewViewportMargin);
        var left = Math.Clamp(
            tileCenterX - PreviewCardWidth / 2,
            PreviewViewportMargin,
            maxLeft);
        var top = Math.Clamp(
            tileCenterY - cardHeight / 2,
            PreviewViewportMargin,
            maxTop);

        Canvas.SetLeft(TilePreviewCard, left);
        Canvas.SetTop(TilePreviewCard, top);

        // 卡片中心即磁贴中心，背景层以卡片中心为缩放原点，等效于从磁贴中心弹出；
        // 文字与图片所在的 PreviewContent 只做 opacity 动画，从不缩放，全程清晰。
        // 关键：RenderTransformOrigin 已是 (0.5,0.5)，CompositeTransform 的
        // CenterX/CenterY 必须保持 0；两者同时设为中心会叠加，变成从右下角缩放。
        var transform = (CompositeTransform)PreviewBackdrop.RenderTransform;
        transform.CenterX = 0;
        transform.CenterY = 0;
        const double startScale = 0.82;
        transform.ScaleX = startScale;
        transform.ScaleY = startScale;
        PreviewBackdrop.Opacity = 0;
        PreviewContent.Opacity = 0;

        _previewShowStory = CreatePreviewStoryboard(
            startScale, 1, 0, 1, 0, 1,
            contentDelay: TimeSpan.FromMilliseconds(200),
            new TimeSpan(0, 0, 0, 0, 320),
            new TimeSpan(0, 0, 0, 0, 180));
        _previewShowStory.Begin();
    }

    private void HideTilePreview()
    {
        if (TilePreviewCard.Visibility != Visibility.Visible)
        {
            return;
        }

        _previewShowStory?.Stop();
        var transform = (CompositeTransform)PreviewBackdrop.RenderTransform;
        _previewHideStory = CreatePreviewStoryboard(
            transform.ScaleX, 0.92, PreviewContent.Opacity, 0, PreviewBackdrop.Opacity, 0,
            contentDelay: default,
            new TimeSpan(0, 0, 0, 0, 220),
            new TimeSpan(0, 0, 0, 0, 180));
        _previewHideStory.Completed += (_, _) =>
        {
            // 只有动画没有被新的 Show 打断时才隐藏卡片。
            if (_previewShowStory?.GetCurrentState() != ClockState.Active)
            {
                TilePreviewCard.Visibility = Visibility.Collapsed;
            }
        };
        _previewHideStory.Begin();
    }

    /// <summary>构建缩放 + 淡入/淡出动画。</summary>
    private Storyboard CreatePreviewStoryboard(
        double scaleFrom, double scaleTo,
        double contentOpacityFrom, double contentOpacityTo,
        double backdropOpacityFrom, double backdropOpacityTo,
        TimeSpan contentDelay,
        TimeSpan scaleDuration, TimeSpan opacityDuration)
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        var scaleX = new DoubleAnimation
        {
            From = scaleFrom,
            To = scaleTo,
            Duration = scaleDuration,
            EasingFunction = ease,
        };
        Storyboard.SetTarget(scaleX, PreviewBackdrop);
        Storyboard.SetTargetProperty(scaleX, "(UIElement.RenderTransform).(CompositeTransform.ScaleX)");

        var scaleY = new DoubleAnimation
        {
            From = scaleFrom,
            To = scaleTo,
            Duration = scaleDuration,
            EasingFunction = ease,
        };
        Storyboard.SetTarget(scaleY, PreviewBackdrop);
        Storyboard.SetTargetProperty(scaleY, "(UIElement.RenderTransform).(CompositeTransform.ScaleY)");

        var opacity = new DoubleAnimation
        {
            From = contentOpacityFrom,
            To = contentOpacityTo,
            Duration = opacityDuration,
            // 展开时文字与图片延迟一拍，等底层扩散动画先铺开，再淡入，避免先于底层出现。
            // 收起时不延迟，内容与背景同步淡出。
            BeginTime = contentDelay == default ? null : contentDelay,
            EasingFunction = ease,
        };
        Storyboard.SetTarget(opacity, PreviewContent);
        Storyboard.SetTargetProperty(opacity, "Opacity");
        // 背景底色自身也从透明淡入到不透明，避免初始突兀。
        var backdropOpacity = new DoubleAnimation
        {
            From = backdropOpacityFrom,
            To = backdropOpacityTo,
            Duration = opacityDuration,
            EasingFunction = ease,
        };
        Storyboard.SetTarget(backdropOpacity, PreviewBackdrop);
        Storyboard.SetTargetProperty(backdropOpacity, "Opacity");

        var storyboard = new Storyboard();
        storyboard.Children.Add(scaleX);
        storyboard.Children.Add(scaleY);
        storyboard.Children.Add(opacity);
        storyboard.Children.Add(backdropOpacity);
        return storyboard;
    }

    /// <summary>
    /// 磁贴点击：打开详细信息弹窗。点「启用此优化」才勾选该项。
    /// </summary>
    private async void OnTileClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: TweakOptionViewModel option })
        {
            return;
        }

        var dialog = new TweakDetailDialog(option) { XamlRoot = XamlRoot };
        AppServices.Current.Theme.ApplyTo(dialog);
        var result = await dialog.ShowAsync();

        if (result == ContentDialogResult.Primary)
        {
            option.IsSelected = true;
        }
    }
}
