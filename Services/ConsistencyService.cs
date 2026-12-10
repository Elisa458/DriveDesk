using DriveDesk.Data;
using DriveDesk.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace DriveDesk.Services;

public record DataIssue(string Student, string Text, int? ExamId);

/// <summary>
/// Проверка данных на соответствие порядку обучения: сначала обучение и зачёты, и только потом ГАИ;
/// вождение открывается после части теории. Нужна, чтобы найти старые тестовые или ошибочные записи.
/// </summary>
public static class ConsistencyService
{
    public static List<DataIssue> Check()
    {
        var issues = new List<DataIssue>();
        if (!Session.IsAdmin) return issues;

        using var db = new AppDbContext();
        int percent = AppSettings.Current.DrivingAfterTheoryPercent;

        foreach (var st in db.Students.Include(s => s.Group).ThenInclude(g => g.Category).OrderBy(s => s.FullName).ToList())
        {
            var p = ProgressService.Evaluate(db, st.Id);

            // 1. результаты зачётов и экзаменов должны соответствовать часам и порядку этапов
            foreach (var e in db.Exams.Where(x => x.StudentId == st.Id).OrderBy(x => x.Date).ToList())
            {
                var reasons = new List<string>();
                bool needTheory = e.Stage != ExamStage.InternalDriving;
                bool needDriving = e.Stage != ExamStage.InternalTheory;
                if (needTheory && p.TheoryDone < p.TheoryRequired)
                    reasons.Add($"теория проведена {p.TheoryDone:0.#} из {p.TheoryRequired} ч");
                if (needDriving && p.DrivingDone < p.DrivingRequired)
                    reasons.Add($"вождение проведено {p.DrivingDone:0.#} из {p.DrivingRequired} ч");
                foreach (var pre in ExamRules.Prerequisites(e.Stage).Where(pre => !p.Passed.Contains(pre)))
                    reasons.Add($"не сдан этап «{ExamRules.Title(pre)}»");

                if (reasons.Count > 0)
                    issues.Add(new(st.FullName, $"{ExamRules.Title(e.Stage)} от {e.Date:dd.MM.yyyy}: " + string.Join(", ", reasons), e.Id));
            }

            // 2. вождение не раньше, чем проведена нужная доля теории
            if (percent > 0)
            {
                double need = Math.Ceiling(p.TheoryRequired * percent / 100.0 * 2) / 2;
                var theory = db.TheorySessionGroups
                    .Where(x => x.GroupId == st.GroupId && x.Session.Status == LessonStatus.Done && x.Session.StartTime >= st.EnrollDate.Date)
                    .Select(x => new { x.Session.StartTime, x.Session.DurationMin }).ToList()
                    .Concat(db.Lessons.Where(l => l.StudentId == st.Id && l.Type == LessonType.Theory && l.Status == LessonStatus.Done)
                                      .Select(l => new { l.StartTime, l.DurationMin }).ToList())
                    .ToList();

                foreach (var l in db.Lessons.Where(l => l.StudentId == st.Id && l.Type == LessonType.Driving && !l.IsExtra
                                                        && (l.Status == LessonStatus.Planned || l.Status == LessonStatus.Done))
                                            .OrderBy(l => l.StartTime).ToList())
                {
                    double before = theory.Where(x => x.StartTime <= l.StartTime).Sum(x => x.DurationMin) / 60.0;
                    if (before < need)
                    {
                        issues.Add(new(st.FullName,
                            $"вождение {l.StartTime:dd.MM.yyyy HH:mm}: к этой дате проведено {before:0.#} ч теории, а нужно не меньше {need:0.#} ч", null));
                        break;   // по одной записи на курсанта
                    }
                }
            }
        }
        return issues;
    }

    /// <summary>Удаляет результаты зачётов и экзаменов, нарушающие порядок. Возвращает число удалённых записей.</summary>
    public static int FixExams()
    {
        if (!Session.IsAdmin) return 0;
        int removed = 0;
        for (int round = 0; round < 5; round++)
        {
            var ids = Check().Where(i => i.ExamId != null).Select(i => i.ExamId!.Value).Distinct().ToList();
            if (ids.Count == 0) break;

            using var db = new AppDbContext();
            var exams = db.Exams.Where(e => ids.Contains(e.Id)).ToList();
            db.Exams.RemoveRange(exams);
            db.SaveChanges();
            removed += exams.Count;
        }
        if (removed > 0)
            AuditService.Write(Session.User?.Id, "Delete", "Exam", $"Очистка результатов, нарушающих порядок обучения: {removed}");
        return removed;
    }
}
