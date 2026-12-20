using LifeForEasy.App.WinUI.Services;
using LifeForEasy.App.WinUI.ViewModels;
using LifeForEasy.Core.Tweaks;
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
        ApplyDebugStatusVisibility();
    }

    /// <summary>底部操作调试文本默认隐藏，仅开发者开启“显示操作调试信息”后可见。</summary>
    public void ApplyDebugStatusVisibility()
    {
        DebugStatusText.Visibility = AppServices.Current.Preferences.DeveloperShowDebugStatus
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    /// <summary>点击顶部分类标签：切换选中并重建计划。</summary>
    private void OnCategoryTagClick(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton { Tag: CategoryTagViewModel tag } button)
        {
            tag.IsSelected = button.IsChecked == true;
            ViewModel.SetTagSelected(tag);
        }
    }

    /// <summary>优化风格下拉菜单展开前：按当前选中风格同步单选勾选状态。</summary>
    private void OnOptimizeStyleMenuOpening(object sender, object e)
    {
        if (sender is not MenuFlyout flyout)
        {
            return;
        }

        foreach (var item in flyout.Items.OfType<RadioMenuFlyoutItem>())
        {
            item.IsChecked = item.Tag is string tag
                && string.Equals(tag, ViewModel.SelectedStyle.ToString(), StringComparison.Ordinal);
        }
    }

    /// <summary>选择优化风格：仅切换下拉按钮文案，不执行任何优化。</summary>
    private void OnOptimizeStyleClick(object sender, RoutedEventArgs e)
    {
        if (sender is RadioMenuFlyoutItem { Tag: string tag }
            && Enum.TryParse<OptimizeStyle>(tag, ignoreCase: false, out var style))
        {
            ViewModel.SelectStyle(style);
        }
    }

    /// <summary>
    /// 按风格执行：先弹出确认窗口说明「即将执行以下优化：…」，提供「允许」「拒绝」；
    /// 仅「允许」时按所选风格执行，「拒绝」只关闭窗口不执行。
    /// </summary>
    private async void OnExecuteByStyleClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.IsRunning)
        {
            return;
        }

        try
        {
            var style = ViewModel.SelectedStyle;
            var styleName = OptimizeStyles.Get(style).DisplayName;
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = $"按风格执行 · {styleName}",
                Content = new TextBlock
                {
                    Text = ViewModel.BuildStyleConfirmMessage(style),
                    TextWrapping = TextWrapping.Wrap,
                },
                PrimaryButtonText = "允许",
                CloseButtonText = "拒绝",
                DefaultButton = ContentDialogButton.Close,
            };
            Win11DialogChrome.ApplyOnLoaded(dialog);
            AppServices.Current.Theme.ApplyTo(dialog);

            var result = await dialog.ShowAsync();
            if (result != ContentDialogResult.Primary)
            {
                ViewModel.SetStatus($"已拒绝按「{styleName}」执行。");
                return;
            }

            if (ViewModel.IsRunning)
            {
                return;
            }

            await ViewModel.ExecuteStyleAsync(style);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[Optimize] 按风格执行异常：{ex}");
            ViewModel.SetStatus($"按风格执行失败：{ex.Message}");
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
    /// 磁贴点击：打开详细信息弹窗，确认后直接执行或还原该项，
    /// 不再需要页面底部的全局「应用更改 / 全部还原」。
    /// </summary>
    private async void OnTileClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: TweakOptionViewModel option })
        {
            return;
        }

        if (ViewModel.IsRunning)
        {
            return;
        }

        try
        {
            HideTilePreview();
            var canRevert = ViewModel.CanRevert(option.Id);
            var dialog = new TweakDetailDialog(option, canRevert) { XamlRoot = XamlRoot };
            AppServices.Current.Theme.ApplyTo(dialog);
            var result = await dialog.ShowAsync();

            if (result == ContentDialogResult.Primary)
            {
                if (dialog.PrimaryAction == TweakDialogAction.Revert)
                {
                    await ViewModel.RevertTileAsync(option);
                }
                else
                {
                    await ViewModel.ExecuteTileAsync(option);
                }
            }
        }
        catch (Exception ex)
        {
            // async void 中未捕获异常会让整个进程退出（0xC000027B）。
            // 弹窗/快照查询/执行链路的任何意外都必须转为状态提示，不允许逃出事件回调。
            System.Diagnostics.Debug.WriteLine($"[Optimize] 磁贴点击处理异常：{ex}");
            ViewModel.SetStatus($"操作未能完成（{ex.GetType().Name}），请重试或重启应用。");
        }
    }

    /// <summary>
    /// 磁贴右键：由 Button.ContextFlyout 上的声明式 MenuFlyout 展示上下文菜单。
    /// 菜单本身固定 ShowMode=Standard，框架一打开即完整展开全部直属 MenuFlyoutItem；
    /// 这里只负责收起悬浮预览，并在任务运行中阻止菜单弹出。
    /// </summary>
    private void OnTileContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if (sender is not FrameworkElement { Tag: TweakOptionViewModel })
        {
            return;
        }

        // 右键时收起悬浮预览，避免遮挡菜单或误触。
        HideTilePreview();
        if (ViewModel.IsRunning)
        {
            // 运行中不让 ContextFlyout 打开。
            args.Handled = true;
        }
    }

    /// <summary>
    /// 每次原生上下文菜单打开前，按当前磁贴的 CanRevert / IsFavorite 重建直属菜单项：
    /// 立即执行、还原（无快照可还原时禁用）、分隔线、收藏/取消收藏、隐藏此磁贴。
    /// 不添加任何 MenuFlyoutSubItem，菜单一打开就是展开态。
    /// </summary>
    private void OnTileContextMenuOpening(object sender, object e)
    {
        if (sender is not MenuFlyout flyout
            || flyout.Target is not FrameworkElement { Tag: TweakOptionViewModel option })
        {
            return;
        }

        HideTilePreview();
        flyout.Items.Clear();

        foreach (var action in TileContextMenu.Build(
                     ViewModel.CanRevert(option.Id), option.IsFavorite))
        {
            if (action.IsSeparator)
            {
                flyout.Items.Add(new MenuFlyoutSeparator());
                continue;
            }

            var item = new MenuFlyoutItem
            {
                Text = action.Text,
                Icon = new FontIcon { Glyph = action.Glyph },
                IsEnabled = action.IsEnabled && !ViewModel.IsRunning,
            };

            switch (action.Kind)
            {
                case TileContextActionKind.Execute:
                    item.Click += async (_, _) => await ViewModel.ExecuteTileAsync(option);
                    break;
                case TileContextActionKind.Revert:
                    item.Click += async (_, _) => await ViewModel.RevertTileAsync(option);
                    break;
                case TileContextActionKind.Favorite:
                    item.Click += (_, _) => ViewModel.ToggleFavorite(option);
                    break;
                case TileContextActionKind.Hide:
                    item.Click += (_, _) => ViewModel.HideTile(option);
                    break;
            }

            flyout.Items.Add(item);
        }
    }
}
