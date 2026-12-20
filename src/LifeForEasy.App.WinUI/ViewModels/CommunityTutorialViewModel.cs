using System.Collections.ObjectModel;
using LifeForEasy.Core.Community;
using LifeForEasy.Core.Developer;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace LifeForEasy.App.WinUI.ViewModels;

/// <summary>
/// 单条教程条目的展示模型：把 Core 的纯数据模型转换为 XAML 可绑定的属性。
/// 继承 <see cref="ObservableObject"/> 以便操作视频卡片的“展开说明”切换能通知界面。
/// </summary>
public sealed class CommunityTutorialItemViewModel : ObservableObject
{
    private static readonly Color DefaultPlaceholderColor = Color.FromArgb(0xFF, 0xB8, 0xD8, 0xF4);
    private readonly Color _placeholderColor;
    private SolidColorBrush? _placeholderBrush;
    private bool _isDetailExpanded;

    public CommunityTutorialItemViewModel(CommunityTutorialItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        Item = item;
        _placeholderColor = ParseColor(item.PlaceholderColor) ?? DefaultPlaceholderColor;
    }

    /// <summary>原始预设条目。</summary>
    public CommunityTutorialItem Item { get; }

    public string Id => Item.Id;

    public string Title => Item.Title;

    public string Summary => Item.Summary;

    public string Body => Item.Body;

    public string KindLabel => Item.Kind switch
    {
        CommunityTutorialKind.Text => "文本浏览",
        CommunityTutorialKind.Video => "操作视频",
        CommunityTutorialKind.ShowcaseImage => "效果展示图",
        _ => "未知",
    };

    /// <summary>作者与分类信息行。</summary>
    public string MetaText => $"{Item.Category} · {Item.Author} · 更新于 {Item.UpdatedAt:yyyy-MM-dd}";

    public string VideoPlaceholder => Item.VideoPlaceholder ?? string.Empty;

    public string VideoDuration => Item.VideoDuration ?? string.Empty;

    public string CoverHint => Item.CoverHint ?? string.Empty;

    public string ImageAlt => Item.ImageAlt ?? string.Empty;

    /// <summary>
    /// 效果展示图占位色块画刷（由预设颜色字符串解析；不带文字，仅作几何占位）。
    /// 延迟到首次访问（XAML 在 UI 线程绑定）时创建，构造阶段不触碰 WinUI 对象。
    /// </summary>
    public SolidColorBrush PlaceholderBrush => _placeholderBrush ??= new SolidColorBrush(_placeholderColor);

    /// <summary>操作视频卡片是否已展开说明。</summary>
    public bool IsDetailExpanded
    {
        get => _isDetailExpanded;
        set
        {
            if (SetField(ref _isDetailExpanded, value))
            {
                OnPropertyChanged(nameof(DetailToggleText));
            }
        }
    }

    /// <summary>“展开说明/收起说明”按钮文案。</summary>
    public string DetailToggleText => _isDetailExpanded ? "收起说明" : "展开说明";

    private static Color? ParseColor(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex))
        {
            return null;
        }

        var text = hex.Trim();
        if (text.StartsWith('#'))
        {
            text = text[1..];
        }

        if (text.Length == 6)
        {
            text = "FF" + text;
        }

        if (text.Length != 8
            || !byte.TryParse(text.AsSpan(0, 2), System.Globalization.NumberStyles.HexNumber, null, out var a)
            || !byte.TryParse(text.AsSpan(2, 2), System.Globalization.NumberStyles.HexNumber, null, out var r)
            || !byte.TryParse(text.AsSpan(4, 2), System.Globalization.NumberStyles.HexNumber, null, out var g)
            || !byte.TryParse(text.AsSpan(6, 2), System.Globalization.NumberStyles.HexNumber, null, out var b))
        {
            return null;
        }

        return Color.FromArgb(a, r, g, b);
    }
}

/// <summary>
/// 社区教程页面的展示模型。
/// 构造时不读取任何教程数据；只有 <see cref="LoadIfAvailable"/> 在开发者模式与模块开关同时启用时
/// 才通过 <see cref="CommunityTutorialLoader"/> 延迟加载预设内容。不可用时清空列表并给出原因。
/// </summary>
public sealed class CommunityTutorialViewModel : ObservableObject
{
    private readonly CommunityTutorialSettings _settings;
    private readonly CommunityTutorialLoader _loader;
    private bool _isAvailable;
    private string _statusText = string.Empty;

    public CommunityTutorialViewModel(CommunityTutorialSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _settings = settings;
        _loader = new CommunityTutorialLoader(new PresetCommunityTutorialSource(), settings);
        Items = [];
        TextItems = [];
        VideoItems = [];
        ImageItems = [];
    }

    /// <summary>当前可展示的全部教程条目（保持预设顺序）。</summary>
    public ObservableCollection<CommunityTutorialItemViewModel> Items { get; }

    /// <summary>文本浏览类条目。</summary>
    public ObservableCollection<CommunityTutorialItemViewModel> TextItems { get; }

    /// <summary>操作视频（占位卡片）类条目。</summary>
    public ObservableCollection<CommunityTutorialItemViewModel> VideoItems { get; }

    /// <summary>效果展示图（生成占位）类条目。</summary>
    public ObservableCollection<CommunityTutorialItemViewModel> ImageItems { get; }

    /// <summary>当前是否可用（开发者模式已开启且模块启用）。</summary>
    public bool IsAvailable
    {
        get => _isAvailable;
        private set
        {
            if (SetField(ref _isAvailable, value))
            {
                OnPropertyChanged(nameof(IsUnavailable));
                OnPropertyChanged(nameof(HasTextItems));
                OnPropertyChanged(nameof(HasVideoItems));
                OnPropertyChanged(nameof(HasImageItems));
            }
        }
    }

    /// <summary>是否显示不可用提示（非开发者模式或模块关闭）。</summary>
    public bool IsUnavailable => !_isAvailable;

    /// <summary>是否已经加载到数据（不可用时为 false）。</summary>
    public bool HasContent => Items.Count > 0;

    public bool HasTextItems => TextItems.Count > 0;

    public bool HasVideoItems => VideoItems.Count > 0;

    public bool HasImageItems => ImageItems.Count > 0;

    /// <summary>状态或不可用原因文案。</summary>
    public string StatusText
    {
        get => _statusText;
        private set
        {
            if (SetField(ref _statusText, value))
            {
                OnPropertyChanged(nameof(HasStatusText));
            }
        }
    }

    /// <summary>是否存在需要显示的状态文案。</summary>
    public bool HasStatusText => _statusText.Length > 0;

    /// <summary>数据加载器（供测试检查是否读取过数据源）。</summary>
    public CommunityTutorialLoader Loader => _loader;

    /// <summary>
    /// 按当前开发者模式与模块开关刷新可用状态。可用时加载一次预设内容并保留；
    /// 不可用时清空列表且不触发数据源读取。
    /// </summary>
    public void LoadIfAvailable()
    {
        if (!_settings.IsModuleAvailable)
        {
            ClearCollections();
            _loader.Clear();
            IsAvailable = false;
            StatusText = _settings.DeveloperModeEnabled
                ? "社区教程模块已关闭。请在开发者模式区域重新启用后再查看。"
                : "社区教程模块当前不可用。";
            NotifyCollectionFlags();
            return;
        }

        _loader.LoadIfAvailable();

        if (!_loader.HasLoaded)
        {
            ClearCollections();
            IsAvailable = false;
            StatusText = "社区教程模块当前不可用。";
            NotifyCollectionFlags();
            return;
        }

        // 已加载时同步到集合；数据源只会在首次可用时被读取一次。
        if (!Items.Select(vm => vm.Item).SequenceEqual(_loader.Items))
        {
            ClearCollections();
            foreach (var item in _loader.Items)
            {
                var viewModel = new CommunityTutorialItemViewModel(item);
                Items.Add(viewModel);
                switch (item.Kind)
                {
                    case CommunityTutorialKind.Text:
                        TextItems.Add(viewModel);
                        break;
                    case CommunityTutorialKind.Video:
                        VideoItems.Add(viewModel);
                        break;
                    case CommunityTutorialKind.ShowcaseImage:
                        ImageItems.Add(viewModel);
                        break;
                }
            }
        }

        IsAvailable = true;
        StatusText = HasContent
            ? $"当前展示 {Items.Count} 条预设示例（离线数据，仅用于验证骨架）。"
            : "暂无可展示的预设示例。";
        NotifyCollectionFlags();
    }

    /// <summary>清空展示并退出可用状态（例如离开页面时释放展示数据）；不删除已缓存数据源结果。</summary>
    public void ClearForUnavailable()
    {
        ClearCollections();
        _loader.Detach();
        _loader.Clear();
        IsAvailable = false;
        StatusText = string.Empty;
        NotifyCollectionFlags();
    }

    private void ClearCollections()
    {
        Items.Clear();
        TextItems.Clear();
        VideoItems.Clear();
        ImageItems.Clear();
    }

    private void NotifyCollectionFlags()
    {
        OnPropertyChanged(nameof(HasContent));
        OnPropertyChanged(nameof(HasTextItems));
        OnPropertyChanged(nameof(HasVideoItems));
        OnPropertyChanged(nameof(HasImageItems));
    }
}
