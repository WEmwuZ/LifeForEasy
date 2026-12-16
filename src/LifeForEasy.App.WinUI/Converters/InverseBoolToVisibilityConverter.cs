using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;

namespace LifeForEasy.App.WinUI.Converters;

/// <summary>布尔取反后转可见性：true → Collapsed，false → Visible。</summary>
public sealed partial class InverseBoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
        => value is true ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type targetType, object parameter, string language)
        => value is Visibility.Collapsed;
}