using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace DriveDesk.Infrastructure;

/// <summary>Анимации появления: fade 0→1 и сдвиг по Y за 250 мс (CubicEase).</summary>
public static class Anim
{
    private static readonly IEasingFunction Ease = new CubicEase { EasingMode = EasingMode.EaseOut };

    public static void SlideFadeIn(FrameworkElement el, double dy = 12, int ms = 250, int delayMs = 0)
    {
        if (!AppSettings.Current.AnimationsEnabled) return;

        var tt = new TranslateTransform(0, dy);
        el.RenderTransform = tt;
        el.Opacity = 0;

        var begin = TimeSpan.FromMilliseconds(delayMs);
        var dur = TimeSpan.FromMilliseconds(ms);
        el.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(0, 1, dur) { BeginTime = begin, EasingFunction = Ease });
        tt.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(dy, 0, dur) { BeginTime = begin, EasingFunction = Ease });
    }

    /// <summary>Каскад: элементы появляются по очереди с шагом stepMs.</summary>
    public static void Cascade(IEnumerable<FrameworkElement> items, int stepMs = 50)
    {
        int i = 0;
        foreach (var el in items) SlideFadeIn(el, 12, 250, i++ * stepMs);
    }
}
