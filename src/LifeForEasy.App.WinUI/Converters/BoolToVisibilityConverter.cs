using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;

namespace LifeForEasy.App.WinUI.Converters;

/// <summary>布尔转可见性：true → Visible，false → Collapsed。</summary>
public sealed partial class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
        => value is true ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, string language)
        => value is Visibility.Visible;
}