using DriveDesk.Data;
using DriveDesk.Infrastructure;
using DriveDesk.Validation;
using DriveDesk.ViewModels;
using Microsoft.EntityFrameworkCore;

namespace DriveDesk.Services;

public class CardLesson
{
    public DateTime Start { get; init; }
    public string Type { get; init; } = "";
    public string Status { get; init; } = "";
    public string Comment { get; init; } = "";
}

public class CardPayment
{
    public DateTime Date { get; init; }
    public long AmountKop { get; init; }
    public string Note { get; init; } = "";
}

public class CardRemark
{
    public DateTime Date { get; init; }
    public string Author { get; init; } = "";
    public string Text { get; init; } = "";
}

public class StudentCardData
{
    public int Id { get; init; }
    public string FullName { get; init; } = "";
    public string Phone { get; init; } = "";
    public DateTime BirthDate { get; init; }
    public DateTime EnrollDate { get; init; }
    public string GroupName { get; init; } = "";
    public string CategoryCode { get; init; } = "";
    public string InstructorName { get; init; } = "";
    public StudentProgress Progress { get; init; } = null!;
    public DrivingQuota Quota { get; init; } = null!;
    public List<CheckItem> Checklist { get; init; } = new();
    public List<ExamItem> Exams { get; init; } = new();
    public List<CardLesson> Lessons { get; init; } = new();
    public List<CardRemark> Remarks { get; init; } = new();
    public List<CardPayment>? Payments { get; init; }        // null: оплату этому пользователю не показываем
    public DateTime? NextLessonStart { get; init; }
    public string NextLessonType { get; init; } = "";
    public string NextLessonInstructor { get; init; } = "";
}

public record StudentCardResult(StudentCardData? Data, string? Error);

/// <summary>Данные карточки курсанта. Права проверяются здесь: курсант видит только себя, инструктор только своих курсантов.</summary>
public static class StudentCardService
{
    public static StudentCardResult Load(int studentId)
    {
        var u = Session.User!;
        var now = DateTime.Now;
        using var db = new AppDbContext();

        var st = db.Students.Include(s => s.Group).ThenInclude(g => g.Category)
                            .Include(s => s.Instructor)
                            .FirstOrDefault(s => s.Id == studentId);
        if (st == null) return new(null, "Карточка курсанта не найдена");
        if ((u.Role == Role.Student && u.StudentId != studentId)
            || (u.Role == Role.Instructor && st.InstructorId != u.InstructorId))
            return new(null, "Недостаточно прав для просмотра этой карточки");

        var p = ProgressService.Evaluate(db, studentId);
        var checklist = p.NextStage == null
            ? new List<CheckItem>()
            : ProgressService.Checklist(p.NextStage.Value, p, DateTime.Today);

        // прошедшие занятия (последние 15) и замечания инструктора
        var past = db.Lessons.Include(l => l.Instructor)
            .Where(l => l.StudentId == studentId && l.StartTime <= now)
            .OrderByDescending(l => l.StartTime).Take(15).ToList();
        var lessons = past.Select(l => new CardLesson
        {
            Start = l.StartTime,
            Type = l.Type == LessonType.Theory ? "Теория" : "Вождение",
            Status = l.Status switch
            {
                LessonStatus.Done => "Проведено",
                LessonStatus.Missed => "Пропущено",
                LessonStatus.Cancelled => "Отменено",
                _ => "Ожидает отметки"
            },
            Comment = l.Comment ?? ""
        }).ToList();

        var remarks = db.Lessons.Include(l => l.Instructor)
            .Where(l => l.StudentId == studentId && l.Comment != null
                        && (l.Status == LessonStatus.Done || l.Status == LessonStatus.Missed))
            .OrderByDescending(l => l.StartTime).Take(6).ToList()
            .Select(l => new CardRemark
            {
                Date = l.StartTime,
                Author = TextHelper.ShortName(l.Instructor?.FullName),
                Text = l.Comment!
            }).ToList();

        // оплата: только администратору и самому курсанту
        List<CardPayment>? payments = null;
        if (u.Role == Role.Admin || (u.Role == Role.Student && u.StudentId == studentId))
            payments = db.Payments.Where(x => x.StudentId == studentId).OrderByDescending(x => x.Date).ToList()
                .Select(x => new CardPayment { Date = x.Date, AmountKop = x.AmountKop, Note = x.Note ?? "" }).ToList();

        var next = db.Lessons.Include(l => l.Instructor)
            .Where(l => l.StudentId == studentId && l.Status == LessonStatus.Planned && l.StartTime >= now)
            .OrderBy(l => l.StartTime).FirstOrDefault();

        var nextTheory = db.TheorySessions.Include(x => x.Teacher)
            .Where(x => x.Groups.Any(g => g.GroupId == st.GroupId) && x.Status == LessonStatus.Planned && x.StartTime >= now)
            .OrderBy(x => x.StartTime).FirstOrDefault();
        DateTime? nextStart = next?.StartTime;
        string nextType = next == null ? "" : next.Type == LessonType.Theory ? "теория" : "вождение";
        string nextWho = TextHelper.ShortName(next?.Instructor?.FullName);
        if (nextTheory != null && (nextStart == null || nextTheory.StartTime < nextStart))
        {
            nextStart = nextTheory.StartTime;
            nextType = "теория";
            nextWho = TextHelper.ShortName(nextTheory.Teacher.FullName);
        }

        var data = new StudentCardData
        {
            Id = st.Id,
            FullName = st.FullName,
            Phone = Rules.NormalizePhone(st.Phone) is { } n ? Rules.FormatPhone(n) : st.Phone,
            BirthDate = st.BirthDate,
            EnrollDate = st.EnrollDate,
            GroupName = st.Group.Name,
            CategoryCode = st.Group.Category.Code,
            InstructorName = st.Instructor?.FullName ?? "",
            Progress = p,
            Quota = LessonService.GetQuota(db, studentId),
            Checklist = checklist,
            Exams = ExamService.Load(studentId),
            Lessons = lessons,
            Remarks = remarks,
            Payments = payments,
            NextLessonStart = nextStart,
            NextLessonType = nextType,
            NextLessonInstructor = nextWho
        };
        return new(data, null);
    }
}
