using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DriveDesk.Data;
using DriveDesk.Infrastructure;
using DriveDesk.Services;
using DriveDesk.Services.Reports;
using DriveDesk.Validation;
using DriveDesk.ViewModels;
using Microsoft.Win32;

namespace DriveDesk.Views;

/// <summary>Отчёты: настройка параметров и сохранение в PDF, Excel или CSV.</summary>
public partial class ReportsPage : UserControl
{
    private int? _fixedStudentId;

    public ReportsPage()
    {
        InitializeComponent();
        var u = Session.User!;

        using (var db = new AppDbContext())
        {
            if (u.Role == Role.Student)
            {
                var me = db.Students.Find(u.StudentId ?? 0);
                _fixedStudentId = me?.Id;
                CbStudent.Visibility = Visibility.Collapsed;
                TxtStudent.Visibility = Visibility.Visible;
                TxtStudent.Text = me?.FullName ?? "—";
                GroupCard.Visibility = Visibility.Collapsed;
                LoadCard.Visibility = Visibility.Collapsed;
            }
            else
            {
                IQueryable<Student> sq = db.Students;
                if (u.Role == Role.Instructor) { var iid = u.InstructorId; sq = sq.Where(s => s.InstructorId == iid); }
                var students = sq.OrderBy(s => s.FullName).ToList();
                CbStudent.ItemsSource = students.Select(s => new Option(s.Id.ToString(), s.FullName)).ToList();
                if (students.Count > 0) CbStudent.SelectedIndex = 0;

                var groups = db.Groups.OrderBy(g => g.Name).ToList();
                CbGroup.ItemsSource = groups.Select(g => new Option(g.Id.ToString(), g.Name)).ToList();
                if (groups.Count > 0) CbGroup.SelectedIndex = 0;
            }
        }

        // период по умолчанию: последние 90 дней
        InputMasks.AttachDate(TbFrom);
        InputMasks.AttachDate(TbTo);
        TbFrom.Text = DateTime.Today.AddDays(-90).ToString("dd.MM.yyyy");
        TbTo.Text = DateTime.Today.ToString("dd.MM.yyyy");

        CbMonth.ItemsSource = new[]
        {
            "Январь", "Февраль", "Март", "Апрель", "Май", "Июнь",
            "Июль", "Август", "Сентябрь", "Октябрь", "Ноябрь", "Декабрь"
        };
        CbMonth.SelectedIndex = DateTime.Today.Month - 1;
        InputMasks.AttachDigits(TbYear, 4);
        TbYear.Text = DateTime.Today.Year.ToString();
    }

    private Window? OwnerWindow => Window.GetWindow(this);

    // ---------- обработчики ----------
    private void Card_Click(object sender, RoutedEventArgs e)
    {
        CardMsg.Text = "";
        int? sid = _fixedStudentId ?? (int.TryParse(CbStudent.SelectedValue as string, out var n) ? n : null);
        if (sid == null) { CardMsg.Text = "Выберите курсанта"; return; }
        Run(() => ReportService.StudentCard(sid.Value), CardXlsx.IsChecked == true ? ".xlsx" : ".pdf", CardMsg);
    }

    private void Group_Click(object sender, RoutedEventArgs e)
    {
        GroupMsg.Text = "";
        if (!int.TryParse(CbGroup.SelectedValue as string, out var gid)) { GroupMsg.Text = "Выберите группу"; return; }

        var err = Rules.Date(TbFrom.Text) is { } e1 ? "Дата «с»: " + e1
                : Rules.Date(TbTo.Text) is { } e2 ? "Дата «по»: " + e2 : null;
        if (err != null) { GroupMsg.Text = err; return; }
        var from = Rules.ParseDate(TbFrom.Text)!.Value;
        var to = Rules.ParseDate(TbTo.Text)!.Value;
        if (to < from) { GroupMsg.Text = "Дата «по» не может быть раньше даты «с»"; return; }
        if ((to - from).TotalDays > 366 * 3) { GroupMsg.Text = "Период не должен превышать трёх лет"; return; }

        string ext = GrpXlsx.IsChecked == true ? ".xlsx" : GrpCsv.IsChecked == true ? ".csv" : ".pdf";
        Run(() => ReportService.GroupExamResults(gid, from, to), ext, GroupMsg);
    }

    private void Load_Click(object sender, RoutedEventArgs e)
    {
        LoadMsg.Text = "";
        var yearErr = Rules.IntRange(TbYear.Text, 2000, 2100);
        if (yearErr != null) { LoadMsg.Text = "Год: " + yearErr; return; }
        int month = CbMonth.SelectedIndex + 1;
        int year = int.Parse(TbYear.Text);

        string ext = LoadXlsx.IsChecked == true ? ".xlsx" : LoadCsv.IsChecked == true ? ".csv" : ".pdf";
        Run(() => ReportService.InstructorLoad(year, month), ext, LoadMsg);
    }

    // ---------- формирование и сохранение ----------
    private void Run(Func<ReportResult> build, string ext, TextBlock msg)
    {
        Mouse.OverrideCursor = Cursors.Wait;
        ReportResult result;
        try { result = build(); }
        catch (Exception ex)
        {
            AppPaths.Log(ex);
            msg.Text = "Не удалось сформировать отчёт. Подробности записаны в журнал.";
            return;
        }
        finally { Mouse.OverrideCursor = null; }

        if (result.Data == null) { msg.Text = result.Error ?? "Не удалось сформировать отчёт"; return; }

        var dlg = new SaveFileDialog
        {
            Title = "Сохранить отчёт",
            FileName = result.Data.FileBaseName + ext,
            DefaultExt = ext,
            AddExtension = true,
            OverwritePrompt = true,   // перезапись существующего файла только с подтверждением
            Filter = ext switch
            {
                ".xlsx" => "Книга Excel (*.xlsx)|*.xlsx",
                ".csv" => "CSV (*.csv)|*.csv",
                _ => "PDF-документ (*.pdf)|*.pdf"
            }
        };
        if (dlg.ShowDialog(OwnerWindow) != true) return;

        Mouse.OverrideCursor = Cursors.Wait;
        try
        {
            ReportExporter.Export(result.Data, dlg.FileName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppPaths.Log(ex);
            msg.Text = "Не удалось записать файл: он открыт в другой программе или нет доступа к папке. " +
                       "Закройте файл или выберите другое место.";
            return;
        }
        catch (Exception ex)
        {
            AppPaths.Log(ex);
            msg.Text = "Не удалось сохранить отчёт. Подробности записаны в журнал.";
            return;
        }
        finally { Mouse.OverrideCursor = null; }

        AuditService.Write(Session.User?.Id, "Report", "Report", $"{result.Data.Title}: {Path.GetFileName(dlg.FileName)}");

        if (MessageDialog.Confirm(OwnerWindow, "Отчёт сохранён", $"Файл сохранён:\n{dlg.FileName}\n\nОткрыть его сейчас?", "Открыть"))
        {
            try { Process.Start(new ProcessStartInfo { FileName = dlg.FileName, UseShellExecute = true }); }
            catch (Exception ex) { AppPaths.Log(ex); msg.Text = "Файл сохранён, но открыть его не удалось."; }
        }
    }
}
