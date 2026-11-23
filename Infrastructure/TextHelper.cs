namespace DriveDesk.Infrastructure;

public static class TextHelper
{
    /// <summary>Иванов Алексей Сергеевич → Иванов А.С.</summary>
    public static string ShortName(string? full)
    {
        if (string.IsNullOrWhiteSpace(full)) return "—";
        var p = full.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (p.Length < 2) return full;
        return p[0] + " " + string.Concat(p.Skip(1).Select(w => w[0] + "."));
    }
}
