using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace DriveDesk.Infrastructure;

/// <summary>true (поле с ошибкой) → красная рамка, иначе обычная.</summary>
public class InvalidBrushConverter : IValueConverter
{
    public static readonly InvalidBrushConverter Instance = new();

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => Application.Current.FindResource(value is true ? "DangerBrush" : "LineBrush");

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
