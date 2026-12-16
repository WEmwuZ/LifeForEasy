using System.Diagnostics;
using LifeForEasy.App.WinUI.Services;
using LifeForEasy.Core.Catalog;

namespace LifeForEasy.App.WinUI.ViewModels;

/// <summary>
/// 软件目录展示模型。
///
/// 合规约束（重要，改动前请读）：
///   - 只做导航，绝不托管或分发安装包；
///   - winget 命令只以文本形式提供，由用户自行复制到终端执行；
///   - 本模块默认关闭，用户需在设置中主动启用。
/// </summary>
public sealed class CatalogViewModel : ObservableObject
{
    private string _selectedCategory = "全部";
    private string _statusText = string.Empty;

    public CatalogViewModel()
    {
        Data = AppServices.Current.Content.Catalog;
    }

    /// <summary>加载结果。</summary>
    public CatalogLoadResult Data { get; }

    /// <summary>是否有内容。</summary>
    public bool HasItems => Data.HasItems;

    /// <summary>加载错误文本，无错误时为空。</summary>
    public string LoadErrorText => Data.Errors.Count == 0
        ? string.Empty
        : string.Join("；", Data.Errors);

    /// <summary>是否有加载错误。</summary>
    public bool HasLoadError => Data.Errors.Count > 0;

    /// <summary>全部分类，含"全部"。</summary>
    public IReadOnlyList<string> Categories
        => ["全部", .. Data.Categories];

    /// <summary>当前选中分类。</summary>
    public string SelectedCategory
    {
        get => _selectedCategory;
        set
        {
            if (SetField(ref _selectedCategory, value))
            {
                OnPropertyChanged(nameof(FilteredItems));
                OnPropertyChanged(nameof(ItemCountText));
            }
        }
    }

    /// <summary>按当前分类过滤后的条目。</summary>
    public IReadOnlyList<CatalogItemViewModel> FilteredItems
        => (SelectedCategory == "全部" ? Data.Items : Data.ByCategory(SelectedCategory))
            .Select(i => new CatalogItemViewModel(i, ReportStatus))
            .ToList();

    /// <summary>条目计数文本。</summary>
    public string ItemCountText => $"{FilteredItems.Count} 项";

    /// <summary>操作反馈文本。</summary>
    public string StatusText
    {
        get => _statusText;
        private set => SetField(ref _statusText, value);
    }

    private void ReportStatus(string message) => StatusText = message;
}

/// <summary>单个条目的展示模型。</summary>
public sealed class CatalogItemViewModel
{
    private readonly Action<string> _report;
    private readonly CatalogItem _item;

    public CatalogItemViewModel(CatalogItem item, Action<string> report)
    {
        _item = item;
        _report = report;
    }

    /// <summary>名称。</summary>
    public string Name => _item.Name;

    /// <summary>发布者。</summary>
    public string Publisher => _item.Publisher;

    /// <summary>分类。</summary>
    public string Category => _item.Category;

    /// <summary>说明。</summary>
    public string Description => _item.Description ?? string.Empty;

    /// <summary>许可标注。</summary>
    public string LicenseNote => _item.LicenseNote ?? string.Empty;

    /// <summary>来源标签。</summary>
    public string SourceLabel => _item.SourceKind switch
    {
        CatalogSourceKind.MicrosoftStore => "微软商店",
        CatalogSourceKind.OfficialWebsite => "官方网站",
        _ => "命令行",
    };

    /// <summary>是否商店条目。</summary>
    public bool IsStoreItem => _item.SourceKind == CatalogSourceKind.MicrosoftStore;

    /// <summary>主操作按钮文案。</summary>
    public string ActionText => IsStoreItem ? "前往商店" : "前往官网";

    /// <summary>是否提供 winget 命令。</summary>
    public bool HasWingetCommand => !string.IsNullOrWhiteSpace(WingetCommandText);

    /// <summary>winget 命令文本。只展示与复制，不执行。</summary>
    public string? WingetCommandText => _item.BuildWingetCommandText();

    /// <summary>
    /// 打开主链接。只用 Process.Start 打开浏览器或商店，
    /// 不下载、不安装任何东西。
    /// </summary>
    public void OpenPrimary()
    {
        var url = _item.PrimaryUrl;
        if (string.IsNullOrWhiteSpace(url))
        {
            _report($"{Name} 缺少可用链接");
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            _report($"已打开：{Name}");
        }
        catch (Exception ex)
        {
            _report($"打开失败：{ex.Message}");
        }
    }

    /// <summary>把 winget 命令复制到剪贴板。</summary>
    public void CopyWingetCommand(Action<string> setClipboard)
    {
        var command = WingetCommandText;
        if (string.IsNullOrWhiteSpace(command))
        {
            return;
        }

        setClipboard(command);
        _report("命令已复制，请自行在终端中执行");
    }
}