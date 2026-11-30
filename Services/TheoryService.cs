using DriveDesk.Data;
using DriveDesk.Infrastructure;
using DriveDesk.Validation;
using DriveDesk.ViewModels;
using Microsoft.EntityFrameworkCore;

namespace DriveDesk.Services;

public record TheoryDraft(int TeacherId, string Topic, List<int> GroupIds, DateTime Start, int DurationMin);

/// <summary>
/// Занятия теории для групп. Аудитория одна, поэтому занятия не должны пересекаться по времени.
/// Нельзя ставить занятие, когда у выбранных групп уже есть вождение, и наоборот.
/// </summary>
public static class TheoryService
{
    private static SaveResult NoRights => SaveResult.Fail("Недостаточно прав для этого действия");
    private static SaveResult Gone => SaveResult.Fail("Занятие не найдено: возможно, его уже удалили");

    private static bool Overlaps(DateTime aStart, DateTime aEnd, DateTime bStart, DateTime bEnd) => aStart < bEnd && aEnd > bStart;

    // ---------- чтение ----------
    /// <summary>Занятия теории за период для отображения в расписании (с учётом прав роли).</summary>
    public static List<LessonItem> LoadItems(AppDbContext db, DateTime from, DateTime to)
    {
        var u = Session.User!;
        IQueryable<TheorySession> q = db.TheorySessions.Include(s => s.Teacher)
            .Include(s => s.Groups).ThenInclude(g => g.Group)
            .Where(s => s.StartTime >= from && s.StartTime < to);

        if (u.Role == Role.Student)
        {
            var gid = db.Students.Where(s => s.Id == u.StudentId).Select(s => s.GroupId).FirstOrDefault();
            q = q.Where(s => s.Groups.Any(g => g.GroupId == gid));
        }
        else if (u.Role == Role.Instructor)
        {
            if (Session.IsTeacher) { var tid = u.InstructorId; q = q.Where(s => s.TeacherId == tid); }
            else q = q.Where(s => false);   // инструкторы по вождению теорию не видят
        }

        return q.OrderBy(s => s.StartTime).ToList().Select(s =>
        {
            var groups = string.Join(", ", s.Groups.Select(g => g.Group.Name).OrderBy(n => n));
            return new LessonItem
            {
                Id = 1_000_000 + s.Id,          // отдельная нумерация, чтобы не пересекаться с занятиями по вождению
                SessionId = s.Id,
                IsSession = true,
                Topic = s.Topic,
                GroupsText = groups,
                Start = s.StartTime,
                DurationMin = s.DurationMin,
                Type = LessonType.Theory,
                Status = s.Status,
                StudentName = groups,
                InstructorId = s.TeacherId,
                InstructorName = s.Teacher.FullName,
                Comment = s.Comment
            };
        }).ToList();
    }

    public static List<TheorySession> SessionsOnDay(AppDbContext db, DateTime date, int? groupId = null)
    {
        var from = date.Date;
        var to = from.AddDays(1);
        IQueryable<TheorySession> q = db.TheorySessions.Include(s => s.Groups)
            .Where(s => s.StartTime >= from && s.StartTime < to && s.Status != LessonStatus.Cancelled);
        if (groupId != null) { var gid = groupId; q = q.Where(s => s.Groups.Any(g => g.GroupId == gid)); }
        return q.ToList();
    }

    // ---------- что можно делать ----------
    private static bool IsOwnerTeacher(LessonItem l)
    {
        var u = Session.User;
        return u != null && u.Role == Role.Instructor && Session.IsTeacher && l.InstructorId == u.InstructorId;
    }

    public static bool CanCancel(LessonItem l)
        => Session.User != null && l.Status == LessonStatus.Planned && (Session.IsAdmin || IsOwnerTeacher(l));

    public static bool CanMarkDone(LessonItem l)
        => l.Status == LessonStatus.Planned && l.Start <= DateTime.Now && (Session.IsAdmin || IsOwnerTeacher(l));

    // ---------- конфликты ----------
    private static List<string> Conflicts(AppDbContext db, DateTime start, int dur, int teacherId, List<int> groupIds, int? ignoreId)
    {
        var errors = new List<string>();
        var end = start.AddMinutes(dur);
        var from = start.Date;
        var to = from.AddDays(1);
        int ignore = ignoreId ?? -1;

        var day = db.TheorySessions.Include(s => s.Groups).ThenInclude(g => g.Group)
            .Where(s => s.StartTime >= from && s.StartTime < to && s.Status != LessonStatus.Cancelled && s.Id != ignore)
            .ToList();
        foreach (var s in day)
        {
            var se = s.StartTime.AddMinutes(s.DurationMin);
            if (!Overlaps(start, end, s.StartTime, se)) continue;
            var range = $"с {s.StartTime:HH:mm} до {se:HH:mm}";
            var names = string.Join(", ", s.Groups.Select(g => g.Group.Name));
            errors.Add($"Аудитория занята {range}: «{s.Topic}» ({names})");
            if (s.TeacherId == teacherId) errors.Add($"Преподаватель занят {range}");
            foreach (var g in s.Groups.Where(g => groupIds.Contains(g.GroupId)))
                errors.Add($"Группа {g.Group.Name} в это время на занятии {range}");
        }

        // у курсантов групп в это время не должно быть вождения
        var studentIds = db.Students.Where(s => groupIds.Contains(s.GroupId)).Select(s => s.Id).ToList();
        var driving = db.Lessons.Include(l => l.Student)
            .Where(l => studentIds.Contains(l.StudentId) && l.StartTime >= from && l.StartTime < to
                        && l.Status != LessonStatus.Cancelled && l.Status != LessonStatus.Missed)
            .ToList()
            .Where(l => Overlaps(start, end, l.StartTime, l.StartTime.AddMinutes(l.DurationMin)))
            .ToList();
        if (driving.Count > 0)
            errors.Add($"У курсантов выбранных групп в это время занятия по вождению ({driving.Count}): " +
                       string.Join(", ", driving.Take(3).Select(l => TextHelper.ShortName(l.Student.FullName))) +
                       (driving.Count > 3 ? " и др." : ""));
        return errors.Distinct().ToList();
    }

    private static List<string> Validate(AppDbContext db, TheoryDraft d, int? ignoreId)
    {
        var e = new List<string>();
        var now = DateTime.Now;
        var end = d.Start.AddMinutes(d.DurationMin);

        var topicErr = Rules.Topic(d.Topic);
        if (topicErr != null) e.Add($"Тема: {topicErr}");
        if (d.DurationMin < LessonService.MinDuration || d.DurationMin > LessonService.MaxDuration)
            e.Add($"Длительность: от {LessonService.MinDuration} до {LessonService.MaxDuration} минут");
        if (d.Start <= now) e.Add("Время занятия уже прошло: выберите будущее время");
        if (d.Start > now.AddDays(LessonService.MaxDaysAhead))
            e.Add($"Назначить занятие можно не дальше чем на {LessonService.MaxDaysAhead} дней вперёд");
        if (d.Start.Hour < LessonService.OpenHour || end.Date != d.Start.Date || end > d.Start.Date.AddHours(LessonService.CloseHour))
            e.Add($"Занятия проходят с {LessonService.OpenHour}:00 до {LessonService.CloseHour}:00");

        var teacher = db.Instructors.Find(d.TeacherId);
        if (teacher == null) e.Add("Преподаватель не найден");
        else if (teacher.Kind != StaffKind.Teacher) e.Add("Теорию ведёт только преподаватель");
        else
        {
            var why = AvailabilityService.Load(db, teacher.Id).WhyNot(d.Start, end);
            if (why != null) e.Add($"Преподаватель недоступен: {why}");
        }

        var groupIds = d.GroupIds.Distinct().ToList();
        if (groupIds.Count == 0) e.Add("Выберите хотя бы одну группу");
        else if (db.Groups.Count(g => groupIds.Contains(g.Id)) != groupIds.Count) e.Add("Одна из выбранных групп не найдена");

        if (e.Count == 0) e.AddRange(Conflicts(db, d.Start, d.DurationMin, d.TeacherId, groupIds, ignoreId));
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

    // ---------- свободное время для администратора ----------
    public static SlotsResult FreeSlots(DateTime date, int duration, int? teacherId, List<int> groupIds, int? ignoreId)
    {
        var slots = new List<TimeSpan>();
        if (duration < LessonService.MinDuration || duration > LessonService.MaxDuration)
            return new(slots, $"Длительность: от {LessonService.MinDuration} до {LessonService.MaxDuration} минут");
        var now = DateTime.Now;
        if (date.Date < now.Date) return new(slots, "Дата не может быть в прошлом");
        if (date.Date > now.Date.AddDays(LessonService.MaxDaysAhead))
            return new(slots, $"Назначить занятие можно не дальше чем на {LessonService.MaxDaysAhead} дней вперёд");
        if (teacherId == null) return new(slots, "Выберите преподавателя");
        if (groupIds.Count == 0) return new(slots, "Выберите хотя бы одну группу");

        using var db = new AppDbContext();
        var avail = AvailabilityService.Load(db, teacherId.Value);
        var len = TimeSpan.FromMinutes(duration);
        for (var t = TimeSpan.FromHours(LessonService.OpenHour); t + len <= TimeSpan.FromHours(LessonService.CloseHour);
             t += TimeSpan.FromMinutes(LessonService.StepMin))
        {
            var start = date.Date + t;
            if (start <= now) continue;
            if (avail.WhyNot(start, start.AddMinutes(duration)) != null) continue;   // график и блокировки преподавателя
            if (Conflicts(db, start, duration, teacherId.Value, groupIds, ignoreId).Count == 0) slots.Add(t);
        }
        return new(slots, null);
    }

    // ---------- создание, перенос ----------
    public static SaveResult Create(TheoryDraft d)
    {
        if (!Session.IsAdmin) return NoRights;
        using var db = new AppDbContext();
        var errors = Validate(db, d, null);
        if (errors.Count > 0) return new(errors);

        var s = new TheorySession
        {
            TeacherId = d.TeacherId,
            Topic = d.Topic.Trim(),
            StartTime = d.Start,
            DurationMin = d.DurationMin,
            Status = LessonStatus.Planned
        };
        foreach (var gid in d.GroupIds.Distinct()) s.Groups.Add(new TheorySessionGroup { GroupId = gid });
        db.TheorySessions.Add(s);
        var r = Commit(db);
        if (r.Ok) Log("Create", $"Теория {d.Start:dd.MM.yyyy HH:mm}: «{s.Topic}», групп: {s.Groups.Count}");
        return r;
    }

    public static SaveResult Update(int id, TheoryDraft d)
    {
        if (!Session.IsAdmin) return NoRights;
        using var db = new AppDbContext();
        var s = db.TheorySessions.Include(x => x.Groups).FirstOrDefault(x => x.Id == id);
        if (s == null) return Gone;
        if (s.Status != LessonStatus.Planned) return SaveResult.Fail("Изменить можно только запланированное занятие");

        var errors = Validate(db, d, id);
        if (errors.Count > 0) return new(errors);

        s.TeacherId = d.TeacherId;
        s.Topic = d.Topic.Trim();
        s.StartTime = d.Start;
        s.DurationMin = d.DurationMin;

        // состав групп обновляется по разнице: лишние связи удаляются, недостающие добавляются
        var newIds = d.GroupIds.Distinct().ToList();
        foreach (var link in s.Groups.Where(g => !newIds.Contains(g.GroupId)).ToList())
            db.TheorySessionGroups.Remove(link);
        foreach (var gid in newIds.Where(n => s.Groups.All(g => g.GroupId != n)).ToList())
            s.Groups.Add(new TheorySessionGroup { GroupId = gid });
        var r = Commit(db);
        if (r.Ok) Log("Update", $"Занятие теории №{id} изменено: {d.Start:dd.MM.yyyy HH:mm}, «{s.Topic}»");
        return r;
    }

    // ---------- отмена и отметка ----------
    private static bool IsOwner(TheorySession s)
    {
        var u = Session.User;
        return u != null && u.Role == Role.Instructor && Session.IsTeacher && s.TeacherId == u.InstructorId;
    }

    public static SaveResult Cancel(int id)
    {
        using var db = new AppDbContext();
        var s = db.TheorySessions.Find(id);
        if (s == null) return Gone;
        if (!Session.IsAdmin && !IsOwner(s)) return NoRights;
        if (s.Status != LessonStatus.Planned) return SaveResult.Fail("Отменить можно только запланированное занятие");

        s.Status = LessonStatus.Cancelled;
        var r = Commit(db);
        if (r.Ok) Log("Cancel", $"Занятие теории №{id} {s.StartTime:dd.MM.yyyy HH:mm} отменено");
        return r;
    }

    public static SaveResult MarkDone(int id, string? comment)
    {
        using var db = new AppDbContext();
        var s = db.TheorySessions.Find(id);
        if (s == null) return Gone;
        if (!Session.IsAdmin && !IsOwner(s)) return NoRights;
        if (s.Status != LessonStatus.Planned) return SaveResult.Fail("Отметить можно только запланированное занятие");
        if (s.StartTime > DateTime.Now) return SaveResult.Fail("Занятие ещё не началось, отметить его нельзя");

        comment = comment?.Trim();
        if (comment is { Length: > 200 }) return SaveResult.Fail("Комментарий: не более 200 символов");

        s.Status = LessonStatus.Done;
        s.Comment = string.IsNullOrEmpty(comment) ? null : comment;
        var r = Commit(db);
        if (r.Ok) Log("Done", $"Занятие теории №{id} проведено для всех групп занятия");
        return r;
    }
}
