using DriveDesk.Data;
using DriveDesk.Infrastructure;

namespace DriveDesk.Services;

public enum HitKind { Student, Instructor, Vehicle, Group, Category, Lesson, Exam }

public record SearchHit(HitKind Kind, int Id, string Title, string Subtitle, DateTime? Date = null,
                        int? RelatedId = null, string? RelatedTitle = null);
public record SearchGroup(string Title, List<SearchHit> Hits);

/// <summary>
/// Сквозной поиск. Результаты ограничены правами роли: курсант ищет только по своим данным,
/// инструктор по своим курсантам, занятиям и экзаменам, администратор по всему.
/// Сравнение выполняется в памяти (SQLite LIKE не различает регистр кириллицы).
/// </summary>
public static class SearchService
{
    private const int PerGroup = 6;

    private static string Digits(string s) => new(s.Where(char.IsDigit).ToArray());

    public static List<SearchGroup> Search(string? query)
    {
        var q = (query ?? "").Trim();
        var result = new List<SearchGroup>();
        if (q.Length < 2) return result;

        var u = Session.User!;
        var now = DateTime.Now;
        var qDigits = Digits(q);

        bool Has(params string?[] fields) =>
            fields.Any(f => f != null && f.Contains(q, StringComparison.OrdinalIgnoreCase));
        bool PhoneMatch(string? phone) =>
            qDigits.Length >= 3 && phone != null && Digits(phone).Contains(qDigits);

        using var db = new AppDbContext();

        // ---------- курсанты ----------
        IQueryable<Student> sq = db.Students;
        IQueryable<Lesson> lq = db.Lessons;
        IQueryable<Exam> eq = db.Exams;
        if (u.Role == Role.Student)
        {
            var id = u.StudentId;
            sq = sq.Where(s => s.Id == id);
            lq = lq.Where(l => l.StudentId == id);
            eq = eq.Where(e => e.StudentId == id);
        }
        else if (u.Role == Role.Instructor)
        {
            var id = u.InstructorId;
            sq = sq.Where(s => s.InstructorId == id);
            lq = lq.Where(l => l.InstructorId == id);
            eq = eq.Where(e => e.Student.InstructorId == id);
        }

        var students = sq.Select(s => new
        {
            s.Id, s.FullName, s.Phone,
            Group = s.Group.Name,
            Instr = s.Instructor != null ? s.Instructor.FullName : ""
        }).ToList();
        Add(result, "Курсанты", students
            .Where(s => Has(s.FullName, s.Group, s.Instr, s.Phone) || PhoneMatch(s.Phone))
            .OrderBy(s => s.FullName).Take(PerGroup)
            .Select(s => new SearchHit(HitKind.Student, s.Id, s.FullName, $"Группа {s.Group} · {s.Phone}")));

        // ---------- справочники (только администратор) ----------
        if (u.Role == Role.Admin)
        {
            var instructors = db.Instructors.Select(i => new
            {
                i.Id, i.FullName, i.Phone, i.Kind,
                Car = i.Vehicle != null ? i.Vehicle.Model + " · " + i.Vehicle.PlateNumber : ""
            }).ToList();
            Add(result, "Сотрудники", instructors
                .Where(i => Has(i.FullName, i.Phone, i.Car) || PhoneMatch(i.Phone))
                .OrderBy(i => i.FullName).Take(PerGroup)
                .Select(i => new SearchHit(HitKind.Instructor, i.Id, i.FullName,
                    $"{(i.Kind == StaffKind.Teacher ? "Преподаватель" : "Инструктор")} · {(i.Car.Length > 0 ? i.Car + " · " : "")}{i.Phone}")));

            var vehicles = db.Vehicles.Select(v => new
            {
                v.Id, v.Model, v.PlateNumber, v.Transmission,
                Owner = db.Instructors.Where(i => i.VehicleId == v.Id).Select(i => i.FullName).FirstOrDefault()
            }).ToList();
            Add(result, "Автомобили", vehicles
                .Where(v => Has(v.Model, v.PlateNumber, v.Transmission, v.Owner))
                .OrderBy(v => v.Model).Take(PerGroup)
                .Select(v => new SearchHit(HitKind.Vehicle, v.Id, $"{v.Model} · {v.PlateNumber}",
                    $"{v.Transmission} · {(v.Owner != null ? TextHelper.ShortName(v.Owner) : "не закреплён")}")));

            var groups = db.Groups.Select(g => new
            {
                g.Id, g.Name, Cat = g.Category.Code,
                Count = db.Students.Count(s => s.GroupId == g.Id)
            }).ToList();
            Add(result, "Группы", groups
                .Where(g => Has(g.Name, g.Cat))
                .OrderBy(g => g.Name).Take(PerGroup)
                .Select(g => new SearchHit(HitKind.Group, g.Id, g.Name, $"Категория {g.Cat} · курсантов: {g.Count}")));

            var cats = db.Categories.ToList();
            Add(result, "Категории", cats
                .Where(c => Has(c.Code))
                .OrderBy(c => c.Code).Take(PerGroup)
                .Select(c => new SearchHit(HitKind.Category, c.Id, $"Категория {c.Code}",
                    $"Теория {c.TheoryHours} ч, вождение {c.DrivingHours} ч")));
        }

        // ---------- занятия ----------
        var lessons = lq.Select(l => new
        {
            l.Id, l.StartTime, l.Type, l.Status,
            Student = l.Student.FullName,
            Instr = l.Instructor != null ? l.Instructor.FullName : ""
        }).ToList();
        Add(result, "Занятия", lessons
            .Where(l => Has(l.Student, l.Instr,
                            l.StartTime.ToString("dd.MM.yyyy"), l.StartTime.ToString("HH:mm"),
                            l.Type == LessonType.Theory ? "теория" : "вождение",
                            StatusText(l.Status)))
            .OrderBy(l => Math.Abs((l.StartTime - now).TotalHours)).Take(PerGroup)
            .Select(l => new SearchHit(HitKind.Lesson, l.Id,
                $"{l.StartTime:dd.MM.yyyy HH:mm} · {(l.Type == LessonType.Theory ? "Теория" : "Вождение")}",
                $"{TextHelper.ShortName(l.Student)} → {TextHelper.ShortName(l.Instr)} · {StatusText(l.Status)}",
                l.StartTime)));

        // ---------- экзамены ----------
        var exams = eq.Select(e => new
        {
            e.Id, e.StudentId, e.Stage, e.Attempt, e.Date, e.Score, e.Passed,
            Student = e.Student.FullName
        }).ToList();
        Add(result, "Экзамены", exams
            .Where(e => Has(e.Student, ExamRules.Title(e.Stage), e.Date.ToString("dd.MM.yyyy"),
                            e.Passed ? "сдан" : "не сдан"))
            .OrderByDescending(e => e.Date).Take(PerGroup)
            .Select(e => new SearchHit(HitKind.Exam, e.Id,
                $"{TextHelper.ShortName(e.Student)}: {ExamRules.Title(e.Stage)}",
                $"попытка {e.Attempt} · {e.Date:dd.MM.yyyy} · {(e.Passed ? "сдан" : "не сдан")}, баллы {e.Score}", null, e.StudentId, e.Student)));

        return result;
    }

    private static string StatusText(LessonStatus s) => s switch
    {
        LessonStatus.Done => "проведено",
        LessonStatus.Cancelled => "отменено",
        LessonStatus.Missed => "пропущено",
        _ => "запланировано"
    };

    private static void Add(List<SearchGroup> list, string title, IEnumerable<SearchHit> hits)
    {
        var h = hits.ToList();
        if (h.Count > 0) list.Add(new SearchGroup(title, h));
    }
}
