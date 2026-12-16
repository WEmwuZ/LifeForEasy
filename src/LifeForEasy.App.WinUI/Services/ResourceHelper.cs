namespace LifeForEasy.App.WinUI.Services;

/// <summary>
/// 资源字符串读取。资源键缺失时返回键本身，便于开发期发现遗漏。
/// 非打包模式下资源加载可能不可用，此时同样回退到键名。
/// </summary>
public static class ResourceHelper
{
    private static Microsoft.Windows.ApplicationModel.Resources.ResourceLoader? _loader;

    private static Microsoft.Windows.ApplicationModel.Resources.ResourceLoader? Loader
    {
        get
        {
            if (_loader is not null)
            {
                return _loader;
            }

            try
            {
                _loader = new Microsoft.Windows.ApplicationModel.Resources.ResourceLoader();
            }
            catch (Exception)
            {
                _loader = null;
            }

            return _loader;
        }
    }

    /// <summary>按资源键取值。</summary>
    public static string Get(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return string.Empty;
        }

        try
        {
            var value = Loader?.GetString(key);
            return string.IsNullOrEmpty(value) ? key : value;
        }
        catch (Exception)
        {
            return key;
        }
    }

    /// <summary>带格式化的资源取值。</summary>
    public static string Format(string key, params object[] args)
    {
        var template = Get(key);
        try
        {
            return string.Format(template, args);
        }
        catch (FormatException)
        {
            return template;
        }
    }

    /// <summary>格式化字节数为可读文本。</summary>
    public static string FormatBytes(long bytes)
    {
        if (bytes <= 0)
        {
            return "—";
        }

        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return $"{value:0.#} {units[unit]}";
    }
}

