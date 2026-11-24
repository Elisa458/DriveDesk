using System.Windows.Controls;

namespace DriveDesk.Infrastructure;

public static class InputMasks
{
    /// <summary>Поле даты дд.мм.гггг: только цифры и точки, точки подставляются сами.</summary>
    public static void AttachDate(TextBox tb)
    {
        tb.MaxLength = 10;
        int prev = tb.Text.Length;
        tb.PreviewTextInput += (_, e) => e.Handled = !e.Text.All(c => char.IsDigit(c) || c == '.');
        tb.TextChanged += (_, _) =>
        {
            var t = tb.Text;
            if (t.Length > prev && (t.Length == 2 || t.Length == 5) && char.IsDigit(t[^1]))
            {
                tb.Text = t + ".";
                tb.CaretIndex = tb.Text.Length;
            }
            prev = tb.Text.Length;
        };
    }

    /// <summary>Поле только для цифр.</summary>
    public static void AttachDigits(TextBox tb, int maxLength)
    {
        tb.MaxLength = maxLength;
        tb.PreviewTextInput += (_, e) => e.Handled = !e.Text.All(char.IsDigit);
    }
}
