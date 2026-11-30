using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace DriveDesk.Infrastructure;

/// <summary>Цветные плашки статусов в таблицах: зелёная (хорошо), красная (плохо), янтарная (внимание).</summary>
public static class Badges
{
    private enum Kind { None, Good, Bad, Warn }

    private static readonly string[] Good = { "Сдан", "Допущен", "Оплачено", "Активна", "Все этапы сданы", "Проведено" };
    private static readonly string[] Bad = { "Не сдан", "Есть долг", "Заблокирована", "Пропущено" };

    private static Kind Classify(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return Kind.None;
        if (Good.Any(g => string.Equals(g, s, StringComparison.OrdinalIgnoreCase))) return Kind.Good;
        if (Bad.Any(b => string.Equals(b, s, StringComparison.OrdinalIgnoreCase))
            || s.StartsWith("Нет допуска", StringComparison.OrdinalIgnoreCase)) return Kind.Bad;
        if (s.StartsWith("Вход закрыт", StringComparison.OrdinalIgnoreCase)
            || s.StartsWith("Ожидает отметки", StringComparison.OrdinalIgnoreCase)) return Kind.Warn;
        return Kind.None;
    }

    private static SolidColorBrush Res(string key) => (SolidColorBrush)Application.Current.FindResource(key);

    private static Brush Fore(Kind k) => k switch
    {
        Kind.Good => Res("SuccessBrush"),
        Kind.Bad => Res("DangerBrush"),
        Kind.Warn => Res("AccentTextBrush"),
        _ => Res("TextBrush")
    };

    private static Brush Back(Kind k)
    {
        if (k == Kind.None) return Brushes.Transparent;
        var c = ((SolidColorBrush)Fore(k)).Color;
        return new SolidColorBrush(Color.FromArgb(0x2A, c.R, c.G, c.B));
    }

    private sealed class Conv : IValueConverter
    {
        private readonly bool _background;
        public Conv(bool background) => _background = background;

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            var kind = Classify(value as string);
            return _background ? Back(kind) : Fore(kind);
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => throw new NotSupportedException();
    }

    /// <summary>Колонка таблицы, в которой текст показан цветной плашкой.</summary>
    public static DataGridTemplateColumn Column(string header, string path, double width)
    {
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding(path));
        text.SetBinding(TextBlock.ForegroundProperty, new Binding(path) { Converter = new Conv(false) });
        text.SetBinding(FrameworkElement.ToolTipProperty, new Binding(path));
        text.SetValue(TextBlock.FontSizeProperty, 12.5);
        text.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        text.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);

        var pill = new FrameworkElementFactory(typeof(Border));
        pill.SetBinding(Border.BackgroundProperty, new Binding(path) { Converter = new Conv(true) });
        pill.SetValue(Border.CornerRadiusProperty, new CornerRadius(10));
        pill.SetValue(Border.PaddingProperty, new Thickness(10, 2, 10, 3));
        pill.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
        pill.AppendChild(text);

        return new DataGridTemplateColumn
        {
            Header = header,
            SortMemberPath = path,
            Width = new DataGridLength(width, DataGridLengthUnitType.Star),
            CellTemplate = new DataTemplate { VisualTree = pill }
        };
    }
}
