using System.Globalization;
using System.IO;

namespace DriveDesk.Services.Reports;

public class ReportTable
{
    public string Title { get; init; } = "";
    public string[] Columns { get; init; } = Array.Empty<string>();
    public string EmptyText { get; init; } = "Нет данных.";
    public float[]? Widths { get; init; }                 // относительная ширина колонок в PDF
    public List<object?[]> Rows { get; } = new();
}

/// <summary>Отчёт в нейтральном виде: из него выводятся PDF, Excel и CSV.</summary>
public class ReportData
{
    public string Title { get; set; } = "";
    public string Subtitle { get; set; } = "";
    public string FileBaseName { get; set; } = "report";
    public List<(string Label, string Value)> Summary { get; } = new();
    public List<ReportTable> Tables { get; } = new();
    public int PrimaryTable { get; set; }                 // какая таблица уходит в CSV
}

public record ReportResult(ReportData? Data, string? Error)
{
    public static ReportResult Ok(ReportData d) => new(d, null);
    public static ReportResult Fail(string e) => new(null, e);
}

public static class ReportFormat
{
    public static string Cell(object? v) => v switch
    {
        null => "",
        DateTime d => d.TimeOfDay == TimeSpan.Zero ? d.ToString("dd.MM.yyyy") : d.ToString("dd.MM.yyyy HH:mm"),
        double x => x.ToString("0.##", CultureInfo.CurrentCulture),
        bool b => b ? "да" : "нет",
        _ => v.ToString() ?? ""
    };

    public static string SafeFileName(string s)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
        return s.Replace(' ', '_');
    }
}
