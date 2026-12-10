using DriveDesk.Data;
using DriveDesk.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace DriveDesk.Services;

/// <summary>Правила экзаменов (учебные значения, можно менять здесь).</summary>
public static class ExamRules
{
    public static readonly ExamStage[] AllStages = Enum.GetValues<ExamStage>();

    public static string Title(ExamStage s) => s switch
    {
        ExamStage.InternalTheory => "Зачёт: теория",
        ExamStage.InternalDriving => "Зачёт: вождение",
        ExamStage.GaiTheory => "ГАИ: теория",
        ExamStage.GaiTrack => "ГАИ: площадка",
        ExamStage.GaiCity => "ГАИ: город",
        _ => s.ToString()
    };

    public static bool IsTheory(ExamStage s) => s is ExamStage.InternalTheory or ExamStage.GaiTheory;

    /// <summary>Теория: верных ответов из 20. Практика: баллы 0–100.</summary>
    public static int MaxScore(ExamStage s) => IsTheory(s) ? 20 : 100;
    public static int PassScore(ExamStage s) => IsTheory(s) ? 18 : 70;

    public static string ScoreHint(ExamStage s) => IsTheory(s)
        ? "верных ответов из 20, зачёт от 18 (не более 2 ошибок)"
        : "баллы от 0 до 100, зачёт от 70";

    /// <summary>Какие этапы должны быть сданы раньше.</summary>
    public static ExamStage[] Prerequisites(ExamStage s) => s switch
    {
        ExamStage.GaiTheory => new[] { ExamStage.InternalTheory, ExamStage.InternalDriving },
        ExamStage.GaiTrack => new[] { ExamStage.GaiTheory },
        ExamStage.GaiCity => new[] { ExamStage.GaiTrack },
        _ => Array.Empty<ExamStage>()
    };
}

public record CheckItem(string Label, bool Ok, string Detail);

public record StudentProgress
{
    public int StudentId { get; init; }
    public string FullName { get; init; } = "";
    public string GroupName { get; init; } = "";
    public string CategoryCode { get; init; } = "";
    public double TheoryDone { get; init; }
    public int TheoryRequired { get; init; }
    public double DrivingDone { get; init; }
    public int DrivingRequired { get; init; }
    public DateTime MedicalUntil { get; init; }
    public HashSet<ExamStage> Passed { get; init; } = new();
    public ExamStage? NextStage { get; init; }
    public long PriceKop { get; init; }
    public long PaidKop { get; init; }
    public long DebtKop => Math.Max(0, PriceKop - PaidKop);
}

/// <summary>Прогресс курсанта и автоматический допуск к экзаменам по чек-листу.</summary>
public static class ProgressService
{
    public static StudentProgress Evaluate(AppDbContext db, int studentId)
    {
        var s = db.Students.Include(x => x.Group).ThenInclude(g => g.Category).First(x => x.Id == studentId);

        // Часы считаются только по проведённым занятиям
        var done = db.Lessons.Where(l => l.StudentId == studentId && l.Status == LessonStatus.Done)
                             .Select(l => new { l.Type, l.DurationMin }).ToList();
        double theory = done.Where(x => x.Type == LessonType.Theory).Sum(x => x.DurationMin) / 60.0;
        double driving = done.Where(x => x.Type == LessonType.Driving).Sum(x => x.DurationMin) / 60.0;

        // теория проводится для групп: считаются проведённые занятия группы после зачисления курсанта
        var enrolled = s.EnrollDate.Date;
        theory += db.TheorySessionGroups
            .Where(x => x.GroupId == s.GroupId && x.Session.Status == LessonStatus.Done && x.Session.StartTime >= enrolled)
            .Select(x => x.Session.DurationMin).ToList().Sum() / 60.0;

        var passed = db.Exams.Where(e => e.StudentId == studentId && e.Passed)
                             .Select(e => e.Stage).ToList().ToHashSet();
        long paid = db.Payments.Where(x => x.StudentId == studentId).Select(x => x.AmountKop).ToList().Sum();

        var p0 = new StudentProgress
        {
            StudentId = s.Id,
            FullName = s.FullName,
            GroupName = s.Group.Name,
            CategoryCode = s.Group.Category.Code,
            TheoryDone = theory,
            TheoryRequired = s.Group.Category.TheoryHours,
            DrivingDone = driving,
            DrivingRequired = s.Group.Category.DrivingHours,
            MedicalUntil = s.MedicalValidUntil,
            Passed = passed,
            PriceKop = s.Group.Category.PriceKop,
            PaidKop = paid
        };

        // ближайший этап: первый из тех, к которым курсант уже допущен, иначе первый несданный
        ExamStage? next = null;
        foreach (var st in ExamRules.AllStages)
            if (!p0.Passed.Contains(st) && Checklist(st, p0, DateTime.Today).All(c => c.Ok)) { next = st; break; }
        next ??= ExamRules.AllStages.Cast<ExamStage?>().FirstOrDefault(st => !p0.Passed.Contains(st!.Value));
        return p0 with { NextStage = next };
    }

    /// <summary>Чек-лист допуска к конкретному этапу на указанную дату экзамена.</summary>
    public static List<CheckItem> Checklist(ExamStage stage, StudentProgress p, DateTime examDate)
    {
        var list = new List<CheckItem>();

        foreach (var pre in ExamRules.Prerequisites(stage))
        {
            bool ok = p.Passed.Contains(pre);
            list.Add(new($"Сдан этап «{ExamRules.Title(pre)}»", ok, $"Не сдан этап «{ExamRules.Title(pre)}»"));
        }
        // Зачёты сдаются параллельно обучению: теоретический после всех часов теории, по вождению после всех часов вождения.
        // К ГАИ допуск только после всего обучения и обоих зачётов.
        bool needTheory = stage != ExamStage.InternalDriving;
        bool needDriving = stage != ExamStage.InternalTheory;
        int at = 0;
        if (needTheory)
            list.Insert(at++, new("Вся теория проведена", p.TheoryDone >= p.TheoryRequired,
                $"Теория: проведено {p.TheoryDone:0.#} из {p.TheoryRequired} ч, осталось {p.TheoryRequired - p.TheoryDone:0.#} ч"));
        if (needDriving)
            list.Insert(at, new("Всё вождение проведено", p.DrivingDone >= p.DrivingRequired,
                $"Вождение: проведено {p.DrivingDone:0.#} из {p.DrivingRequired} ч, осталось {p.DrivingRequired - p.DrivingDone:0.#} ч"));
        if (AppSettings.Current.RequirePayment)
            list.Add(new("Оплата обучения внесена", p.DebtKop == 0,
                $"Задолженность по оплате: {p.DebtKop / 100m:N2} BYN"));
        bool med = p.MedicalUntil.Date >= examDate.Date;
        list.Add(new("Медсправка действительна", med,
            $"Медсправка действует до {p.MedicalUntil:dd.MM.yyyy}, к дате экзамена {examDate:dd.MM.yyyy} она недействительна"));
        return list;
    }
}
