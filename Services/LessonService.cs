using DriveDesk.Data;
using DriveDesk.Infrastructure;
using DriveDesk.ViewModels;
using Microsoft.EntityFrameworkCore;

namespace DriveDesk.Services;

public record LessonDraft(int StudentId, int InstructorId, LessonType Type, DateTime Start, int DurationMin);
public record SlotsResult(List<TimeSpan> Slots, string? Problem);

/// <summary>
/// Занятия: запись, перенос, отмена, отметка «проведено», поиск свободного времени.
/// Конфликты (инструктор, автомобиль, курсант) блокируются здесь, на уровне сервиса.
/// </summary>
public static class LessonService
{
    public const int OpenHour = 8, CloseHour = 21, StepMin = 30;
    public const int MinDuration = 45, MaxDuration = 120, MaxDaysAhead = 60;

    private static SaveResult NoRights => SaveResult.Fail("Недостаточно прав для этого действия");
    private static SaveResult Gone => SaveResult.Fail("Занятие не найдено: возможно, его уже удалили");

    // ---------- чтение ----------
    public static List<LessonItem> LoadRange(DateTime from, DateTime to)
    {
        var u = Session.User!;
        using var db = new AppDbContext();
        IQueryable<Lesson> q = db.Lessons.Where(l => l.StartTime >= from && l.StartTime < to);
        if (u.Role == Role.Student) { var id = u.StudentId; q = q.Where(l => l.StudentId == id); }
        else if (u.Role == Role.Instructor) { var id = u.InstructorId; q = q.Where(l => l.InstructorId == id); }

        return q.OrderBy(l => l.StartTime)
            .Select(l => new
            {
                l.Id, l.StartTime, l.DurationMin, l.Type, l.Status, l.StudentId, l.InstructorId, l.Comment,
                Student = l.Student.FullName,
                Instructor = l.Instructor != null ? l.Instructor.FullName : "",
                Vehicle = l.Vehicle != null ? l.Vehicle.Model + " · " + l.Vehicle.PlateNumber : ""
            })
            .ToList()
            .Select(x => new LessonItem
            {
                Id = x.Id, Start = x.StartTime, DurationMin = x.DurationMin, Type = x.Type, Status = x.Status,
                StudentId = x.StudentId, StudentName = x.Student, InstructorId = x.InstructorId,
                InstructorName = x.Instructor, Vehicle = x.Vehicle, Comment = x.Comment
            }).ToList();
    }

    // ---------- что можно делать (для кнопок; сервис проверяет права ещё раз) ----------
    public static bool CanEdit(LessonItem l) => Session.IsAdmin && l.Status == LessonStatus.Planned;

    public static bool CanCancel(LessonItem l)
    {
        var u = Session.User;
        if (u == null || l.Status != LessonStatus.Planned) return false;
        return u.Role switch
        {
            Role.Admin => true,
            Role.Instructor => l.InstructorId == u.InstructorId,
            _ => l.StudentId == u.StudentId
        };
    }

    public static bool CanMarkDone(LessonItem l)
    {
        var u = Session.User;
        if (u == null || l.Status != LessonStatus.Planned || l.Start > DateTime.Now) return false;
        return u.Role == Role.Admin || (u.Role == Role.Instructor && l.InstructorId == u.InstructorId);
    }

    // ---------- конфликты ----------
    private static List<Lesson> LoadDay(AppDbContext db, DateTime date, int studentId, int? instructorId, int? vehicleId, int? ignoreId)
    {
        var from = date.Date;
        var to = from.AddDays(1);
        int ignore = ignoreId ?? -1;
        return db.Lessons.Where(l => l.StartTime >= from && l.StartTime < to
                                     && l.Status != LessonStatus.Cancelled && l.Id != ignore
                                     && (l.StudentId == studentId
                                         || l.InstructorId == instructorId
                                         || (vehicleId != null && l.VehicleId == vehicleId)))
                         .ToList();
    }

    private static List<string> FindConflicts(IEnumerable<Lesson> day, DateTime start, int dur,
                                              int studentId, int? instructorId, int? vehicleId)
    {
        var errors = new List<string>();
        var end = start.AddMinutes(dur);
        foreach (var l in day)
        {
            var ls = l.StartTime;
            var le = ls.AddMinutes(l.DurationMin);
            if (!(start < le && end > ls)) continue;   // интервалы пересекаются
            var range = $"с {ls:HH:mm} до {le:HH:mm}";
            if (instructorId != null && l.InstructorId == instructorId) errors.Add($"Инструктор занят {range}");
            if (l.StudentId == studentId) errors.Add($"У курсанта уже есть занятие {range}");
            if (vehicleId != null && l.VehicleId == vehicleId) errors.Add($"Автомобиль занят {range}");
        }
        return errors.Distinct().ToList();
    }

    // ---------- свободное время ----------
    public static SlotsResult FreeSlots(int studentId, int instructorId, LessonType type,
                                        DateTime date, int duration, int? ignoreId)
    {
        var slots = new List<TimeSpan>();
        if (duration < MinDuration || duration > MaxDuration)
            return new(slots, $"Длительность: от {MinDuration} до {MaxDuration} минут");
        var now = DateTime.Now;
        if (date.Date < now.Date) return new(slots, "Дата не может быть в прошлом");
        if (date.Date > now.Date.AddDays(MaxDaysAhead))
            return new(slots, $"Записаться можно не дальше чем на {MaxDaysAhead} дней вперёд");

        using var db = new AppDbContext();
        var instr = db.Instructors.Find(instructorId);
        if (instr == null) return new(slots, "Инструктор не найден");
        int? vehicleId = type == LessonType.Driving ? instr.VehicleId : null;
        if (type == LessonType.Driving && vehicleId == null)
            return new(slots, "У инструктора не закреплён автомобиль");

        var day = LoadDay(db, date, studentId, instructorId, vehicleId, ignoreId);
        var len = TimeSpan.FromMinutes(duration);
        for (var t = TimeSpan.FromHours(OpenHour); t + len <= TimeSpan.FromHours(CloseHour); t += TimeSpan.FromMinutes(StepMin))
        {
            var start = date.Date + t;
            if (start <= now) continue;
            if (FindConflicts(day, start, duration, studentId, instructorId, vehicleId).Count == 0)
                slots.Add(t);
        }
        return new(slots, null);
    }

    // ---------- проверка черновика ----------
    private static List<string> ValidateDraft(AppDbContext db, LessonDraft d, int? ignoreId, out int? vehicleId)
    {
        var e = new List<string>();
        vehicleId = null;
        var now = DateTime.Now;
        var end = d.Start.AddMinutes(d.DurationMin);

        if (d.DurationMin < MinDuration || d.DurationMin > MaxDuration)
            e.Add($"Длительность: от {MinDuration} до {MaxDuration} минут");
        if (d.Start <= now) e.Add("Время занятия уже прошло: выберите будущее время");
        if (d.Start > now.AddDays(MaxDaysAhead)) e.Add($"Записаться можно не дальше чем на {MaxDaysAhead} дней вперёд");
        if (d.Start.Hour < OpenHour || end.Date != d.Start.Date || end > d.Start.Date.AddHours(CloseHour))
            e.Add($"Занятия проходят с {OpenHour}:00 до {CloseHour}:00");

        var student = db.Students.Find(d.StudentId);
        var instr = db.Instructors.Find(d.InstructorId);
        if (student == null) e.Add("Курсант не найден");
        if (instr == null) e.Add("Инструктор не найден");
        if (student == null || instr == null) return e;

        if (d.Type == LessonType.Driving)
        {
            if (instr.VehicleId == null) e.Add("У инструктора не закреплён автомобиль");
            else vehicleId = instr.VehicleId;
        }
        if (e.Count == 0)
            e.AddRange(FindConflicts(LoadDay(db, d.Start, d.StudentId, d.InstructorId, vehicleId, ignoreId),
                                     d.Start, d.DurationMin, d.StudentId, d.InstructorId, vehicleId));
        return e;
    }

    private static SaveResult Commit(AppDbContext db)
    {
        try { db.SaveChanges(); return SaveResult.Success(); }
        catch (DbUpdateException ex)
        {
            AppPaths.Log(ex);
            return SaveResult.Fail("Не удалось сохранить занятие: данные нарушают ограничения базы.");
        }
    }

    private static void Log(string action, string details)
        => AuditService.Write(Session.User?.Id, action, "Lesson", details);

    // ---------- запись ----------
    public static SaveResult Create(LessonDraft d)
    {
        var u = Session.User;
        if (u == null || u.Role == Role.Instructor) return NoRights;

        using var db = new AppDbContext();
        var student = db.Students.Find(d.StudentId);
        if (u.Role == Role.Student)
        {
            if (u.StudentId != d.StudentId) return NoRights;
            if (student?.InstructorId != d.InstructorId)
                return SaveResult.Fail("Записаться можно только к закреплённому за вами инструктору");
        }

        var errors = ValidateDraft(db, d, null, out var vehicleId);
        if (errors.Count > 0) return new(errors);

        db.Lessons.Add(new Lesson
        {
            StudentId = d.StudentId,
            InstructorId = d.InstructorId,
            VehicleId = vehicleId,
            Type = d.Type,
            StartTime = d.Start,
            DurationMin = d.DurationMin,
            Status = LessonStatus.Planned
        });
        var r = Commit(db);
        if (r.Ok) Log("Create", $"Занятие {d.Start:dd.MM.yyyy HH:mm}: {student!.FullName}");
        return r;
    }

    // ---------- перенос / изменение (админ) ----------
    public static SaveResult Update(int id, LessonDraft d)
    {
        if (!Session.IsAdmin) return NoRights;
        using var db = new AppDbContext();
        var lesson = db.Lessons.Find(id);
        if (lesson == null) return Gone;
        if (lesson.Status != LessonStatus.Planned)
            return SaveResult.Fail("Изменить можно только запланированное занятие");

        var errors = ValidateDraft(db, d, id, out var vehicleId);
        if (errors.Count > 0) return new(errors);

        lesson.StudentId = d.StudentId;
        lesson.InstructorId = d.InstructorId;
        lesson.VehicleId = vehicleId;
        lesson.Type = d.Type;
        lesson.StartTime = d.Start;
        lesson.DurationMin = d.DurationMin;
        var r = Commit(db);
        if (r.Ok) Log("Update", $"Занятие №{id} перенесено на {d.Start:dd.MM.yyyy HH:mm}");
        return r;
    }

    // ---------- отмена ----------
    public static SaveResult Cancel(int id)
    {
        var u = Session.User;
        if (u == null) return NoRights;
        using var db = new AppDbContext();
        var lesson = db.Lessons.Find(id);
        if (lesson == null) return Gone;
        if (lesson.Status != LessonStatus.Planned)
            return SaveResult.Fail("Отменить можно только запланированное занятие");

        switch (u.Role)
        {
            case Role.Instructor when lesson.InstructorId != u.InstructorId:
            case Role.Student when lesson.StudentId != u.StudentId:
                return NoRights;
            case Role.Student:
                int n = AppSettings.Current.CancelHours;
                if ((lesson.StartTime - DateTime.Now).TotalHours < n)
                    return SaveResult.Fail($"Отменить занятие можно не позднее чем за {n} ч до начала. " +
                                           "Свяжитесь с инструктором или администратором.");
                break;
        }

        lesson.Status = LessonStatus.Cancelled;
        var r = Commit(db);
        if (r.Ok) Log("Cancel", $"Занятие №{id} {lesson.StartTime:dd.MM.yyyy HH:mm} отменено");
        return r;
    }

    // ---------- отметка «проведено» ----------
    public static SaveResult MarkDone(int id, string? comment)
    {
        var u = Session.User;
        if (u == null || u.Role == Role.Student) return NoRights;
        using var db = new AppDbContext();
        var lesson = db.Lessons.Find(id);
        if (lesson == null) return Gone;
        if (u.Role == Role.Instructor && lesson.InstructorId != u.InstructorId) return NoRights;
        if (lesson.Status != LessonStatus.Planned)
            return SaveResult.Fail("Отметить можно только запланированное занятие");
        if (lesson.StartTime > DateTime.Now)
            return SaveResult.Fail("Занятие ещё не началось, отметить его проведённым нельзя");

        comment = comment?.Trim();
        if (comment is { Length: > 200 }) return SaveResult.Fail("Комментарий: не более 200 символов");

        lesson.Status = LessonStatus.Done;
        lesson.Comment = string.IsNullOrEmpty(comment) ? null : comment;
        var r = Commit(db);
        if (r.Ok) Log("Done", $"Занятие №{id} проведено");
        return r;
    }
}
