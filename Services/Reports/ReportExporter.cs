using System.IO;
using System.Text;
using ClosedXML.Excel;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace DriveDesk.Services.Reports;

/// <summary>Вывод отчёта в файл. Формат выбирается по расширению: .pdf, .xlsx, .csv.</summary>
public static class ReportExporter
{
    static ReportExporter()
    {
        // QuestPDF: Community-лицензия бесплатна для учебных и некоммерческих проектов
        QuestPDF.Settings.License = LicenseType.Community;
    }

    public static void Export(ReportData data, string path)
    {
        switch (Path.GetExtension(path).ToLowerInvariant())
        {
            case ".pdf": ToPdf(data, path); break;
            case ".xlsx": ToExcel(data, path); break;
            case ".csv": ToCsv(data, path); break;
            default: throw new NotSupportedException("Неизвестный формат файла");
        }
    }

    // ---------------- CSV (без библиотек) ----------------
    private static string Esc(string s)
        => s.IndexOfAny(new[] { ';', '"', '\n', '\r' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;

    private static void ToCsv(ReportData d, string path)
    {
        var t = d.Tables[Math.Min(d.PrimaryTable, d.Tables.Count - 1)];
        // UTF-8 с BOM и разделитель «;»: Excel в русской локали открывает такой файл правильно
        using var w = new StreamWriter(path, false, new UTF8Encoding(true));
        w.WriteLine(string.Join(";", t.Columns.Select(Esc)));
        foreach (var row in t.Rows)
            w.WriteLine(string.Join(";", row.Select(c => Esc(ReportFormat.Cell(c)))));
    }

    // ---------------- Excel (ClosedXML) ----------------
    private static void Put(IXLCell c, object? v)
    {
        switch (v)
        {
            case null: break;
            case DateTime dt:
                c.Value = dt;
                c.Style.DateFormat.Format = dt.TimeOfDay == TimeSpan.Zero ? "dd.MM.yyyy" : "dd.MM.yyyy HH:mm";
                break;
            case int i: c.Value = i; break;
            case double x: c.Value = x; break;
            default: c.Value = v.ToString() ?? ""; break;
        }
    }

    private static string SheetName(string title, HashSet<string> used)
    {
        var name = new string(title.Where(ch => !"[]:*?/\\".Contains(ch)).ToArray());
        if (name.Length == 0) name = "Лист";
        if (name.Length > 31) name = name[..31];
        var unique = name;
        int n = 2;
        while (!used.Add(unique)) unique = $"{name[..Math.Min(name.Length, 28)]} {n++}";
        return unique;
    }

    private static void ToExcel(ReportData d, string path)
    {
        using var wb = new XLWorkbook();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (d.Summary.Count > 0)
        {
            var ws = wb.AddWorksheet(SheetName("Сводка", used));
            ws.Cell(1, 1).Value = d.Title;
            ws.Cell(1, 1).Style.Font.Bold = true;
            ws.Cell(1, 1).Style.Font.FontSize = 16;
            ws.Cell(2, 1).Value = d.Subtitle;
            int r = 4;
            foreach (var (label, value) in d.Summary)
            {
                ws.Cell(r, 1).Value = label;
                ws.Cell(r, 1).Style.Font.Bold = true;
                ws.Cell(r, 2).Value = value;
                r++;
            }
            ws.Column(1).Width = 34;
            ws.Column(2).Width = 60;
            ws.Column(2).Style.Alignment.WrapText = true;
        }

        foreach (var t in d.Tables)
        {
            var ws = wb.AddWorksheet(SheetName(t.Title, used));
            for (int c = 0; c < t.Columns.Length; c++)
            {
                var h = ws.Cell(1, c + 1);
                h.Value = t.Columns[c];
                h.Style.Font.Bold = true;
                h.Style.Fill.BackgroundColor = XLColor.FromHtml("#E5E7EB");
            }
            for (int r = 0; r < t.Rows.Count; r++)
                for (int c = 0; c < t.Columns.Length; c++)
                    Put(ws.Cell(r + 2, c + 1), c < t.Rows[r].Length ? t.Rows[r][c] : null);

            ws.SheetView.FreezeRows(1);
            ws.Columns().AdjustToContents();
        }
        wb.SaveAs(path);
    }

    // ---------------- PDF (QuestPDF) ----------------
    private static void ToPdf(ReportData d, string path)
    {
        bool wide = d.Tables.Any(t => t.Columns.Length > 6);

        Document.Create(doc =>
        {
            doc.Page(page =>
            {
                page.Size(wide ? PageSizes.A4.Landscape() : PageSizes.A4);
                page.Margin(32);
                page.DefaultTextStyle(x => x.FontFamily("Segoe UI", "Arial").FontSize(10));

                page.Header().PaddingBottom(10).Column(col =>
                {
                    col.Item().Text(d.Title).FontSize(18).Bold();
                    col.Item().Text(d.Subtitle).FontColor(Colors.Grey.Darken1);
                });

                page.Content().Column(col =>
                {
                    col.Spacing(14);

                    if (d.Summary.Count > 0)
                        col.Item().Table(t =>
                        {
                            t.ColumnsDefinition(c => { c.RelativeColumn(2); c.RelativeColumn(4); });
                            foreach (var (label, value) in d.Summary)
                            {
                                t.Cell().PaddingVertical(3).Text(label).FontColor(Colors.Grey.Darken1);
                                t.Cell().PaddingVertical(3).Text(value).SemiBold();
                            }
                        });

                    foreach (var tb in d.Tables)
                    {
                        var table = tb;
                        col.Item().Column(c2 =>
                        {
                            c2.Item().PaddingBottom(4).Text(table.Title).FontSize(12).Bold();
                            if (table.Rows.Count == 0)
                            {
                                c2.Item().Text("Нет данных за выбранный период.").FontColor(Colors.Grey.Darken1);
                                return;
                            }
                            c2.Item().Table(t =>
                            {
                                t.ColumnsDefinition(c =>
                                {
                                    for (int i = 0; i < table.Columns.Length; i++)
                                        c.RelativeColumn(table.Widths != null && i < table.Widths.Length ? table.Widths[i] : 1);
                                });
                                t.Header(h =>
                                {
                                    foreach (var name in table.Columns)
                                        h.Cell().Background(Colors.Grey.Lighten3).Padding(4).Text(name).SemiBold();
                                });
                                foreach (var row in table.Rows)
                                    for (int i = 0; i < table.Columns.Length; i++)
                                        t.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4)
                                            .Text(ReportFormat.Cell(i < row.Length ? row[i] : null));
                            });
                        });
                    }
                });

                page.Footer().AlignCenter().Text(x =>
                {
                    x.DefaultTextStyle(s => s.FontSize(8).FontColor(Colors.Grey.Medium));
                    x.Span($"DriveDesk · {DateTime.Now:dd.MM.yyyy HH:mm} · стр. ");
                    x.CurrentPageNumber();
                    x.Span(" из ");
                    x.TotalPages();
                });
            });
        }).GeneratePdf(path);
    }
}
