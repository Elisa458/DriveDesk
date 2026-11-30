using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace DriveDesk.Validation;

/// <summary>
/// Правила проверки значений. Используются и формами (проверка при вводе),
/// и сервисами (повторная проверка перед записью): так правила не расходятся.
/// Каждый метод возвращает текст ошибки или null, если значение корректно.
/// </summary>
public static class Rules
{
    private static readonly Regex WordRx = new(@"^\p{L}+(-\p{L}+)*$");
    private static readonly Regex PlateRx = new(@"^\d{4} [ABEIKMHOPCTX]{2}-[1-7]$");
    private static readonly Regex CodeRx = new(@"^[A-Z0-9]{1,3}$");
    private static readonly Regex GroupRx = new(@"^[\p{L}\d-]+$");
    private static readonly Regex LoginRx = new(@"^[A-Za-z0-9_]{3,32}$");

    private const string Required = "Обязательное поле";

    public static string? Selected(string? s)
        => string.IsNullOrWhiteSpace(s) ? "Выберите значение" : null;

    // ---------- ФИО ----------
    public static string? FullName(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return Required;
        s = s.Trim();
        if (s.Length < 2 || s.Length > 100) return "От 2 до 100 символов";
        var words = s.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length < 2 || words.Length > 3) return "Укажите фамилию, имя и (если есть) отчество";
        if (words.Any(w => !WordRx.IsMatch(w))) return "Только буквы, дефис и пробел";
        return null;
    }

    // ---------- Телефон (Беларусь: +375, коды 25, 29, 33, 44) ----------
    public static string? NormalizePhone(string? s)
    {
        var d = new string((s ?? "").Where(char.IsDigit).ToArray());
        if (d.StartsWith("375")) { }
        else if (d.StartsWith("80")) d = "375" + d[2..];
        else if (d.Length == 9) d = "375" + d;
        else return null;

        if (d.Length != 12) return null;
        var code = d.Substring(3, 2);
        if (code is not ("25" or "29" or "33" or "44")) return null;
        return "+" + d;
    }

    public static string? Phone(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return Required;
        return NormalizePhone(s) == null ? "Формат +375 (29) 123-45-67, коды 25, 29, 33, 44" : null;
    }

    /// <summary>+375291234567 → +375 (29) 123-45-67</summary>
    public static string FormatPhone(string n)
        => $"+375 ({n[4..6]}) {n[6..9]}-{n[9..11]}-{n[11..13]}";

    // ---------- Даты (дд.мм.гггг) ----------
    public static DateTime? ParseDate(string? s)
        => DateTime.TryParseExact(s?.Trim(), "dd.MM.yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
           && d.Year >= 1900 ? d : null;

    public static string? Date(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return Required;
        return ParseDate(s) == null ? "Формат дд.мм.гггг" : null;
    }

    public static string? BirthDate(string? s, int minAge)
    {
        var e = Date(s);
        if (e != null) return e;
        var d = ParseDate(s)!.Value;
        var today = DateTime.Today;
        if (d > today) return "Дата не может быть в будущем";
        int age = today.Year - d.Year;
        if (d > today.AddYears(-age)) age--;
        if (age < minAge) return $"Возраст не менее {minAge} лет";
        if (age > 100) return "Возраст не более 100 лет";
        return null;
    }

    // ---------- Автомобиль ----------
    public static string NormalizePlate(string? s)
    {
        var t = (s ?? "").Trim().ToUpperInvariant();
        var sb = new StringBuilder();
        foreach (var c in t)   // кириллические двойники → латиница
            sb.Append(c switch
            {
                'А' => 'A', 'В' => 'B', 'Е' => 'E', 'К' => 'K', 'М' => 'M', 'Н' => 'H',
                'О' => 'O', 'Р' => 'P', 'С' => 'C', 'Т' => 'T', 'Х' => 'X', 'І' => 'I',
                _ => c
            });
        return Regex.Replace(sb.ToString(), @"^(\d{4})\s*", "$1 ");
    }

    public static string? Plate(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return Required;
        return PlateRx.IsMatch(NormalizePlate(s)) ? null : "Формат 1234 AB-7 (буквы A B E I K M H O P C T X)";
    }

    public static string? Model(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return Required;
        var t = s.Trim();
        return t.Length is < 2 or > 50 ? "От 2 до 50 символов" : null;
    }

    // ---------- Группа и категория ----------
    public static string? GroupName(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return Required;
        var t = s.Trim();
        if (t.Length is < 3 or > 20) return "От 3 до 20 символов";
        return GroupRx.IsMatch(t) ? null : "Только буквы, цифры и дефис";
    }

    public static string? CategoryCode(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return Required;
        return CodeRx.IsMatch(s.Trim().ToUpperInvariant()) ? null : "1–3 символа: латинские буквы и цифры";
    }

    public static string? IntRange(string? s, int min, int max)
    {
        if (string.IsNullOrWhiteSpace(s)) return Required;
        if (!int.TryParse(s, out var n) || n < min || n > max) return $"Число от {min} до {max}";
        return null;
    }

    // ---------- Время (чч:мм) ----------
    public static TimeSpan? ParseTime(string? s)
        => !string.IsNullOrWhiteSpace(s)
           && TimeSpan.TryParseExact(s.Trim(), new[] { @"h\:mm", @"hh\:mm" }, CultureInfo.InvariantCulture, out var t)
           && t >= TimeSpan.Zero && t < TimeSpan.FromDays(1) ? t : null;

    public static string? Time(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return Required;
        return ParseTime(s) == null ? "Формат чч:мм (например, 09:30)" : null;
    }

    // ---------- Тема занятия ----------
    public static string? Topic(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return Required;
        var t = s.Trim();
        if (t.Length < 3 || t.Length > 60) return "От 3 до 60 символов";
        if (!t.Any(char.IsLetter)) return "Тема должна содержать буквы";
        if (t.Any(char.IsControl)) return "Недопустимые символы";
        return null;
    }

    // ---------- Деньги (BYN, хранятся в копейках) ----------
    private static readonly Regex MoneyRx = new(@"^\d{1,7}([.,]\d{1,2})?$");

    public static string? Money(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return Required;
        s = s.Trim();
        if (!MoneyRx.IsMatch(s)) return "Сумма в BYN, например 120 или 120,50";
        return ParseKop(s) <= 0 ? "Сумма должна быть больше нуля" : null;
    }

    public static long ParseKop(string s)
        => (long)Math.Round(decimal.Parse(s.Trim().Replace(',', '.'), CultureInfo.InvariantCulture) * 100m);

    public static string FormatBYN(long kop)
        => (kop / 100m).ToString("N2", CultureInfo.GetCultureInfo("ru-RU"));

    // ---------- Логин ----------
    public static string? Login(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return Required;
        return LoginRx.IsMatch(s.Trim()) ? null : "3–32 символа: латиница, цифры и _";
    }
}
