using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using DriveDesk.Infrastructure;

namespace DriveDesk.Views;

/// <summary>Кольцо прогресса: окружность с пунктиром, заполнение анимируется смещением пунктира.</summary>
public static class ProgressRings
{
    public static UIElement Make(FrameworkElement owner, double fraction, string center, string caption, string brushKey)
    {
        const double D = 112, T = 11;
        fraction = Math.Max(0, Math.Min(1, fraction));

        var card = new Border { Style = (Style)owner.FindResource("Card"), Margin = new Thickness(6, 0, 6, 0) };
        var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        var ring = new Grid { Width = D, Height = D, Margin = new Thickness(0, 4, 0, 10) };

        var back = new Ellipse { Width = D - T, Height = D - T, StrokeThickness = T };
        back.SetResourceReference(Shape.StrokeProperty, "LineBrush");
        ring.Children.Add(back);

        if (fraction > 0)
        {
            double c = Math.PI * (D - T) / T;   // длина окружности в единицах толщины линии
            var front = new Ellipse
            {
                Width = D - T,
                Height = D - T,
                StrokeThickness = T,
                StrokeDashArray = new DoubleCollection { c, c },
                StrokeDashCap = PenLineCap.Round,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = new RotateTransform(-90)   // старт сверху
            };
            front.SetResourceReference(Shape.StrokeProperty, brushKey);
            double target = c * (1 - fraction);
            if (AppSettings.Current.AnimationsEnabled)
            {
                front.StrokeDashOffset = c;
                front.BeginAnimation(Shape.StrokeDashOffsetProperty,
                    new DoubleAnimation(c, target, TimeSpan.FromMilliseconds(900))
                    { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            }
            else front.StrokeDashOffset = target;
            ring.Children.Add(front);
        }

        ring.Children.Add(new TextBlock
        {
            Text = center,
            FontFamily = (System.Windows.Media.FontFamily)owner.FindResource("HeadingFont"),
            FontWeight = FontWeights.Bold,
            FontSize = 20,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        });

        stack.Children.Add(ring);
        stack.Children.Add(new TextBlock
        {
            Text = caption,
            Style = (Style)owner.FindResource("Caption"),
            HorizontalAlignment = HorizontalAlignment.Center
        });
        card.Child = stack;
        return card;
    }
}
