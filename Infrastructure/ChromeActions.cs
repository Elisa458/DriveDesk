using System.Windows;
using System.Windows.Controls;

namespace DriveDesk.Infrastructure;

/// <summary>Действия кнопок собственной строки заголовка окна: Minimize, Maximize, Close.</summary>
public static class ChromeActions
{
    public static readonly DependencyProperty ActionProperty =
        DependencyProperty.RegisterAttached("Action", typeof(string), typeof(ChromeActions),
            new PropertyMetadata(null, OnActionChanged));

    public static string? GetAction(DependencyObject o) => (string?)o.GetValue(ActionProperty);
    public static void SetAction(DependencyObject o, string? value) => o.SetValue(ActionProperty, value);

    private static void OnActionChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Button b) return;
        b.Click -= OnClick;
        b.Click += OnClick;
    }

    private static void OnClick(object sender, RoutedEventArgs e)
    {
        var b = (Button)sender;
        var w = Window.GetWindow(b);
        if (w == null) return;
        switch (GetAction(b))
        {
            case "Minimize": w.WindowState = WindowState.Minimized; break;
            case "Maximize":
                w.WindowState = w.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
                break;
            case "Close": w.Close(); break;
        }
    }
}
