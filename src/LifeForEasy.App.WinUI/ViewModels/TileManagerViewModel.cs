using System.ComponentModel;
using LifeForEasy.App.WinUI.Services;
using LifeForEasy.Core.Tweaks;

namespace LifeForEasy.App.WinUI.ViewModels;

/// <summary>标签筛选下拉项。Id 为空串表示「全部标签」。</summary>
public sealed record TileCategoryOption(string Id, string Label);

/// <summary>
/// 管理列表中单个磁贴的 WinUI 侧展示包装。
/// 真正的状态与持久化保存在 Core 的 <see cref="TileManagerItem"/> 中；
/// 本类型只是把属性转发出来给 x:Bind 数据模板使用（XAML 编译器要求 DataTemplate 的
/// DataType 位于本程序集可见的命名空间下），并补丁「收藏/取消收藏」「隐藏/显示」按钮文案。
/// </summary>
public sealed class TileManagerRow : INotifyPropertyChanged
{
    private readonly TileManagerItem _item;

    public TileManagerRow(TileManagerItem item)
    {
        _item = item;
        // 底层状态与文案变更（IsFavorite / FavoriteActionText / IsHidden / VisibilityActionText 等）
        // 原样转发给数据模板，按钮文案与星标即时更新。
        _item.PropertyChanged += (_, e) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(e.PropertyName));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Id => _item.Id;
    public string Name => _item.Name;
    public string CategoryId => _item.CategoryId;
    public string CategoryLabel => _item.CategoryLabel;
    public string CategoryTagText => _item.CategoryTagText;
    public bool IsFavorite => _item.IsFavorite;
    public bool IsHidden => _item.IsHidden;
    public bool IsVisible => _item.IsVisible;
    public string FavoriteActionText => _item.FavoriteActionText;
    public string VisibilityActionText => _item.VisibilityActionText;
}

/// <summary>
/// 「管理磁贴」二级界面的展示模型。列出配置项目录中的全部磁贴（含已隐藏、深度项），
/// 提供按名称/标签/喜好搜索筛选，收藏项置顶，以及收藏与显示/隐藏的双向切换。
/// 底层筛选排序与持久化写入由 Core 的 <see cref="TileManager"/> 完成。
/// 本模型的筛选只作用于管理列表，不修改优化功能页的分类标签偏好。
/// </summary>
public sealed class TileManagerViewModel : ObservableObject
{
    private readonly TileManager _manager;
    private readonly Dictionary<string, TileManagerRow> _rows;
    private readonly int _initialFavoriteCount;
    private readonly int _initialHiddenCount;
    private string _searchText = string.Empty;
    private string _categoryId = string.Empty;
    private bool _favoritesOnly;

    public TileManagerViewModel()
    {
        _manager = new TileManager(
            AppServices.Current.Catalog,
            AppServices.Current.Preferences,
            Describe);

        // 每个磁贴只包一层展示行并复用，保证 x:Bind 订阅的属性变更不会因刷新筛选而丢失。
        _rows = _manager.AllItems.ToDictionary(i => i.Id, i => new TileManagerRow(i), StringComparer.Ordinal);
        _initialFavoriteCount = _manager.FavoriteCount;
        _initialHiddenCount = _manager.HiddenCount;

        Categories =
        [
            new TileCategoryOption(string.Empty, "全部标签"),
            .. _manager.Categories.Select(c => new TileCategoryOption(c.Id, c.Label)),
        ];
    }

    /// <summary>标签筛选下拉项，首项为「全部标签」。</summary>
    public IReadOnlyList<TileCategoryOption> Categories { get; }

    /// <summary>搜索关键词：匹配磁贴名称、分类大标签或归类小标签。</summary>
    public string SearchText
    {
        get => _searchText;
        set
        {
            var next = value ?? string.Empty;
            if (SetField(ref _searchText, next))
            {
                RefreshQuery();
            }
        }
    }

    /// <summary>当前选中的标签 Id；空串表示全部。</summary>
    public string CategoryId
    {
        get => _categoryId;
        set
        {
            var next = value ?? string.Empty;
            if (SetField(ref _categoryId, next))
            {
                RefreshQuery();
            }
        }
    }

    /// <summary>仅看喜好（收藏）的磁贴。</summary>
    public bool FavoritesOnly
    {
        get => _favoritesOnly;
        set
        {
            if (SetField(ref _favoritesOnly, value))
            {
                RefreshQuery();
            }
        }
    }

    /// <summary>当前筛选结果：喜好磁贴排在头部，其余保持基础顺序。</summary>
    public IReadOnlyList<TileManagerItem> VisibleItems
        => _manager.Query(_searchText, _categoryId, _favoritesOnly);

    /// <summary>供 ItemsRepeater 绑定的展示行列表，顺序与 <see cref="VisibleItems"/> 一致。</summary>
    public IReadOnlyList<TileManagerRow> VisibleRows
        => VisibleItems.Select(i => _rows[i.Id]).ToList();

    public bool HasNoMatches => VisibleItems.Count == 0;

    /// <summary>全部磁贴中的喜好数量。</summary>
    public int FavoriteCount => _manager.FavoriteCount;

    /// <summary>全部磁贴中被隐藏的数量。</summary>
    public int HiddenCount => _manager.HiddenCount;

    /// <summary>打开界面期间收藏或隐藏状态是否发生过变化（用于关闭后刷新优化功能页）。</summary>
    public bool HasChanges => _manager.FavoriteCount != _initialFavoriteCount || _manager.HiddenCount != _initialHiddenCount;

    /// <summary>列表上方的统计信息。</summary>
    public string CountText
        => $"显示 {VisibleItems.Count} / 共 {_manager.TotalCount} 个磁贴 · 喜好 {FavoriteCount} · 已隐藏 {HiddenCount}";

    /// <summary>清空搜索、标签与仅看喜好筛选。</summary>
    public void ClearFilters()
    {
        _searchText = string.Empty;
        _categoryId = string.Empty;
        _favoritesOnly = false;
        OnPropertyChanged(nameof(SearchText));
        OnPropertyChanged(nameof(CategoryId));
        OnPropertyChanged(nameof(FavoritesOnly));
        RefreshQuery();
    }

    /// <summary>切换收藏并持久化到 FavoriteTweaks，返回该磁贴用于状态提示。</summary>
    public TileManagerItem? ToggleFavorite(string tweakId)
    {
        _manager.ToggleFavorite(tweakId);
        RefreshQuery();
        return Find(tweakId);
    }

    /// <summary>切换显示/隐藏并持久化到 HiddenTweaks，返回该磁贴用于状态提示。</summary>
    public TileManagerItem? ToggleHidden(string tweakId)
    {
        _manager.ToggleHidden(tweakId);
        RefreshQuery();
        return Find(tweakId);
    }

    /// <summary>
    /// 恢复全部隐藏的磁贴为显示（不受当前搜索/标签/喜好筛选限制），喜好状态保持不变。
    /// 返回实际恢复的数量。
    /// </summary>
    public int ShowAllHidden()
    {
        var hiddenIds = _manager.AllItems.Where(i => i.IsHidden).Select(i => i.Id).ToList();
        foreach (var id in hiddenIds)
        {
            _manager.SetHidden(id, false);
        }

        RefreshQuery();
        return hiddenIds.Count;
    }

    private TileManagerItem? Find(string tweakId)
        => _manager.AllItems.FirstOrDefault(i => string.Equals(i.Id, tweakId, StringComparison.Ordinal));

    private void RefreshQuery()
    {
        OnPropertyChanged(nameof(VisibleItems));
        OnPropertyChanged(nameof(VisibleRows));
        OnPropertyChanged(nameof(HasNoMatches));
        OnPropertyChanged(nameof(CountText));
        OnPropertyChanged(nameof(FavoriteCount));
        OnPropertyChanged(nameof(HiddenCount));
    }

    /// <summary>名称、分类标签取值策略与优化功能页的 TweakOptionViewModel 保持一致。</summary>
    private static TileDisplayInfo Describe(TweakDefinition definition)
    {
        var nameText = ResourceHelper.Get(definition.DisplayNameKey);
        var name = string.Equals(nameText, definition.DisplayNameKey, StringComparison.Ordinal)
            ? TweakTexts.Name(definition.Id)
            : nameText;

        var tag = definition.CategoryId switch
        {
            "Appearance" => "外观",
            "Performance" => "性能",
            "Privacy" => "隐私",
            "Storage" => "存储",
            "DeepSystem" => "系统",
            _ => "其他",
        };

        return new TileDisplayInfo(name, StepTexts.Title(definition.CategoryId), tag);
    }
}
