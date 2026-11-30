using System.Globalization;
using DriveDesk.Data;
using DriveDesk.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace DriveDesk.Services.Reports;

/// <summary>Сборка данных отчётов. Права проверяются здесь: курсант видит только свою карточку.</summary>
public static class ReportService
{
    private static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");
    private static string MonthTitle(DateTime d)
    {
        var name = Ru.DateTimeFormat.GetMonthName(d.Month);
        return char.ToUpper(name[0]) + name[1..] + " " + d.Year;
    }

    private const string NoRights = "Недостаточно прав для этого отчёта";

    // ============ 1. Карточка прогресса курсанта ============
    public static ReportResult StudentCard(int studentId)
    {
        var u = Session.User!;
        using var db = new AppDbContext();
        var st = db.Students.Include(s => s.Group).ThenInclude(g => g.Category)
                            .Include(s => s.Instructor)
                            .FirstOrDefault(s => s.Id == studentId);
        if (st == null) return ReportResult.Fail("Курсант не найден");
        if (u.Role == Role.Student && u.StudentId != studentId) return ReportResult.Fail(NoRights);
        if (u.Role == Role.Instructor && st.InstructorId != u.InstructorId) return ReportResult.Fail(NoRights);

        var p = ProgressService.Evaluate(db, studentId);
        string admission;
        if (p.NextStage == null) admission = "Все этапы экзаменов сданы";
        else
        {
            var bad = ProgressService.Checklist(p.NextStage.Value, p, DateTime.Today).Where(c => !c.Ok).ToList();
            admission = bad.Count == 0
                ? $"Допущен к экзамену «{ExamRules.Title(p.NextStage.Value)}»"
                : $"Нет допуска к «{ExamRules.Title(p.NextStage.Value)}»: " + string.Join("; ", bad.Select(c => c.Detail));
        }

        var d = new ReportData
        {
            Title = "Карточка прогресса курсанта",
            Subtitle = $"{st.FullName} · сформировано {DateTime.Now:dd.MM.yyyy HH:mm}",
            FileBaseName = ReportFormat.SafeFileName($"Карточка_{st.FullName.Split(' ')[0]}_{DateTime.Now:yyyyMMdd}")
        };
        d.Summary.Add(("ФИО", st.FullName));
        d.Summary.Add(("Группа / категория", $"{p.GroupName} / {p.CategoryCode}"));
        d.Summary.Add(("Инструктор", st.Instructor?.FullName ?? "не назначен"));
        d.Summary.Add(("Дата зачисления", st.EnrollDate.ToString("dd.MM.yyyy")));
        d.Summary.Add(("Теория, часов", $"{p.TheoryDone:0.#} из {p.TheoryRequired}"));
        d.Summary.Add(("Вождение, часов", $"{p.DrivingDone:0.#} из {p.DrivingRequired}"));
        d.Summary.Add(("Оплата обучения", $"{p.PaidKop / 100m:N2} из {p.PriceKop / 100m:N2} BYN"));
        d.Summary.Add(("Медсправка действительна до", p.MedicalUntil.ToString("dd.MM.yyyy")));
        d.Summary.Add(("Сдано этапов экзамена", $"{p.Passed.Count} из {ExamRules.AllStages.Length}"));
        d.Summary.Add(("Допуск", admission));

        var exams = new ReportTable
        {
            Title = "Экзамены",
            EmptyText = "Результатов экзаменов пока нет.",
            Columns = new[] { "Этап", "Попытка", "Дата", "Баллы", "Результат" },
            Widths = new float[] { 3, 1, 1.4f, 1, 1.4f }
        };
        foreach (var e in db.Exams.Where(x => x.StudentId == studentId).ToList()
                                  .OrderBy(x => x.Date).ThenBy(x => (int)x.Stage))
            exams.Rows.Add(new object?[] { ExamRules.Title(e.Stage), e.Attempt, e.Date, e.Score, e.Passed ? "Сдан" : "Не сдан" });
        d.Tables.Add(exams);

        var lessons = new ReportTable
        {
            Title = "Проведённые занятия",
            EmptyText = "Проведённых занятий пока нет.",
            Columns = new[] { "Дата и время", "Тип", "Минут", "Инструктор", "Комментарий" },
            Widths = new float[] { 2, 1.4f, 1, 3, 4 }
        };
        foreach (var l in db.Lessons.Include(x => x.Instructor)
                                    .Where(x => x.StudentId == studentId && x.Status == LessonStatus.Done)
                                    .OrderBy(x => x.StartTime).Take(300).ToList())
            lessons.Rows.Add(new object?[]
            {
                l.StartTime, l.Type == LessonType.Theory ? "Теория" : "Вождение", l.DurationMin,
                l.Instructor?.FullName ?? "", l.Comment ?? ""
            });
        d.Tables.Add(lessons);
        return ReportResult.Ok(d);
    }

    // ============ 2. Итоги экзаменов по группе за период ============
    public static ReportResult GroupExamResults(int groupId, DateTime from, DateTime to)
    {
        var u = Session.User!;
        if (u.Role == Role.Student) return ReportResult.Fail(NoRights);
        if (to < from) return ReportResult.Fail("Дата «по» не может быть раньше даты «с»");

        using var db = new AppDbContext();
        var grp = db.Groups.Include(g => g.Category).FirstOrDefault(g => g.Id == groupId);
        if (grp == null) return ReportResult.Fail("Группа не найдена");

        IQueryable<Student> sq = db.Students.Where(s => s.GroupId == groupId);
        if (u.Role == Role.Instructor) { var iid = u.InstructorId; sq = sq.Where(s => s.InstructorId == iid); }
        var students = sq.Select(s => new { s.Id, s.FullName }).ToList();
        var names = students.ToDictionary(s => s.Id, s => s.FullName);
        var ids = names.Keys.ToList();

        var fromD = from.Date;
        var toD = to.Date;
        var exams = db.Exams.Where(e => ids.Contains(e.StudentId) && e.Date >= fromD && e.Date <= toD)
                            .ToList().OrderBy(e => e.Date).ThenBy(e => names[e.StudentId]).ToList();

        int passed = exams.Count(e => e.Passed);
        int firstTry = exams.Count(e => e.Passed && e.Attempt == 1);
        double avgPct = exams.Count == 0 ? 0 : exams.Average(e => e.Score * 100.0 / ExamRules.MaxScore(e.Stage));

        var d = new ReportData
        {
            Title = "Итоги экзаменов по группе",
            Subtitle = $"Группа {grp.Name} · период {fromD:dd.MM.yyyy} – {toD:dd.MM.yyyy}",
            FileBaseName = ReportFormat.SafeFileName($"Итоги_экзаменов_{grp.Name}_{fromD:yyyyMMdd}-{toD:yyyyMMdd}"),
            PrimaryTable = 1
        };
        d.Summary.Add(("Группа / категория", $"{grp.Name} / {grp.Category.Code}"));
        d.Summary.Add(("Период", $"{fromD:dd.MM.yyyy} – {toD:dd.MM.yyyy}"));
        d.Summary.Add(("Курсантов в отчёте", names.Count.ToString()));
        d.Summary.Add(("Попыток экзаменов", exams.Count.ToString()));
        d.Summary.Add(("Сдано", passed.ToString()));
        d.Summary.Add(("Доля сдавших", exams.Count == 0 ? "—" : $"{passed * 100.0 / exams.Count:0}%"));
        d.Summary.Add(("Сдали с первой попытки", passed == 0 ? "—" : $"{firstTry * 100.0 / passed:0}% от сданных"));
        d.Summary.Add(("Средний результат", exams.Count == 0 ? "—" : $"{avgPct:0}% от максимума"));

        var byStage = new ReportTable
        {
            Title = "Итоги по этапам",
            Columns = new[] { "Этап", "Попыток", "Сдано", "Сдали с 1-й попытки", "Средний балл", "Средний, % от макс." },
            Widths = new float[] { 3, 1, 1, 2, 1.6f, 2 }
        };
        foreach (var st in ExamRules.AllStages)
        {
            var list = exams.Where(e => e.Stage == st).ToList();
            byStage.Rows.Add(new object?[]
            {
                ExamRules.Title(st), list.Count, list.Count(e => e.Passed), list.Count(e => e.Passed && e.Attempt == 1),
                list.Count == 0 ? null : Math.Round(list.Average(e => e.Score), 1),
                list.Count == 0 ? null : Math.Round(list.Average(e => e.Score * 100.0 / ExamRules.MaxScore(st)), 0)
            });
        }
        d.Tables.Add(byStage);

        var details = new ReportTable
        {
            Title = "Результаты",
            EmptyText = "За выбранный период экзаменов нет.",
            Columns = new[] { "Курсант", "Этап", "Попытка", "Дата", "Баллы", "Результат" },
            Widths = new float[] { 4, 3, 1, 1.5f, 1, 1.5f }
        };
        foreach (var e in exams)
            details.Rows.Add(new object?[] { names[e.StudentId], ExamRules.Title(e.Stage), e.Attempt, e.Date, e.Score, e.Passed ? "Сдан" : "Не сдан" });
        d.Tables.Add(details);
        return ReportResult.Ok(d);
    }

    // ============ 3. Загрузка инструкторов за месяц ============
    public static ReportResult InstructorLoad(int year, int month)
    {
        var u = Session.User!;
        if (u.Role == Role.Student) return ReportResult.Fail(NoRights);
        if (month < 1 || month > 12 || year < 2000 || year > 2100) return ReportResult.Fail("Некорректный месяц или год");

        var from = new DateTime(year, month, 1);
        var to = from.AddMonths(1);

        using var db = new AppDbContext();
        IQueryable<Instructor> iq = db.Instructors;
        if (u.Role == Role.Instructor) { var iid = u.InstructorId; iq = iq.Where(i => i.Id == iid); }
        var instructors = iq.OrderBy(i => i.FullName).Select(i => new { i.Id, i.FullName, i.Kind }).ToList();
        var lessons = db.Lessons.Where(l => l.StartTime >= from && l.StartTime < to && l.InstructorId != null).ToList();
        var sessions = db.TheorySessions.Where(s => s.StartTime >= from && s.StartTime < to).ToList();

        var d = new ReportData
        {
            Title = "Загрузка сотрудников",
            Subtitle = $"{MonthTitle(from)} · сформировано {DateTime.Now:dd.MM.yyyy HH:mm}",
            FileBaseName = ReportFormat.SafeFileName($"Загрузка_инструкторов_{from:yyyy-MM}")
        };
        var table = new ReportTable
        {
            Title = "Загрузка",
            EmptyText = "Нет данных за выбранный месяц.",
            Columns = new[] { "Сотрудник", "Должность", "Проведено", "Запланировано", "Отменено", "Пропущено", "Вождение, ч", "Теория, ч", "Курсантов" },
            Widths = new float[] { 4, 2.2f, 1.4f, 1.8f, 1.4f, 1.4f, 1.6f, 1.4f, 1.4f }
        };
        int totDone = 0, totPlanned = 0, totCancelled = 0, totMissed = 0;
        double totDriving = 0, totTheory = 0;
        foreach (var i in instructors)
        {
            var own = lessons.Where(l => l.InstructorId == i.Id).ToList();
            var done = own.Where(l => l.Status == LessonStatus.Done).ToList();
            double driving = done.Where(l => l.Type == LessonType.Driving).Sum(l => l.DurationMin) / 60.0;
            double theory = done.Where(l => l.Type == LessonType.Theory).Sum(l => l.DurationMin) / 60.0;
            int planned = own.Count(l => l.Status == LessonStatus.Planned);
            int cancelled = own.Count(l => l.Status == LessonStatus.Cancelled);
            int missed = own.Count(l => l.Status == LessonStatus.Missed);

            // занятия теории преподавателя (для групп)
            var ownS = sessions.Where(s => s.TeacherId == i.Id).ToList();
            var doneS = ownS.Where(s => s.Status == LessonStatus.Done).ToList();
            planned += ownS.Count(s => s.Status == LessonStatus.Planned);
            cancelled += ownS.Count(s => s.Status == LessonStatus.Cancelled);
            theory += doneS.Sum(s => s.DurationMin) / 60.0;
            table.Rows.Add(new object?[]
            {
                i.FullName, i.Kind == StaffKind.Teacher ? "Преподаватель" : "Инструктор", done.Count + doneS.Count, planned, cancelled, missed, Math.Round(driving, 1), Math.Round(theory, 1),
                done.Select(l => l.StudentId).Distinct().Count()
            });
            totDone += done.Count + doneS.Count; totPlanned += planned; totCancelled += cancelled; totMissed += missed;
            totDriving += driving; totTheory += theory;
        }
        d.Tables.Add(table);

        d.Summary.Add(("Месяц", MonthTitle(from)));
        d.Summary.Add(("Инструкторов в отчёте", instructors.Count.ToString()));
        d.Summary.Add(("Проведено занятий", totDone.ToString()));
        d.Summary.Add(("Запланировано", totPlanned.ToString()));
        d.Summary.Add(("Отменено", totCancelled.ToString()));
        d.Summary.Add(("Пропущено", totMissed.ToString()));
        d.Summary.Add(("Часов вождения", $"{totDriving:0.#}"));
        d.Summary.Add(("Часов теории", $"{totTheory:0.#}"));
        return ReportResult.Ok(d);
    }
}
