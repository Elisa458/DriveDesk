using System.Windows;

namespace DriveDesk.Infrastructure;

public static class ThemeManager
{
    /// <summary>Подменяет словарь цветов (индекс 0 в App.xaml); DynamicResource обновляет интерфейс сам.</summary>
    public static void Apply(string theme)
    {
        var name = theme == "Light" ? "Light" : "Dark";
        var dict = new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/Themes/{name}.xaml", UriKind.Absolute)
        };
        Application.Current.Resources.MergedDictionaries[0] = dict;
    }
}
