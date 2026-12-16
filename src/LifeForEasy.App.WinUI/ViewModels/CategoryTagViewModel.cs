namespace LifeForEasy.App.WinUI.ViewModels;

/// <summary>优化功能页顶部的可取消分类标签展示模型。</summary>
public sealed class CategoryTagViewModel : ObservableObject
{
    private bool _isSelected;

    public CategoryTagViewModel(string categoryId, string title, string emoji, bool isSelected)
    {
        CategoryId = categoryId;
        Title = title;
        Emoji = emoji;
        _isSelected = isSelected;
    }

    /// <summary>分类 Id（对应 SetupStep.CategoryId）。</summary>
    public string CategoryId { get; }

    /// <summary>分类标题。</summary>
    public string Title { get; }

    /// <summary>分类图标。</summary>
    public string Emoji { get; }

    /// <summary>标签显示文本。</summary>
    public string DisplayText => $"{Emoji} {Title}";

    /// <summary>是否选中（默认全选，可取消）。</summary>
    public bool IsSelected
    {
        get => _isSelected;
        set => SetField(ref _isSelected, value);
    }
}
