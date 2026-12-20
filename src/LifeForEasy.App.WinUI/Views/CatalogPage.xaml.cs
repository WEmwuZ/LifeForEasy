using System.ComponentModel;
using LifeForEasy.App.WinUI.ViewModels;
using LifeForEasy.App.WinUI.Services;
using LifeForEasy.Core.Catalog;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Windows.ApplicationModel.DataTransfer;

namespace LifeForEasy.App.WinUI.Views;

/// <summary>软件导航页面。只做跳转与命令复制，不下载不安装。</summary>
public sealed partial class CatalogPage : Page
{
    public CatalogPage()
    {
        ViewModel = new CatalogViewModel();
        InitializeComponent();
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
    }

    /// <summary>页面展示模型。</summary>
    public CatalogViewModel ViewModel { get; }

    /// <summary>每次进入页面同步设置页可能已变化的磁贴样式开关。</summary>
    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        ViewModel.ReloadTileStyle();
        ApplyDebugStatusVisibility();
    }

    /// <summary>底部操作调试文本默认隐藏，仅开发者开启“显示操作调试信息”后可见。</summary>
    public void ApplyDebugStatusVisibility()
    {
        DebugStatusText.Visibility = AppServices.Current.Preferences.DeveloperShowDebugStatus
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void OnOpenClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: CatalogItemViewModel item })
        {
            // 状态机内部已把失败转为可读提示；这里再兜底，避免异常逃出事件处理。
            try
            {
                item.OpenPrimary();
            }
            catch (Exception)
            {
                // 忽略未预期异常，列表保持原状。
            }
        }
    }

    /// <summary>一键申请权限确认，成功后由主进程原地重试原打开操作。</summary>
    private async void OnRequestPermissionRetryClick(object sender, RoutedEventArgs e)
    {
        try
        {
            await ViewModel.RequestPermissionAndRetryAsync();
        }
        catch (Exception)
        {
            // ViewModel 已把授权失败、取消与重试失败转为状态文本。
        }
    }

    private void OnCopyCommandClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: CatalogItemViewModel item })
        {
            try
            {
                item.CopyWingetCommand(text =>
                {
                    var package = new DataPackage();
                    package.SetText(text);
                    Clipboard.SetContent(package);
                });
            }
            catch (Exception)
            {
                // 剪贴板偶发被占用时不中断列表使用。
                ViewModel.ReportStatus("复制命令未完成，请稍后重试或手动选择命令文本。");
            }
        }
    }

    /// <summary>磁贴样式：点磁贴直接打开该条目的主链接（官网 / 商店）。</summary>
    private void OnTileOpenClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: CatalogItemViewModel item })
        {
            try
            {
                item.OpenPrimary();
            }
            catch (Exception)
            {
                // ViewModel 内部已转为可读状态提示，这里只防未预期异常。
            }
        }
    }

    /// <summary>磁贴样式：鼠标进入/离开收起预览提示（与优化磁贴一致，不使用遮挡层）。</summary>
    private void OnTilePointerEntered(object sender, PointerRoutedEventArgs e)
    {
    }

    private void OnTilePointerExited(object sender, PointerRoutedEventArgs e)
    {
    }

    /// <summary>
    /// 磁贴右键：由 Button.ContextFlyout 上的原生 MenuFlyout 呈现，ShowMode=Standard 一打开即完整展开；
    /// 这里只处理运行中的拦截（授权等待期间不弹菜单）。
    /// </summary>
    private void OnTileContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if (sender is not Button { Tag: CatalogItemViewModel })
        {
            return;
        }

        if (ViewModel.IsAuthorizing)
        {
            args.Handled = true;
        }
    }

    /// <summary>
    /// 每次原生上下文菜单打开前，按条目当前收藏状态重建直属菜单项：
    /// 前往商店/前往官网、分隔线、收藏或取消收藏、隐藏此磁贴。无子菜单。
    /// </summary>
    private void OnTileContextMenuOpening(object sender, object e)
    {
        if (sender is not MenuFlyout flyout
            || flyout.Target is not FrameworkElement { Tag: CatalogItemViewModel item })
        {
            return;
        }

        flyout.Items.Clear();
        foreach (var action in CatalogTileLogic.BuildContextMenu(item.Item, item.IsFavorite))
        {
            if (action.IsSeparator)
            {
                flyout.Items.Add(new MenuFlyoutSeparator());
                continue;
            }

            var menuItem = new MenuFlyoutItem
            {
                Text = action.Text,
                Icon = new FontIcon { Glyph = action.Glyph },
                IsEnabled = !ViewModel.IsAuthorizing,
            };

            switch (action.Kind)
            {
                case CatalogTileActionKind.Open:
                    // 菜单项的 sender 没有磁贴 Tag；直接按当前条目打开主链接。
                    menuItem.Click += (_, _) => OpenTileItem(item);
                    break;
                case CatalogTileActionKind.Favorite:
                    menuItem.Click += (_, _) => ViewModel.ToggleItemFavorite(item);
                    break;
                case CatalogTileActionKind.Hide:
                    menuItem.Click += (_, _) => ViewModel.HideItem(item);
                    break;
            }

            flyout.Items.Add(menuItem);
        }
    }

    /// <summary>恢复隐藏的软件导航磁贴。</summary>
    private void OnRestoreHiddenTilesClick(object sender, RoutedEventArgs e)
    {
        ViewModel.RestoreHiddenItems();
    }

    private static void OpenTileItem(CatalogItemViewModel item)
    {
        try
        {
            item.OpenPrimary();
        }
        catch (Exception)
        {
            // ViewModel 内部已转为可读状态提示，这里只防未预期异常。
        }
    }

    // ── 滚动位置锚定 ───────────────────────────────────────────────
    // 权限提示条 / 底部状态文案的行数变化会改变 ScrollViewer 的可用高度。
    // 列表本身不重建，但视口高度变化可能让靠近底部的滚动位置轻微偏移；
    // 在状态文案变化前后记录并恢复垂直偏移，保证授权重试回跳后停在原位置。
    private double? _scrollAnchor;
    private bool _scrollRestorePending;

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(CatalogViewModel.StatusText)
            or nameof(CatalogViewModel.HasPendingPermissionRetry)
            or nameof(CatalogViewModel.PermissionPromptText)
            or nameof(CatalogViewModel.RetryActionText)))
        {
            return;
        }

        if (!IsLoaded)
        {
            return;
        }

        _scrollAnchor ??= CatalogScroll.VerticalOffset;
        if (_scrollRestorePending)
        {
            return;
        }

        _scrollRestorePending = true;
        if (!DispatcherQueue.TryEnqueue(RestoreScrollAnchor))
        {
            _scrollRestorePending = false;
            _scrollAnchor = null;
        }
    }

    private void RestoreScrollAnchor()
    {
        _scrollRestorePending = false;
        if (_scrollAnchor is not { } anchor)
        {
            return;
        }

        _scrollAnchor = null;
        try
        {
            // 先让提示条 / 状态文本的新布局生效，再把垂直位置还原到变化前。
            CatalogScroll.UpdateLayout();
            if (Math.Abs(CatalogScroll.VerticalOffset - anchor) > 0.5)
            {
                CatalogScroll.ChangeView(null, anchor, null, disableAnimation: true);
            }
        }
        catch (Exception)
        {
            // 布局或滚动恢复失败不影响打开 / 授权主流程。
        }
    }
}
