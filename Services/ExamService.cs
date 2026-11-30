using DriveDesk.Data;
using DriveDesk.Infrastructure;
using DriveDesk.Validation;
using DriveDesk.ViewModels;
using Microsoft.EntityFrameworkCore;

namespace DriveDesk.Services;

/// <summary>Экзамены: просмотр по ролям, запись результата с проверкой допуска, правка и удаление.</summary>
public static class ExamService
{
    private static SaveResult NoRights => SaveResult.Fail("Недостаточно прав для этого действия");
    private static SaveResult Gone => SaveResult.Fail("Запись не найдена: возможно, её уже удалили");

    // ---------- чтение ----------
    public static List<ExamItem> Load(int? onlyStudentId = null)
    {
        var u = Session.User!;
        using var db = new AppDbContext();
        IQueryable<Exam> q = db.Exams;
        if (u.Role == Role.Student) { var id = u.StudentId; q = q.Where(e => e.StudentId == id); }
        else if (u.Role == Role.Instructor) { var id = u.InstructorId; q = q.Where(e => e.Student.InstructorId == id); }
        if (onlyStudentId != null) { var sid = onlyStudentId; q = q.Where(e => e.StudentId == sid); }

        return q.Select(e => new { e.Id, e.Stage, e.Attempt, e.Date, e.Score, e.Passed, Student = e.Student.FullName })
            .ToList()
            .OrderByDescending(x => x.Date).ThenBy(x => x.Student).ThenBy(x => (int)x.Stage)
            .Select(x => new ExamItem
            {
                Id = x.Id,
                Title = $"{TextHelper.ShortName(x.Student)}, {ExamRules.Title(x.Stage)}, попытка {x.Attempt}",
                Student = x.Student,
                StageTitle = ExamRules.Title(x.Stage),
                Attempt = x.Attempt,
                Date = x.Date,
                Score = x.Score,
                Result = x.Passed ? "Сдан" : "Не сдан"
            }).ToList();
    }

    private static SaveResult Commit(AppDbContext db)
    {
        try { db.SaveChanges(); return SaveResult.Success(); }
        catch (DbUpdateException ex)
        {
            AppPaths.Log(ex);
            return SaveResult.Fail("Не удалось сохранить: данные нарушают ограничения базы (например, такая попытка уже записана).");
        }
    }

    private static void Log(string action, string details)
        => AuditService.Write(Session.User?.Id, action, "Exam", details);

    // ---------- запись / правка ----------
    public static SaveResult Save(int? id, FormValues v)
    {
        if (!Session.IsAdmin) return NoRights;
        var e = new List<string>();

        Check(e, "Дата", Rules.Date(v["Date"]));
        Check(e, "Баллы", Rules.IntRange(v["Score"], 0, 100));
        if (id == null)
        {
            if (!int.TryParse(v["StudentId"], out _)) e.Add("Курсант: выберите курсанта");
            if (!Enum.TryParse<ExamStage>(v["Stage"], out _)) e.Add("Этап: выберите этап экзамена");
        }
        if (e.Count > 0) return new(e);

        var date = Rules.ParseDate(v["Date"])!.Value;
        int score = int.Parse(v["Score"]);

        using var db = new AppDbContext();
        Exam? exam = null;
        int studentId;
        ExamStage stage;
        if (id == null)
        {
            studentId = int.Parse(v["StudentId"]);
            stage = Enum.Parse<ExamStage>(v["Stage"]);
        }
        else
        {
            exam = db.Exams.Find(id.Value);
            if (exam == null) return Gone;
            studentId = exam.StudentId;
            stage = exam.Stage;
        }

        var student = db.Students.Find(studentId);
        if (student == null) return SaveResult.Fail("Курсант не найден");

        // --- общие правила даты и баллов ---
        if (date > DateTime.Today) e.Add("Дата экзамена не может быть в будущем");
        if (date < student.EnrollDate.Date)
            e.Add($"Дата экзамена не может быть раньше начала обучения ({student.EnrollDate:dd.MM.yyyy})");
        if (score > ExamRules.MaxScore(stage))
            e.Add($"Баллы: для этапа «{ExamRules.Title(stage)}» допустимо от 0 до {ExamRules.MaxScore(stage)} ({ExamRules.ScoreHint(stage)})");

        var attempts = db.Exams.Where(x => x.StudentId == studentId && x.Stage == stage)
                               .OrderByDescending(x => x.Attempt).ToList();

        if (id == null)
        {
            if (attempts.Any(x => x.Passed)) e.Add("Этот этап уже сдан, повторная запись не нужна");
            var last = attempts.FirstOrDefault();
            if (last != null && date < last.Date.Date)
                e.Add($"Дата не может быть раньше предыдущей попытки ({last.Date:dd.MM.yyyy})");

            if (e.Count == 0)
            {
                // допуск проверяется автоматически по чек-листу
                var progress = ProgressService.Evaluate(db, studentId);
                foreach (var c in ProgressService.Checklist(stage, progress, date).Where(c => !c.Ok))
                    e.Add("Нет допуска: " + c.Detail);
            }
            if (e.Count > 0) return new(e);

            db.Exams.Add(new Exam
            {
                StudentId = studentId,
                Stage = stage,
                Date = date,
                Score = score,
                Passed = score >= ExamRules.PassScore(stage),
                Attempt = (last?.Attempt ?? 0) + 1
            });
            var r = Commit(db);
            if (r.Ok) Log("Create", $"{student.FullName}: {ExamRules.Title(stage)}, балл {score}");
            return r;
        }

        // --- правка существующей: только последняя попытка этапа ---
        if (attempts.Count > 0 && attempts[0].Id != exam!.Id) e.Add("Изменять можно только последнюю попытку этапа");
        var prev = attempts.FirstOrDefault(x => x.Attempt == exam!.Attempt - 1);
        if (prev != null && date < prev.Date.Date)
            e.Add($"Дата не может быть раньше предыдущей попытки ({prev.Date:dd.MM.yyyy})");

        bool newPassed = score >= ExamRules.PassScore(stage);
        if (exam!.Passed && !newPassed && HasLaterStages(db, studentId, stage))
            e.Add("Нельзя перевести этап в «не сдан»: уже есть результаты следующих этапов");
        if (e.Count > 0) return new(e);

        exam.Date = date;
        exam.Score = score;
        exam.Passed = newPassed;
        var res = Commit(db);
        if (res.Ok) Log("Update", $"{student.FullName}: {ExamRules.Title(stage)}, попытка {exam.Attempt}");
        return res;
    }

    // ---------- удаление ----------
    public static SaveResult Delete(int id)
    {
        if (!Session.IsAdmin) return NoRights;
        using var db = new AppDbContext();
        var exam = db.Exams.Include(x => x.Student).FirstOrDefault(x => x.Id == id);
        if (exam == null) return Gone;

        var e = new List<string>();
        bool hasNextAttempt = db.Exams.Any(x => x.StudentId == exam.StudentId && x.Stage == exam.Stage && x.Attempt > exam.Attempt);
        if (hasNextAttempt) e.Add("Удалять можно только последнюю попытку этапа");
        if (exam.Passed && HasLaterStages(db, exam.StudentId, exam.Stage))
            e.Add("Нельзя удалить: у курсанта уже есть результаты следующих этапов");
        if (e.Count > 0) return new(e);

        db.Exams.Remove(exam);
        var r = Commit(db);
        if (r.Ok) Log("Delete", $"{exam.Student.FullName}: {ExamRules.Title(exam.Stage)}, попытка {exam.Attempt}");
        return r;
    }

    private static bool HasLaterStages(AppDbContext db, int studentId, ExamStage stage)
        => db.Exams.Where(x => x.StudentId == studentId).Select(x => x.Stage).ToList()
                   .Any(s => (int)s > (int)stage);

    private static void Check(List<string> e, string label, string? err)
    {
        if (err != null) e.Add($"{label}: {err}");
    }
}
